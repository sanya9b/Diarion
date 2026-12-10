using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Diarion.Services.Health;

/// <summary>The two things read from Apple Health (spec 23, D1). Each has a switch of its own.</summary>
public enum HealthMetric
{
    Sleep,
    Steps,
}

/// <summary>
/// One stretch of sleep as Health holds it. <paramref name="Asleep"/> is false for "in bed", which is
/// all an iPhone without a watch knows; the moments are absolute, so a night across a clock change
/// has its true length.
/// </summary>
public readonly record struct SleepSpan(DateTimeOffset Start, DateTimeOffset End, bool Asleep);

/// <summary>
/// Apple Health as the app needs it (spec 23, R1). Read only, two kinds of data, no HealthKit type
/// on this side. Nothing here is called before the person has switched the metric on.
/// </summary>
public interface IHealthMetricsSource
{
    /// <summary>False where there is no Health at all: Android, Windows, an iPad without it.</summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Shows the system's sheet for reading this one metric. True when the sheet has been dealt with;
    /// it does not say what the person answered, because the system does not tell an app whether
    /// reading was allowed.
    /// </summary>
    Task<bool> RequestReadAccessAsync(HealthMetric metric, CancellationToken cancellationToken = default);

    /// <summary>Every stretch of sleep that touches the period, from every device, overlaps and all.</summary>
    Task<IReadOnlyList<SleepSpan>> GetSleepAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default);

    /// <summary>
    /// Steps per calendar day of the phone's own clock, as Health adds them up (it does not count the
    /// phone and the watch twice). A day without a sample is absent.
    /// </summary>
    Task<IReadOnlyDictionary<DateTime, int>> GetStepsAsync(DateTime firstDay, DateTime lastDay, CancellationToken cancellationToken = default);
}

/// <summary>Where there is no Health: Android, Windows, tests.</summary>
public sealed class NullHealthMetricsSource : IHealthMetricsSource
{
    public bool IsAvailable => false;

    public Task<bool> RequestReadAccessAsync(HealthMetric metric, CancellationToken cancellationToken = default) =>
        Task.FromResult(false);

    public Task<IReadOnlyList<SleepSpan>> GetSleepAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<SleepSpan>>(Array.Empty<SleepSpan>());

    public Task<IReadOnlyDictionary<DateTime, int>> GetStepsAsync(DateTime firstDay, DateTime lastDay, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyDictionary<DateTime, int>>(new Dictionary<DateTime, int>());
}
