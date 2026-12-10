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
    /// The other metric of the same rows is left alone.
    /// </summary>
    Task ReplaceAsync(HealthMetric metric, DateTime firstDay, DateTime lastDay, IReadOnlyDictionary<DateTime, double> values);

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
        Task.Run(() =>
        {
            var days = Days;
            var existing = Range(firstDay, lastDay).ToDictionary(row => row.Id);

            for (var day = firstDay.Date; day <= lastDay.Date; day = day.AddDays(1))
            {
                var key = HealthDay.KeyOf(day);
                double? value = values.TryGetValue(day, out var found) ? found : null;

                if (!existing.TryGetValue(key, out var row))
                {
                    if (value is null)
                    {
                        continue;
                    }

                    row = new HealthDay { Id = key };
                }
                else if (Same(row, metric, value))
                {
                    // Most of a window read again says what it said before: nothing to write.
                    continue;
                }

                Set(row, metric, value);
                Save(days, row);
            }
        });

    public Task ClearAsync(HealthMetric metric) =>
        Task.Run(() =>
        {
            var days = Days;
            foreach (var row in days.FindAll().ToList())
            {
                if (Same(row, metric, null))
                {
                    continue;
                }

                Set(row, metric, null);
                Save(days, row);
            }
        });

    public Task<DateTime?> LatestDayAsync(HealthMetric metric) =>
        Task.Run<DateTime?>(() =>
        {
            var newest = Days.FindAll()
                .Where(row => !Same(row, metric, null))
                .Select(row => (int?)row.Id)
                .Max();
            return newest is { } key ? HealthDay.DayOf(key) : null;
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

    private static bool Same(HealthDay row, HealthMetric metric, double? value) => metric switch
    {
        HealthMetric.Sleep => Nullable.Equals(row.SleepHours, value),
        _ => Nullable.Equals(row.Steps, ToSteps(value)),
    };

    private static void Set(HealthDay row, HealthMetric metric, double? value)
    {
        if (metric == HealthMetric.Sleep)
        {
            row.SleepHours = value;
        }
        else
        {
            row.Steps = ToSteps(value);
        }
    }

    private static int? ToSteps(double? value) => value is { } steps ? (int)Math.Round(steps) : null;
}
