using System;
using System.Linq;

namespace Diarion.Models;

/// <summary>
/// A habit counted in minutes, and what a workout does to its day (spec 22; the owner's word,
/// 2026-12-20: «Так, додавати хвилини»). A counted workout is physical activity: on a yes/no
/// habit it puts the tick; on a habit counted in minutes it adds its own minutes, and the tick
/// follows the goal as it does when the person counts by hand. A habit counted in anything else
/// (kilometres, steps) is not handed a number it cannot mean: it gets the tick alone.
/// Pure: no clock, no database.
/// </summary>
public static class HabitMinutes
{
    // What people write for minutes in the two languages of the app; a full stop after it and
    // capitals are forgiven.
    private static readonly string[] Units =
    [
        "хв", "хвилин", "хвилина", "хвилини", "min", "mins", "minute", "minutes",
    ];

    /// <summary>Whether the measure counts minutes: its unit says so.</summary>
    public static bool Counts(HabitMeasure? measure)
    {
        if (HabitCounting.Usable(measure) is not { } usable) return false;

        var unit = usable.Unit.TrimEnd('.').Trim().ToLowerInvariant();
        return Units.Contains(unit, StringComparer.Ordinal);
    }

    /// <summary>The minutes of an activity that lasted so many seconds: whole, and never none.</summary>
    public static double Of(int seconds)
        => Math.Max(1, Math.Round(seconds / 60.0, MidpointRounding.AwayFromZero));

    /// <summary>
    /// Gives the day's row an activity of that many minutes. True when the row changed: the
    /// caller then has a day to save.
    /// </summary>
    public static bool Add(HabitItem item, double minutes)
    {
        if (minutes > 0 && Counts(item.Measure))
        {
            var before = item.Amount;
            var after = HabitCounting.Clamp((before ?? 0) + minutes);
            item.Amount = after;
            item.IsCompleted = HabitCounting.Judge(
                item.IsCompleted,
                hadReached: HabitCounting.Reaches(before, item.Measure),
                reached: HabitCounting.Reaches(after, item.Measure));
            return true;
        }

        if (item.IsCompleted) return false;

        item.IsCompleted = true;
        return true;
    }
}
