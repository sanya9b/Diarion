using System;
using System.Collections.Generic;

namespace Diarion.Models;

/// <summary>
/// A stretch of one recorded cycle (spec 24, B). Cut by the calendar and by what she marked, not by
/// physiology: the app does not know when she ovulates and does not pretend to. The order of the
/// members is the order of the days in a cycle, and the order the bars are drawn in.
/// </summary>
public enum CyclePart
{
    /// <summary>The days of the period that begins the cycle, a forgotten day inside it included.</summary>
    Period = 0,

    /// <summary>The first half of the days between the period and the last days before the next one.</summary>
    AfterPeriod = 1,

    /// <summary>The second half of those days.</summary>
    Middle = 2,

    /// <summary>The last days before the next period began.</summary>
    BeforePeriod = 3
}

/// <summary>
/// Every day of the cycles recorded from start to start, with the part of its cycle it falls in.
/// A day that is not here belongs to no such cycle: the one still running, a stretch with holes in
/// the record, the time before the first period on record.
/// </summary>
public sealed class CyclePartDays
{
    public static readonly CyclePartDays Empty = new();

    public IReadOnlyDictionary<DateTime, CyclePart> Days { get; init; } = new Dictionary<DateTime, CyclePart>();

    /// <summary>How many cycles the days were taken from.</summary>
    public int CycleCount { get; init; }

    /// <summary>The first day that has a part, or null when there is none.</summary>
    public DateTime? From { get; init; }

    /// <summary>The last day that has a part, or null when there is none.</summary>
    public DateTime? To { get; init; }

    public bool IsEmpty => Days.Count == 0;
}

/// <summary>What one daily number came to in one part of the cycle, and on how many days it stands.</summary>
/// <param name="Part">The part of the cycle.</param>
/// <param name="Mean">The mean of the days that had a value; zero when none had.</param>
/// <param name="Days">How many days of this part had a value.</param>
public readonly record struct CyclePartAverage(CyclePart Part, double Mean, int Days);
