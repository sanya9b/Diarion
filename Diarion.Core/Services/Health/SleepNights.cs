using System;
using System.Collections.Generic;
using System.Linq;

namespace Diarion.Services.Health;

/// <summary>
/// One night as the app keeps it (spec 23, D6 and D17): how long the person slept, and the time of
/// day the night began and ended, by the clock of the place. The length is the sleep itself; the
/// two times are the ends of the night, so the minutes awake between them make the length shorter
/// than their difference. A night handed over as a number alone has no times.
/// </summary>
public readonly record struct SleepNight(double Hours, TimeSpan? Start = null, TimeSpan? End = null);

/// <summary>
/// Stretches of sleep from Health turned into a night per day (spec 23, D6). All of the arithmetic
/// is here, so that tests hold it and not a phone.
/// <para>
/// A night belongs to the day the person woke up on, as the sleep field of a diary entry does. The
/// day's window runs from 18:00 of the day before to 18:00 of the day, by the phone's clock.
/// </para>
/// </summary>
public static class SleepNights
{
    /// <summary>The hour a day's window opens on the day before, and closes on the day itself.</summary>
    public const int WindowHour = 18;

    /// <summary>Less than this in a whole window is a nap picked up by accident, not a night.</summary>
    public const double MinHours = 1;

    /// <summary>More than this is a watch left on a table.</summary>
    public const double MaxHours = 16;

    /// <summary>
    /// Stretches of sleep less than this apart are one night: a person who lay awake for an hour
    /// and a half at four in the morning woke up when they got up, not at four. An afternoon nap is
    /// further than this from the night, and is not the night's end.
    /// </summary>
    public static readonly TimeSpan NightGap = TimeSpan.FromHours(3);

    public static DateTimeOffset WindowStart(DateTime day, TimeZoneInfo zone) =>
        Moment(day.Date.AddDays(-1).AddHours(WindowHour), zone);

    public static DateTimeOffset WindowEnd(DateTime day, TimeZoneInfo zone) =>
        Moment(day.Date.AddHours(WindowHour), zone);

    /// <summary>
    /// Hours asleep for every day from <paramref name="firstDay"/> to <paramref name="lastDay"/> that
    /// has a believable night. Overlapping stretches (a phone and a watch on the same night) count
    /// once. Where a window holds no "asleep" stretch at all, "in bed" stands in for it: that is
    /// what a phone without a watch records.
    /// </summary>
    public static Dictionary<DateTime, double> HoursByDay(
        IEnumerable<SleepSpan> spans,
        DateTime firstDay,
        DateTime lastDay,
        TimeZoneInfo zone) =>
        NightsByDay(spans, firstDay, lastDay, zone).ToDictionary(night => night.Key, night => night.Value.Hours);

    /// <summary>
    /// The night of every day from <paramref name="firstDay"/> to <paramref name="lastDay"/> that
    /// has a believable one: its hours as <see cref="HoursByDay"/> counts them, a nap of the day
    /// included, and the times its longest sleep began and ended, to the minute, by the clock of
    /// <paramref name="zone"/>. The longest sleep is the stretches less than
    /// <see cref="NightGap"/> apart that hold the most sleep between them.
    /// </summary>
    public static Dictionary<DateTime, SleepNight> NightsByDay(
        IEnumerable<SleepSpan> spans,
        DateTime firstDay,
        DateTime lastDay,
        TimeZoneInfo zone)
    {
        var real = spans.Where(s => s.End > s.Start).OrderBy(s => s.Start).ToList();
        var asleep = real.Where(s => s.Asleep).ToList();
        var inBed = real.Where(s => !s.Asleep).ToList();

        var result = new Dictionary<DateTime, SleepNight>();
        for (var day = firstDay.Date; day <= lastDay.Date; day = day.AddDays(1))
        {
            var from = WindowStart(day, zone);
            var to = WindowEnd(day, zone);

            var pieces = Covered(asleep, from, to);
            if (pieces.Count == 0)
            {
                pieces = Covered(inBed, from, to);
            }

            var hours = pieces.Sum(piece => (piece.End - piece.Start).TotalHours);
            if (hours >= MinHours && hours <= MaxHours)
            {
                var (start, end) = LongestSleep(pieces);
                result[day] = new SleepNight(hours, TimeOfDay(start, zone), TimeOfDay(end, zone));
            }
        }

        return result;
    }

    /// <summary>
    /// The parts of the window covered by at least one stretch, each part once and in order, with
    /// stretches that touch or overlap joined. The stretches come sorted by start.
    /// </summary>
    private static List<(DateTimeOffset Start, DateTimeOffset End)> Covered(List<SleepSpan> sorted, DateTimeOffset from, DateTimeOffset to)
    {
        var pieces = new List<(DateTimeOffset Start, DateTimeOffset End)>();
        var coveredUntil = from;

        foreach (var span in sorted)
        {
            if (span.Start >= to)
            {
                break;
            }

            var start = span.Start > coveredUntil ? span.Start : coveredUntil;
            var end = span.End < to ? span.End : to;
            if (end <= start)
            {
                continue;
            }

            if (pieces.Count > 0 && pieces[^1].End == start)
            {
                pieces[^1] = (pieces[^1].Start, end);
            }
            else
            {
                pieces.Add((start, end));
            }

            coveredUntil = end;
        }

        return pieces;
    }

    /// <summary>
    /// Where the run of pieces that holds the most sleep begins and ends; of two runs with the same
    /// sleep, the earlier. There is at least one piece.
    /// </summary>
    private static (DateTimeOffset Start, DateTimeOffset End) LongestSleep(List<(DateTimeOffset Start, DateTimeOffset End)> pieces)
    {
        var best = (pieces[0].Start, pieces[0].End);
        var bestSleep = TimeSpan.Zero;

        var runStart = pieces[0].Start;
        var runEnd = pieces[0].Start;
        var runSleep = TimeSpan.Zero;

        foreach (var piece in pieces)
        {
            if (runSleep > TimeSpan.Zero && piece.Start - runEnd >= NightGap)
            {
                runStart = piece.Start;
                runSleep = TimeSpan.Zero;
            }

            runEnd = piece.End;
            runSleep += piece.End - piece.Start;
            if (runSleep > bestSleep)
            {
                bestSleep = runSleep;
                best = (runStart, runEnd);
            }
        }

        return best;
    }

    /// <summary>The time of day a moment is by the clock of the zone, to the nearest minute.</summary>
    private static TimeSpan TimeOfDay(DateTimeOffset moment, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(moment, zone).TimeOfDay;
        var minutes = (int)Math.Round(local.TotalMinutes, MidpointRounding.AwayFromZero) % (24 * 60);
        return TimeSpan.FromMinutes(minutes);
    }

    private static DateTimeOffset Moment(DateTime local, TimeZoneInfo zone)
    {
        var wallClock = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return new DateTimeOffset(wallClock, zone.GetUtcOffset(wallClock));
    }
}
