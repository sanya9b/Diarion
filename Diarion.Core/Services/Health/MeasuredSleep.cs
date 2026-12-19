using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;

namespace Diarion.Services.Health;

/// <summary>
/// A night Apple Health measured, as the app shows it (spec 23, D17 to D19): its two ends, its
/// hours asleep, and its score out of a hundred (<see cref="SleepScore"/>). A night kept without
/// its times has no score.
/// </summary>
public sealed record MeasuredNight(TimeSpan? Start, TimeSpan? End, double Hours, int? Score)
{
    /// <summary>The stars the score gives; none for a night without a score.</summary>
    public int Stars => Score is { } score ? SleepScore.Stars(score) : 0;
}

/// <summary>
/// The night of a day as the app counts it, wherever it counts one (spec 23, D18; the owner's word,
/// 2026-12-11: measured nights count too, and what a person set by hand comes first). One rule for
/// the day screen, the sleep statistics, the period review and the hypotheses, so that a number
/// seen in one place is the number in the others.
/// </summary>
public static class ShownNight
{
    /// <summary>
    /// How long the night was: from falling asleep to waking, by the two times the day's fields
    /// show, each of them typed or, where nothing is typed, measured. The minutes awake in between
    /// are not taken out (the owner's word: awakenings in the night are left out of the count). A
    /// measured night kept without its times, on a day with no time typed, is as long as the hours
    /// Health counted. Null when there is no night to count.
    /// </summary>
    public static TimeSpan? Length(TimeSpan? typedStart, TimeSpan? typedEnd, MeasuredNight? measured)
    {
        if ((typedStart ?? measured?.Start) is { } start && (typedEnd ?? measured?.End) is { } end)
        {
            return Between(start, end);
        }

        if (typedStart is null && typedEnd is null && measured is { Hours: > 0 })
        {
            return TimeSpan.FromMinutes(Math.Round(measured.Hours * 60, MidpointRounding.AwayFromZero));
        }

        return null;
    }

    /// <summary>The stars of the night: those a person set, else those the measured night's score gives; nought when neither.</summary>
    public static int Quality(int typedQuality, MeasuredNight? measured) =>
        typedQuality > 0 ? typedQuality : measured?.Stars ?? 0;

    /// <summary>From one time of day to the next time the clock shows the other: a night goes over midnight.</summary>
    public static TimeSpan Between(TimeSpan start, TimeSpan end)
    {
        var length = end - start;
        return length < TimeSpan.Zero ? length + TimeSpan.FromHours(24) : length;
    }
}

/// <summary>The nights Apple Health measured, as the day screen shows them (spec 23, D17 to D19).</summary>
public interface IMeasuredSleep
{
    /// <summary>
    /// The measured nights of the days asked for, by day. Empty where sleep is not read from Health:
    /// what the day screen does not show is not counted anywhere either.
    /// </summary>
    Task<IReadOnlyDictionary<DateTime, MeasuredNight>> GetNightsAsync(DateTime firstDay, DateTime lastDay);
}

public sealed class MeasuredSleep : IMeasuredSleep
{
    private static readonly IReadOnlyDictionary<DateTime, MeasuredNight> None = new Dictionary<DateTime, MeasuredNight>();

    private readonly IHealthSyncService _health;
    private readonly IHealthDayStore _days;

    public MeasuredSleep(IHealthSyncService health, IHealthDayStore days)
    {
        _health = health;
        _days = days;
    }

    public async Task<IReadOnlyDictionary<DateTime, MeasuredNight>> GetNightsAsync(DateTime firstDay, DateTime lastDay)
    {
        if (!_health.IsEnabled(HealthMetric.Sleep))
        {
            return None;
        }

        // The score of a night looks at the bedtimes of the days before it.
        var rows = await _days.GetRangeAsync(firstDay.Date.AddDays(-SleepScore.BedtimeNights), lastDay.Date).ConfigureAwait(false);
        return Nights(rows, firstDay, lastDay);
    }

    /// <summary>
    /// The nights of the days from <paramref name="firstDay"/> to <paramref name="lastDay"/> out of
    /// the rows kept. The rows may reach further back: the earlier ones are only where a night's
    /// usual bedtime is taken from.
    /// </summary>
    public static IReadOnlyDictionary<DateTime, MeasuredNight> Nights(
        IEnumerable<HealthDay>? rows, DateTime firstDay, DateTime lastDay)
    {
        var kept = (rows ?? []).Where(row => row.SleepHours is > 0).ToDictionary(row => row.Date);
        if (kept.Count == 0)
        {
            return None;
        }

        var nights = new Dictionary<DateTime, MeasuredNight>();
        foreach (var (day, row) in kept)
        {
            if (day < firstDay.Date || day > lastDay.Date)
            {
                continue;
            }

            var start = Time(row.SleepStartMinute);
            var end = Time(row.SleepEndMinute);
            var earlier = new List<TimeSpan>();
            for (var back = 1; back <= SleepScore.BedtimeNights; back++)
            {
                if (kept.TryGetValue(day.AddDays(-back), out var before) && Time(before.SleepStartMinute) is { } bedtime)
                {
                    earlier.Add(bedtime);
                }
            }

            // A row holds both times or neither; one alone is no night's ends.
            var whole = start is not null && end is not null;
            nights[day] = new MeasuredNight(
                whole ? start : null,
                whole ? end : null,
                row.SleepHours!.Value,
                SleepScore.Of(row.SleepHours.Value, whole ? start : null, whole ? end : null, earlier));
        }

        return nights;
    }

    private static TimeSpan? Time(int? minute) => minute is { } value ? TimeSpan.FromMinutes(value) : null;
}
