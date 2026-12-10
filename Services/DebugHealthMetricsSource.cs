#if DEBUG
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Diarion.Services.Health;

namespace Diarion.Services;

/// <summary>
/// A made-up Apple Health for a sandbox run (<see cref="DebugSandbox.FakesHealth"/>): a night and a
/// step count for every day asked about, the same for the same date every time. It exists so that
/// the card in Profile, and what the card feeds, can be looked at where there is no Health at all.
/// Debug builds only.
/// </summary>
internal sealed class DebugHealthMetricsSource : IHealthMetricsSource
{
    public bool IsAvailable => true;

    public Task<bool> RequestReadAccessAsync(HealthMetric metric, CancellationToken cancellationToken = default) =>
        Task.FromResult(true);

    public Task<IReadOnlyList<SleepSpan>> GetSleepAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default)
    {
        var spans = new List<SleepSpan>();
        for (var day = from.LocalDateTime.Date; day <= to.LocalDateTime.Date; day = day.AddDays(1))
        {
            // To bed between 22:30 and 00:20 the evening before, up after six to eight and a half hours.
            var seed = Seed(day);
            var start = new DateTimeOffset(DateTime.SpecifyKind(day.AddHours(-1.5).AddMinutes(seed % 110), DateTimeKind.Local));
            var end = start.AddHours(6).AddMinutes(seed / 7 % 150);
            if (start >= from && end <= to)
            {
                spans.Add(new SleepSpan(start, end, Asleep: true));
            }
        }

        return Task.FromResult<IReadOnlyList<SleepSpan>>(spans);
    }

    public Task<IReadOnlyDictionary<DateTime, int>> GetStepsAsync(DateTime firstDay, DateTime lastDay, CancellationToken cancellationToken = default)
    {
        var steps = new Dictionary<DateTime, int>();
        for (var day = firstDay.Date; day <= lastDay.Date; day = day.AddDays(1))
        {
            steps[day] = 2500 + Seed(day) % 9000;
        }

        return Task.FromResult<IReadOnlyDictionary<DateTime, int>>(steps);
    }

    /// <summary>A number that depends on the date alone, scattered enough to look like days differ.</summary>
    private static int Seed(DateTime day) =>
        (int)((ulong)(day.Date.Ticks / TimeSpan.TicksPerDay) * 2654435761UL % 100000UL);
}
#endif
