using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Services.Database;
using LiteDB;

namespace Diarion.Services.Health;

/// <summary>
/// The days Health has given, as the database keeps them (spec 23, R4): one row per day.
/// </summary>
public interface IHealthDayStore
{
    /// <summary>The rows of the period, oldest first. A day nothing was measured on has no row.</summary>
    Task<IReadOnlyList<HealthDay>> GetRangeAsync(DateTime firstDay, DateTime lastDay);

    /// <summary>
    /// Makes the period say exactly what <paramref name="values"/> says for this metric: a day in the
    /// period that is not among the values loses its value, because Health no longer has one for it.
    /// The other metric of the same rows is left alone. A night given this way, as its hours
    /// alone, is kept without the times it began and ended at.
    /// </summary>
    Task ReplaceAsync(HealthMetric metric, DateTime firstDay, DateTime lastDay, IReadOnlyDictionary<DateTime, double> values);

    /// <summary>
    /// The same for sleep with all that is kept of a night (spec 23, D17): its hours and the times
    /// it began and ended at.
    /// </summary>
    Task ReplaceSleepAsync(DateTime firstDay, DateTime lastDay, IReadOnlyDictionary<DateTime, SleepNight> nights);

    /// <summary>
    /// True when a night from <paramref name="sinceDay"/> on is kept without its times: a row an
    /// earlier build wrote, which the next reading of Health has to fill.
    /// </summary>
    Task<bool> HasSleepWithoutTimesAsync(DateTime sinceDay);

    /// <summary>Forgets everything gathered for this metric (spec 23, D13).</summary>
    Task ClearAsync(HealthMetric metric);

    /// <summary>The newest day that has a value for this metric, or null when there is none.</summary>
    Task<DateTime?> LatestDayAsync(HealthMetric metric);
}

public sealed class HealthDayStore : IHealthDayStore
{
    private readonly IDatabaseContext _dbContext;

    public HealthDayStore(IDatabaseContext dbContext)
    {
        _dbContext = dbContext;
    }

    private ILiteCollection<HealthDay> Days =>
        _dbContext.GetCollection<HealthDay>(DatabaseConstants.HealthDaysCollection);

    public Task<IReadOnlyList<HealthDay>> GetRangeAsync(DateTime firstDay, DateTime lastDay) =>
        Task.Run<IReadOnlyList<HealthDay>>(() => Range(firstDay, lastDay));

    public Task ReplaceAsync(HealthMetric metric, DateTime firstDay, DateTime lastDay, IReadOnlyDictionary<DateTime, double> values) =>
        metric == HealthMetric.Sleep
            ? ReplaceEachAsync<SleepNight>(firstDay, lastDay, day => values.TryGetValue(day, out var hours) ? new SleepNight(hours) : null, SameSleep, SetSleep)
            : ReplaceEachAsync<int>(firstDay, lastDay, day => values.TryGetValue(day, out var steps) ? ToSteps(steps) : null, SameSteps, SetSteps);

    public Task ReplaceSleepAsync(DateTime firstDay, DateTime lastDay, IReadOnlyDictionary<DateTime, SleepNight> nights) =>
        ReplaceEachAsync<SleepNight>(firstDay, lastDay, day => nights.TryGetValue(day, out var night) ? night : null, SameSleep, SetSleep);

    public Task<bool> HasSleepWithoutTimesAsync(DateTime sinceDay) =>
        Task.Run(() =>
        {
            var from = HealthDay.KeyOf(sinceDay);
            return Days.Find(row => row.Id >= from)
                .Any(row => row.SleepHours is not null && (row.SleepStartMinute is null || row.SleepEndMinute is null));
        });

    public Task ClearAsync(HealthMetric metric) =>
        Task.Run(() =>
        {
            var days = Days;
            foreach (var row in days.FindAll().ToList())
            {
                if (!Has(row, metric))
                {
                    continue;
                }

                if (metric == HealthMetric.Sleep)
                {
                    SetSleep(row, null);
                }
                else
                {
                    SetSteps(row, null);
                }

                Save(days, row);
            }
        });

    public Task<DateTime?> LatestDayAsync(HealthMetric metric) =>
        Task.Run<DateTime?>(() =>
        {
            var newest = Days.FindAll()
                .Where(row => Has(row, metric))
                .Select(row => (int?)row.Id)
                .Max();
            return newest is { } key ? HealthDay.DayOf(key) : null;
        });

    /// <summary>
    /// Makes every day of the period say what <paramref name="valueOf"/> says for it, null for a
    /// day Health has nothing for.
    /// </summary>
    private Task ReplaceEachAsync<T>(
        DateTime firstDay,
        DateTime lastDay,
        Func<DateTime, T?> valueOf,
        Func<HealthDay, T?, bool> same,
        Action<HealthDay, T?> set)
        where T : struct =>
        Task.Run(() =>
        {
            var days = Days;
            var existing = Range(firstDay, lastDay).ToDictionary(row => row.Id);

            for (var day = firstDay.Date; day <= lastDay.Date; day = day.AddDays(1))
            {
                var key = HealthDay.KeyOf(day);
                var value = valueOf(day);

                if (!existing.TryGetValue(key, out var row))
                {
                    if (value is null)
                    {
                        continue;
                    }

                    row = new HealthDay { Id = key };
                }
                else if (same(row, value))
                {
                    // Most of a window read again says what it said before: nothing to write.
                    continue;
                }

                set(row, value);
                Save(days, row);
            }
        });

    private List<HealthDay> Range(DateTime firstDay, DateTime lastDay)
    {
        var from = HealthDay.KeyOf(firstDay);
        var to = HealthDay.KeyOf(lastDay);
        return Days.Find(row => row.Id >= from && row.Id <= to).OrderBy(row => row.Id).ToList();
    }

    private static void Save(ILiteCollection<HealthDay> days, HealthDay row)
    {
        if (row.IsEmpty)
        {
            days.Delete(row.Id);
        }
        else
        {
            days.Upsert(row);
        }
    }

    private static bool Has(HealthDay row, HealthMetric metric) =>
        metric == HealthMetric.Sleep ? row.SleepHours is not null : row.Steps is not null;

    private static bool SameSleep(HealthDay row, SleepNight? night) =>
        Nullable.Equals(row.SleepHours, night?.Hours)
        && Nullable.Equals(row.SleepStartMinute, Minute(night?.Start))
        && Nullable.Equals(row.SleepEndMinute, Minute(night?.End));

    private static void SetSleep(HealthDay row, SleepNight? night)
    {
        row.SleepHours = night?.Hours;
        row.SleepStartMinute = Minute(night?.Start);
        row.SleepEndMinute = Minute(night?.End);
    }

    private static bool SameSteps(HealthDay row, int? steps) => Nullable.Equals(row.Steps, steps);

    private static void SetSteps(HealthDay row, int? steps) => row.Steps = steps;

    /// <summary>A time of day as the row keeps it: whole minutes from midnight.</summary>
    private static int? Minute(TimeSpan? time) =>
        time is { } value ? (int)Math.Round(value.TotalMinutes, MidpointRounding.AwayFromZero) % (24 * 60) : null;

    private static int ToSteps(double value) => (int)Math.Round(value);
}
