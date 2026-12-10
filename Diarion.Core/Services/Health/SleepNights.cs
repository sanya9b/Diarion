using System;
using System.Collections.Generic;
using System.Linq;

namespace Diarion.Services.Health;

/// <summary>
/// Stretches of sleep from Health turned into hours per day (spec 23, D6). All of the arithmetic is
/// here, so that tests hold it and not a phone.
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
        TimeZoneInfo zone)
    {
        var real = spans.Where(s => s.End > s.Start).OrderBy(s => s.Start).ToList();
        var asleep = real.Where(s => s.Asleep).ToList();
        var inBed = real.Where(s => !s.Asleep).ToList();

        var result = new Dictionary<DateTime, double>();
        for (var day = firstDay.Date; day <= lastDay.Date; day = day.AddDays(1))
        {
            var from = WindowStart(day, zone);
            var to = WindowEnd(day, zone);

            var hours = Covered(asleep, from, to);
            if (hours <= 0)
            {
                hours = Covered(inBed, from, to);
            }

            if (hours >= MinHours && hours <= MaxHours)
            {
                result[day] = hours;
            }
        }

        return result;
    }

    /// <summary>Hours of the window covered by at least one stretch. The stretches come sorted by start.</summary>
    private static double Covered(List<SleepSpan> sorted, DateTimeOffset from, DateTimeOffset to)
    {
        var total = TimeSpan.Zero;
        var coveredUntil = from;

        foreach (var span in sorted)
        {
            if (span.Start >= to)
            {
                break;
            }

            var start = span.Start > coveredUntil ? span.Start : coveredUntil;
            var end = span.End < to ? span.End : to;
            if (end > start)
            {
                total += end - start;
                coveredUntil = end;
            }
        }

        return total.TotalHours;
    }

    private static DateTimeOffset Moment(DateTime local, TimeZoneInfo zone)
    {
        var wallClock = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return new DateTimeOffset(wallClock, zone.GetUtcOffset(wallClock));
    }
}
