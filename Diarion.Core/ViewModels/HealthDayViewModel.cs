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
/// What Apple Health measured for the day being looked at, as the day screen shows it (spec 23, D16;
/// the owner's word of 2026-12-10: switches on, permission given, and nothing to be seen in the
/// day's blocks). The night's sleep stands in the "Sleep" block and the steps in the "Health" block,
/// each named as coming from Apple Health.
/// <para>
/// Nothing is shown for a metric whose switch is off. A past day shows what the database keeps;
/// today shows the steps walked so far, asked of Health at that moment and kept nowhere, because a
/// day that is not over is not stored (spec 23, D7). Nothing here is typed and nothing is written
/// into the day's entry: what a person typed about their sleep stays theirs, beside it.
/// </para>
/// </summary>
public partial class HealthDayViewModel : ObservableObject
{
    /// <summary>How long today's steps are waited for: the day's own load stands behind this one.</summary>
    public static readonly TimeSpan LiveReadPatience = TimeSpan.FromSeconds(5);

    private readonly IHealthSyncService _health;
    private readonly IHealthDayStore _days;
    private readonly TimeProvider _time;

    // The thread the screen lives on: Health says "changed" from wherever its reading ended.
    private readonly SynchronizationContext? _screen;
    private DateTime? _day;
    private int _load;

    public HealthDayViewModel(IHealthSyncService health, IHealthDayStore days, TimeProvider time)
    {
        _health = health;
        _days = days;
        _time = time;
        _screen = SynchronizationContext.Current;

        // The day screen lives as long as the app does, and so does this.
        _health.Changed += OnHealthChanged;
    }

    /// <summary>"Apple Health: 07 h 25 min" for the night that ended on the day; empty when there is nothing to show.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSleep))]
    private string _sleep = string.Empty;

    /// <summary>"8,432 · Apple Health" for the day; empty when there is nothing to show.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSteps))]
    private string _steps = string.Empty;

    public bool HasSleep => Sleep.Length > 0;

    public bool HasSteps => Steps.Length > 0;

    /// <summary>Reads what there is for the day. Never throws: a day is shown without Health's numbers rather than not at all.</summary>
    public async Task LoadAsync(DateTime date)
    {
        var day = date.Date;
        _day = day;
        var load = Interlocked.Increment(ref _load);

        var sleep = string.Empty;
        var steps = string.Empty;
        try
        {
            var sleepOn = _health.IsEnabled(HealthMetric.Sleep);
            var stepsOn = _health.IsEnabled(HealthMetric.Steps);
            if (sleepOn || stepsOn)
            {
                var row = (await _days.GetRangeAsync(day, day)).FirstOrDefault();

                if (sleepOn && row?.SleepHours is { } hours && hours > 0)
                {
                    sleep = SleepText(hours);
                }

                if (stepsOn)
                {
                    var count = day == _time.GetLocalNow().Date ? await StepsTodayAsync() : row?.Steps;
                    if (count is > 0)
                    {
                        steps = StepsText(count.Value);
                    }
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

        Sleep = sleep;
        Steps = steps;
    }

    /// <summary>Today's steps as Health has them now. The day screen waits for Health this long and no longer.</summary>
    private async Task<int?> StepsTodayAsync()
    {
        using var patience = new CancellationTokenSource(LiveReadPatience);
        return await _health.GetStepsTodayAsync(patience.Token);
    }

    private void OnHealthChanged(object? sender, EventArgs e)
    {
        if (_day is not { } day)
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

    /// <summary>The same shape as the typed duration in the block's header, so that the two read alike.</summary>
    private static string SleepText(double hours)
    {
        var minutes = (int)Math.Round(hours * 60, MidpointRounding.AwayFromZero);
        var duration = $"{minutes / 60:00} {AppResources.HoursShort} {minutes % 60:00} {AppResources.MinutesShort}";
        return string.Format(Culture, AppResources.HealthDaySleepFormat, duration);
    }

    private static string StepsText(int count) =>
        string.Format(Culture, AppResources.HealthDayStepsFormat, count.ToString("N0", Culture));

    private static CultureInfo Culture => AppResources.Culture ?? CultureInfo.CurrentCulture;
}
