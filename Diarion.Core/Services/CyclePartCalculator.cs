using System;
using System.Collections.Generic;
using System.Linq;
using Diarion.Models;

namespace Diarion.Services;

/// <summary>
/// Cuts the recorded cycles into their parts (spec 24, B), so that a day's mood, sleep or spending
/// can be asked "which part of the cycle was that".
///
/// Only a cycle recorded from its start to the start of the next one is cut, and only when its
/// length is plausible. The cycle still running has no known end, so nobody can say yet which of its
/// days were the last five; a stretch of sixty days between two marks is a hole in the record, not a
/// cycle. Both are left out instead of guessed, which is why this reads the record and never the
/// forecast.
///
/// One rule for the factor "days before a period" and for the chart of the cycle tab: both ask this
/// class, so the two cannot disagree about which days were which.
///
/// Pure and deterministic.
/// </summary>
public static class CyclePartCalculator
{
    /// <summary>How many days before the next period count as "before a period".</summary>
    public const int DaysBeforePeriod = 5;

    /// <summary>How many of the latest cycles the chart of the cycle tab looks at: about a year.</summary>
    public const int ChartedCycles = 12;

    /// <summary>Fewer days with a value than this, and a part of the cycle shows no number.</summary>
    public const int MinDaysPerPart = 3;

    /// <summary>The parts in the order of the days of a cycle.</summary>
    public static IReadOnlyList<CyclePart> Parts { get; } = new[]
    {
        CyclePart.Period, CyclePart.AfterPeriod, CyclePart.Middle, CyclePart.BeforePeriod
    };

    /// <summary>
    /// Gives each day of the complete cycles its part.
    /// </summary>
    /// <param name="history">The record, as <see cref="CycleForecastCalculator.BuildHistory"/> reads it.</param>
    /// <param name="latestCycles">Take only this many of the latest complete cycles; all of them when null.</param>
    public static CyclePartDays Label(CycleHistory? history, int? latestCycles = null)
    {
        var episodes = history?.Episodes;
        if (episodes is not { Count: > 1 }) return CyclePartDays.Empty;

        var cycles = new List<(CycleEpisode Period, DateTime NextStart)>();
        for (var i = 1; i < episodes.Count; i++)
        {
            var length = (episodes[i].Start.Date - episodes[i - 1].Start.Date).Days;
            if (length is >= CycleForecastCalculator.MinPlausibleCycleDays
                       and <= CycleForecastCalculator.MaxPlausibleCycleDays)
            {
                cycles.Add((episodes[i - 1], episodes[i].Start.Date));
            }
        }

        if (latestCycles is int keep && cycles.Count > keep)
        {
            cycles = cycles.Skip(cycles.Count - Math.Max(0, keep)).ToList();
        }

        if (cycles.Count == 0) return CyclePartDays.Empty;

        var days = new Dictionary<DateTime, CyclePart>();
        foreach (var (period, nextStart) in cycles)
        {
            var periodEnd = period.End.Date;
            var firstBefore = nextStart.AddDays(-DaysBeforePeriod);

            // What lies between the period and the last days is halved. An odd day goes to the first
            // half: a choice with no meaning behind it, made once here so that it is the same everywhere.
            var betweenFrom = periodEnd.AddDays(1);
            var between = Math.Max(0, (firstBefore - betweenFrom).Days);
            var middleFrom = betweenFrom.AddDays((between + 1) / 2);

            for (var day = period.Start.Date; day < nextStart; day = day.AddDays(1))
            {
                // The period is asked first: a marked day is a period day even when a long period
                // runs into the last five days of a short cycle.
                days[day] = day <= periodEnd ? CyclePart.Period
                    : day >= firstBefore ? CyclePart.BeforePeriod
                    : day < middleFrom ? CyclePart.AfterPeriod
                    : CyclePart.Middle;
            }
        }

        return new CyclePartDays
        {
            Days = days,
            CycleCount = cycles.Count,
            From = cycles[0].Period.Start.Date,
            To = cycles[^1].NextStart.AddDays(-1)
        };
    }

    /// <summary>
    /// The mean of a daily number in each part of the cycle. Always the four parts, in order; a part
    /// none of whose days had a value comes back with zero days.
    /// </summary>
    public static IReadOnlyList<CyclePartAverage> Average(
        CyclePartDays? labelled, IReadOnlyDictionary<DateTime, double>? values)
    {
        var sums = new double[Parts.Count];
        var counts = new int[Parts.Count];

        if (labelled is not null && values is not null)
        {
            foreach (var (day, part) in labelled.Days)
            {
                if (values.TryGetValue(day, out var value))
                {
                    sums[(int)part] += value;
                    counts[(int)part]++;
                }
            }
        }

        return Parts
            .Select(p => new CyclePartAverage(p, counts[(int)p] > 0 ? sums[(int)p] / counts[(int)p] : 0, counts[(int)p]))
            .ToList();
    }

    /// <summary>
    /// Whether a number can be compared across the cycle at all: two parts at least must each stand
    /// on <see cref="MinDaysPerPart"/> days. One bar alone compares nothing.
    /// </summary>
    public static bool CanCompare(IReadOnlyList<CyclePartAverage>? averages) =>
        averages is not null && averages.Count(a => a.Days >= MinDaysPerPart) >= 2;
}
