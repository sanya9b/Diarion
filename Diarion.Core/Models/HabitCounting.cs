using System;
using System.Globalization;
using System.Linq;

namespace Diarion.Models;

/// <summary>
/// The rules of a counted habit (spec 24, step C), in one place because three callers must agree on
/// them: the row on the day screen, the sync that gives a day its habits, and "did the person record
/// anything that day". Pure: no clock, no database.
/// </summary>
public static class HabitCounting
{
    /// <summary>Nothing a person counts in a day is larger; a slip of the finger is not stored as a number.</summary>
    public const double MaxAmount = 1_000_000;

    /// <summary>
    /// The measure as it can be counted against, or null when the habit is a yes/no one. A goal that is
    /// not a positive number (a file edited by hand, a damaged copy) makes the habit yes/no again rather
    /// than a row that can never be completed; a step that is not positive becomes one.
    /// </summary>
    public static HabitMeasure? Usable(HabitMeasure? measure)
    {
        if (measure is null || !(measure.DailyGoal > 0) || double.IsInfinity(measure.DailyGoal)) return null;

        var usable = measure.Copy();
        usable.Unit = (usable.Unit ?? string.Empty).Trim();
        if (!(usable.Step > 0) || double.IsInfinity(usable.Step)) usable.Step = 1;
        return usable;
    }

    /// <summary>Whether the amount has reached the goal of the measure.</summary>
    public static bool Reaches(double? amount, HabitMeasure? measure)
        => measure is { DailyGoal: > 0 } && amount is { } counted && counted >= measure.DailyGoal;

    /// <summary>
    /// The tick after the count or the goal changed. Reaching the goal ticks the day; falling back under
    /// a goal that had been reached takes the tick away; a tick that never came from counting is left
    /// alone — a counted workout puts one on «Фізична активність», and counting ten minutes after it
    /// must not take the day away.
    /// </summary>
    public static bool Judge(bool isCompleted, bool hadReached, bool reached)
        => reached || (!hadReached && isCompleted);

    /// <summary>Whether the day carries something recorded for this habit: a tick, or an amount of a counted one.</summary>
    public static bool HasRecord(HabitItem item)
        => item.IsCompleted || (item.Measure != null && item.Amount > 0);

    /// <summary>
    /// Gives a day's row the measure of its habit as it is now, and judges what was already counted that
    /// day against the new goal. True when that changed the tick: the caller then has a day whose record
    /// differs from the stored one.
    /// </summary>
    public static bool Adopt(HabitItem item, HabitMeasure? measure)
    {
        var before = item.Measure;
        var now = Usable(measure);
        if (Same(before, now)) return false;

        item.Measure = now;
        if (now is null || item.Amount is null) return false;

        var judged = Judge(item.IsCompleted, Reaches(item.Amount, before), Reaches(item.Amount, now));
        if (judged == item.IsCompleted) return false;

        item.IsCompleted = judged;
        return true;
    }

    private static bool Same(HabitMeasure? a, HabitMeasure? b)
    {
        if (a is null || b is null) return a is null && b is null;
        return a.DailyGoal.Equals(b.DailyGoal) && a.Step.Equals(b.Step)
            && string.Equals(a.Unit ?? string.Empty, b.Unit ?? string.Empty, StringComparison.Ordinal);
    }

    /// <summary>An amount as it is stored: two decimals at most, never negative, never absurd.</summary>
    public static double Clamp(double amount)
        => double.IsNaN(amount) ? 0 : Math.Clamp(Math.Round(amount, 2), 0, MaxAmount);

    /// <summary>"750", "0,5": the number as the current language writes it, without a thousands gap.</summary>
    public static string Format(double amount)
        => Math.Round(amount, 2).ToString("0.##", CultureInfo.CurrentCulture);

    /// <summary>"750 / 2000 мл".</summary>
    public static string Progress(double? amount, HabitMeasure measure)
        => $"{Format(amount ?? 0)} / {Goal(measure)}";

    /// <summary>"2000 мл", or the bare number when no unit was given.</summary>
    public static string Goal(HabitMeasure measure)
        => string.IsNullOrWhiteSpace(measure.Unit)
            ? Format(measure.DailyGoal)
            : $"{Format(measure.DailyGoal)} {measure.Unit.Trim()}";

    /// <summary>
    /// Reads a typed number. A comma and a point both separate decimals, whatever the language of the
    /// phone: the numeric keyboard offers the one of its region and people type the other out of habit.
    /// Spaces inside ("1 500") are forgiven. Negative numbers and anything past <see cref="MaxAmount"/>
    /// are not a number here.
    /// </summary>
    public static bool TryParse(string? text, out double amount)
    {
        amount = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var cleaned = new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray()).Replace(',', '.');
        if (!double.TryParse(cleaned, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed)) return false;
        if (double.IsNaN(parsed) || double.IsInfinity(parsed) || parsed < 0 || parsed > MaxAmount) return false;

        amount = Math.Round(parsed, 2);
        return true;
    }
}
