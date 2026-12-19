using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Diarion.Services.Store;

namespace Diarion.Services.Health;

/// <summary>
/// Brings sleep and steps from Apple Health into the database, for the metrics the person has
/// switched on (spec 23, R5). The correlations then read the database and never Health itself.
/// </summary>
public interface IHealthSyncService
{
    /// <summary>False where there is no Health: the card is not shown there at all.</summary>
    bool IsAvailable { get; }

    bool IsEnabled(HealthMetric metric);

    /// <summary>
    /// On: the system's sheet for this one metric, then the first reading. Off: no more reading, and
    /// everything gathered for the metric is deleted (spec 23, D13). False when it could not be
    /// switched on (no Health here, or the sheet failed).
    /// </summary>
    Task<bool> SetEnabledAsync(HealthMetric metric, bool enabled, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads Health for what is switched on. Called when the app comes to the front; does nothing
    /// when the last reading was a short while ago, unless <paramref name="force"/>. True when
    /// Health was read.
    /// </summary>
    Task<bool> SyncAsync(bool force = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether Health gave anything for this metric in the last <see cref="HealthSyncService.QuietDays"/>
    /// days. A switch that is on with nothing behind it is how a refusal on the system's sheet looks
    /// from here (spec 23, D4).
    /// </summary>
    Task<bool> HasRecentDataAsync(HealthMetric metric);

    /// <summary>
    /// Today's steps so far, asked of Health now and kept nowhere: today is not over, so it is not
    /// stored and takes no part in the hypotheses; the day screen shows it. Null when steps are
    /// switched off, there is no Health here, Health does not answer, or nothing was walked yet.
    /// </summary>
    Task<int?> GetStepsTodayAsync(CancellationToken cancellationToken = default);

    /// <summary>Stored days changed: a screen that shows them or counts with them may want to read again.</summary>
    event EventHandler? Changed;
}

public sealed class HealthSyncService : IHealthSyncService
{
    /// <summary>How far back the first reading goes: a year of hypotheses and a month to spare.</summary>
    public const int HistoryDays = 400;

    /// <summary>
    /// How many days before the newest stored one are read again each time: a watch hands a night
    /// over late, and a person can correct a record in Health.
    /// </summary>
    public const int RecheckDays = 14;

    public const int QuietDays = 30;

    /// <summary>Coming to the front more often than this does not read Health again.</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromHours(3);

    private readonly IHealthMetricsSource _source;
    private readonly IHealthConsentStore _consent;
    private readonly IHealthDayStore _store;
    private readonly IAccessGuard _access;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTimeOffset? _lastSync;

    public HealthSyncService(
        IHealthMetricsSource source,
        IHealthConsentStore consent,
        IHealthDayStore store,
        IAccessGuard? access = null,
        TimeProvider? clock = null)
    {
        _source = source;
        _consent = consent;
        _store = store;
        _access = access ?? AccessGuard.Unrestricted;
        _clock = clock ?? TimeProvider.System;
    }

    public event EventHandler? Changed;

    public bool IsAvailable => _source.IsAvailable;

    public bool IsEnabled(HealthMetric metric) => _source.IsAvailable && _consent.IsEnabled(metric);

    public async Task<bool> SetEnabledAsync(HealthMetric metric, bool enabled, CancellationToken cancellationToken = default)
    {
        if (!enabled)
        {
            // Off means the app holds none of it: the switch says the same thing to the person and
            // to the code. Allowed in read-only access too, because it is the person taking data out.
            _consent.SetEnabled(metric, false);
            await _store.ClearAsync(metric).ConfigureAwait(false);
            Changed?.Invoke(this, EventArgs.Empty);
            return true;
        }

        if (!_source.IsAvailable)
        {
            return false;
        }

        bool asked;
        try
        {
            asked = await _source.RequestReadAccessAsync(metric, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Health access request failed: {ex}");
            asked = false;
        }

        if (!asked)
        {
            return false;
        }

        _consent.SetEnabled(metric, true);
        await SyncAsync(force: true, cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<bool> SyncAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        if (!_source.IsAvailable)
        {
            return false;
        }

        var metrics = Enum.GetValues<HealthMetric>().Where(_consent.IsEnabled).ToList();
        if (metrics.Count == 0)
        {
            // Without a yes Health is not asked anything at all (spec 23, AC1).
            return false;
        }

        if (!_access.CanWrite)
        {
            // A lapsed subscription reads the diary and adds nothing to it; this is adding.
            return false;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _clock.GetUtcNow();
            if (!force && _lastSync is { } last && now - last < MinInterval)
            {
                return false;
            }

            var read = false;
            foreach (var metric in metrics)
            {
                try
                {
                    await SyncMetricAsync(metric, cancellationToken).ConfigureAwait(false);
                    read = true;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // A locked phone, Health not answering: the database stays as it was, and the
                    // next time the app comes to the front it tries again.
                    System.Diagnostics.Debug.WriteLine($"Health sync of {metric} failed: {ex}");
                }
            }

            if (read)
            {
                _lastSync = now;
                Changed?.Invoke(this, EventArgs.Empty);
            }

            return read;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> HasRecentDataAsync(HealthMetric metric)
    {
        var latest = await _store.LatestDayAsync(metric).ConfigureAwait(false);
        return latest is { } day && day >= Today().AddDays(-QuietDays);
    }

    public async Task<int?> GetStepsTodayAsync(CancellationToken cancellationToken = default)
    {
        if (!IsEnabled(HealthMetric.Steps))
        {
            return null;
        }

        var today = Today();
        try
        {
            var steps = await _source.GetStepsAsync(today, today, cancellationToken).ConfigureAwait(false);
            foreach (var (day, count) in steps)
            {
                if (day.Date == today)
                {
                    return count > 0 ? count : null;
                }
            }

            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // A locked phone, Health not answering: the day screen shows the day without the number.
            System.Diagnostics.Debug.WriteLine($"Reading today's steps failed: {ex}");
            return null;
        }
    }

    private DateTime Today() => _clock.GetLocalNow().Date;

    private async Task SyncMetricAsync(HealthMetric metric, CancellationToken cancellationToken)
    {
        var today = Today();
        var oldest = today.AddDays(-HistoryDays);

        // Nothing stored: the whole history, which is also how the rows come back after a restore
        // from a copy that was made without them. Otherwise from a little before the newest stored
        // day, so a gap of weeks without the app is filled as well.
        var first = oldest;
        if (await _store.LatestDayAsync(metric).ConfigureAwait(false) is { } latest)
        {
            var from = (latest < today ? latest : today).AddDays(-RecheckDays);
            first = from > oldest ? from : oldest;
        }

        if (metric == HealthMetric.Sleep)
        {
            // A night an earlier build kept as its hours alone gets its times (spec 23, D17): the
            // whole history is read once more, and after that no such night is left.
            if (first > oldest && await _store.HasSleepWithoutTimesAsync(oldest).ConfigureAwait(false))
            {
                first = oldest;
            }

            // Today's night is taken: the person is awake and looking at the app.
            var zone = _clock.LocalTimeZone;
            var spans = await _source
                .GetSleepAsync(SleepNights.WindowStart(first, zone), SleepNights.WindowEnd(today, zone), cancellationToken)
                .ConfigureAwait(false);
            var nights = SleepNights.NightsByDay(spans, first, today, zone);
            await _store.ReplaceSleepAsync(first, today, nights).ConfigureAwait(false);
            return;
        }

        // Steps: whole days only. Today is not over, and a morning's steps set against a whole
        // day's mood would say that the person walks little on every day they open the app early.
        var last = today.AddDays(-1);
        var steps = await _source.GetStepsAsync(first, last, cancellationToken).ConfigureAwait(false);
        var values = new Dictionary<DateTime, double>();
        foreach (var (day, count) in steps)
        {
            // A day without a step is a day the phone stayed at home, not a day of standing still.
            if (count > 0 && day.Date >= first && day.Date <= last)
            {
                values[day.Date] = count;
            }
        }

        await _store.ReplaceAsync(HealthMetric.Steps, first, last, values).ConfigureAwait(false);
    }
}
