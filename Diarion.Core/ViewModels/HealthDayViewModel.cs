using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Diarion.Resources.Localization;
using Diarion.Services.Health;

namespace Diarion.ViewModels;

/// <summary>
/// What Apple Health measured for the day being looked at, as the day screen shows it (spec 23, D16
/// and D17). The owner's word after build 66 (2026-12-10): no "Apple Health" written beside the
/// numbers; the night stands in the "Sleep" block the way a typed one does, its beginning and end
/// filled in by themselves and its length in the block's header; the steps are a row under the
/// health rating.
/// <para>
/// Nothing is shown for a metric whose switch is off. A past day shows what the database keeps;
/// today shows the steps walked so far, asked of Health at that moment and kept nowhere, because a
/// day that is not over is not stored (spec 23, D7). Nothing here is written into the day's entry:
/// the night is handed to the entry's view model to show where nothing is typed
/// (<see cref="DiaryEntryViewModel.ShowMeasuredSleep"/>), and what a person typed stays theirs.
/// </para>
/// </summary>
public partial class HealthDayViewModel : ObservableObject
{
    /// <summary>How long today's steps are waited for: the day's own load stands behind this one.</summary>
    public static readonly TimeSpan LiveReadPatience = TimeSpan.FromSeconds(5);

    private readonly IHealthSyncService _health;
    private readonly IHealthDayStore _days;
    private readonly IMeasuredSleep _measuredSleep;
    private readonly TimeProvider _time;

    // The thread the screen lives on: Health says "changed" from wherever its reading ended.
    private readonly SynchronizationContext? _screen;
    private int _load;

    public HealthDayViewModel(IHealthSyncService health, IHealthDayStore days, IMeasuredSleep measuredSleep, TimeProvider time)
    {
        _health = health;
        _days = days;
        _measuredSleep = measuredSleep;
        _time = time;
        _screen = SynchronizationContext.Current;

        // The day screen lives as long as the app does, and so does this.
        _health.Changed += OnHealthChanged;
    }

    /// <summary>The day the numbers below are of; null before the first day was asked for.</summary>
    public DateTime? Day { get; private set; }

    /// <summary>When the night that ended on the day began, by the clock; null when there is none to show.</summary>
    public TimeSpan? SleepStart { get; private set; }

    /// <summary>When that night ended.</summary>
    public TimeSpan? SleepEnd { get; private set; }

    /// <summary>
    /// Hours asleep in that night. Shown only for a night kept without its times, which is one an
    /// earlier build stored and Health has not been read again for.
    /// </summary>
    public double? SleepHours { get; private set; }

    /// <summary>
    /// The stars that night's score gives (spec 23, D19), for the day's entry to show where the
    /// person set none; nought when there is no night, or it was kept without its times.
    /// </summary>
    public int SleepQuality { get; private set; }

    /// <summary>"8,432" for the day, in the app's language; empty when there is nothing to show.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSteps))]
    private string _steps = string.Empty;

    public bool HasSteps => Steps.Length > 0;

    /// <summary>
    /// The day has been read, here or again after Health changed: the night above is the one to
    /// show. Raised on the thread the read ended on, which is the screen's.
    /// </summary>
    public event EventHandler? Loaded;

    /// <summary>Reads what there is for the day. Never throws: a day is shown without Health's numbers rather than not at all.</summary>
    public async Task LoadAsync(DateTime date)
    {
        var day = date.Date;
        Day = day;
        var load = Interlocked.Increment(ref _load);

        TimeSpan? sleepStart = null;
        TimeSpan? sleepEnd = null;
        double? sleepHours = null;
        var sleepQuality = 0;
        var steps = string.Empty;
        try
        {
            // Empty where sleep is not read from Health: the switch is asked there.
            if ((await _measuredSleep.GetNightsAsync(day, day)).TryGetValue(day, out var night))
            {
                sleepHours = night.Hours;
                sleepStart = night.Start;
                sleepEnd = night.End;
                sleepQuality = night.Stars;
            }

            if (_health.IsEnabled(HealthMetric.Steps))
            {
                var count = day == _time.GetLocalNow().Date
                    ? await StepsTodayAsync()
                    : (await _days.GetRangeAsync(day, day)).FirstOrDefault()?.Steps;
                if (count is > 0)
                {
                    steps = count.Value.ToString("N0", Culture);
                }
            }
        }
        catch (Exception ex)
        {
            // Health that is slow or silent is among these: the day is shown without its numbers.
            System.Diagnostics.Debug.WriteLine($"Health's numbers of the day could not be read: {ex}");
        }

        // Another day was asked for while this one was being read: its answer is the one to show.
        if (load != Volatile.Read(ref _load))
        {
            return;
        }

        SleepStart = sleepStart;
        SleepEnd = sleepEnd;
        SleepHours = sleepHours;
        SleepQuality = sleepQuality;
        Steps = steps;
        Loaded?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Today's steps as Health has them now. The day screen waits for Health this long and no longer.</summary>
    private async Task<int?> StepsTodayAsync()
    {
        using var patience = new CancellationTokenSource(LiveReadPatience);
        return await _health.GetStepsTodayAsync(patience.Token);
    }

    private void OnHealthChanged(object? sender, EventArgs e)
    {
        if (Day is not { } day)
        {
            return;
        }

        if (_screen is null || ReferenceEquals(SynchronizationContext.Current, _screen))
        {
            _ = LoadAsync(day);
        }
        else
        {
            _screen.Post(_ => _ = LoadAsync(day), null);
        }
    }

    private static CultureInfo Culture => AppResources.Culture ?? CultureInfo.CurrentCulture;
}
