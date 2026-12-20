using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Models;
using Diarion.Resources.Localization;

namespace Diarion.Services;

/// <summary>When the reminder of the next period comes, and how many days ahead of it that is.</summary>
public readonly record struct CycleReminderPlan(DateTime Moment, int DaysBefore);

/// <summary>
/// When the one reminder of the next period falls (spec 24, A3): at nine in the morning, the chosen
/// number of days before the expected day.
/// <para>
/// One reminder and no more. The day after next cannot be known before the next period is recorded:
/// the forecast does not roll forward past an expected day that went by, and a reminder counted from
/// a period that never came would be a guess dressed as a date.
/// </para>
/// Pure: "now" is passed in, and the forecast must be the one described for today.
/// </summary>
public static class CycleReminderPlanner
{
    /// <summary>The morning, so that the day ahead can still be planned around it.</summary>
    public static readonly TimeSpan TimeOfDay = new(9, 0, 0);

    /// <summary>
    /// The reminder to place, or null when there is none: the calendar or the reminder is off, the
    /// cycle is on pause or nothing is recorded (no expected day either way), or the moment has
    /// passed. A moment that has passed is not made up for: by then the health block says the same
    /// on the home screen.
    /// </summary>
    public static CycleReminderPlan? For(UserProfile? profile, CycleForecast? forecastForToday, DateTime now)
    {
        if (profile is not { IsCycleTrackingActive: true, IsCycleReminderEnabled: true }) return null;
        if (forecastForToday is not { IsAvailable: true, PredictedNextStart: DateTime expected }) return null;

        var daysBefore = profile.GetNormalizedCycleReminderDaysBefore();
        var moment = expected.Date.AddDays(-daysBefore).Add(TimeOfDay);

        return moment > now ? new CycleReminderPlan(moment, daysBefore) : null;
    }
}

/// <summary>Keeps the reminder of the next period in step with the records and the settings.</summary>
public interface ICycleReminderService
{
    /// <summary>
    /// Places the reminder for this launch and from then on follows every change of the recorded
    /// periods. Changes of the settings are told by the settings screen through <see cref="RefreshAsync"/>.
    /// </summary>
    void Start();

    /// <summary>
    /// Places the reminder anew from what the profile and the records say now, or takes it away when
    /// there is nothing to remind of. Never throws: a reminder is not worth a failure of what the
    /// person was doing.
    /// </summary>
    Task RefreshAsync();
}

/// <summary>
/// The reminder that a period is expected in a few days (spec 24, A3).
/// <para>
/// What it says on the lock screen names neither a period nor a cycle: a lock screen is read by
/// whoever is near the phone. It says that something from the calendar is expected and in how many
/// days; the person who switched it on knows what.
/// </para>
/// </summary>
public sealed class CycleReminderService : ICycleReminderService, IDisposable
{
    private readonly ICycleLogService _cycleLog;
    private readonly IProfileService _profiles;
    private readonly INotificationService _notifications;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public CycleReminderService(
        ICycleLogService cycleLog,
        IProfileService profiles,
        INotificationService notifications,
        TimeProvider time)
    {
        _cycleLog = cycleLog;
        _profiles = profiles;
        _notifications = notifications;
        _time = time;
    }

    public void Start()
    {
        // A period recorded or removed moves the expected day, and the reminder with it. A period that
        // ends a pause is told the same way, after the profile is saved.
        WeakReferenceMessenger.Default.Unregister<CycleLogChangedMessage>(this);
        WeakReferenceMessenger.Default.Register<CycleLogChangedMessage>(
            this, static (recipient, message) => ((CycleReminderService)recipient).Follow());

        // Off the first frame's path: it reads the profile and the records from the database.
        _ = Task.Run(RefreshAsync);
    }

    /// <summary>Nothing to wait for and nothing to catch: <see cref="RefreshAsync"/> never throws.</summary>
    private void Follow() => _ = RefreshAsync();

    public void Dispose()
    {
        WeakReferenceMessenger.Default.Unregister<CycleLogChangedMessage>(this);
        _gate.Dispose();
    }

    public async Task RefreshAsync()
    {
        // One at a time: two changes in a row must not leave the reminder of the earlier one.
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var profile = await _profiles.GetUserProfileAsync().ConfigureAwait(false);
            var plan = await PlanAsync(profile).ConfigureAwait(false);

            if (plan is not { } reminder)
            {
                _notifications.CancelCycleReminder();
                return;
            }

            _notifications.ScheduleCycleReminder(AppResources.CycleReminderTitle, TextFor(reminder.DaysBefore), reminder.Moment);
        }
        catch (Exception ex)
        {
            // The next change, or the next start of the app, places it again.
            System.Diagnostics.Debug.WriteLine($"The cycle reminder was not placed: {ex}");
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<CycleReminderPlan?> PlanAsync(UserProfile? profile)
    {
        // The records are not read for someone who asked for no reminder.
        if (profile is not { IsCycleTrackingActive: true, IsCycleReminderEnabled: true }) return null;

        var now = _time.GetLocalNow().DateTime;
        var history = CycleForecastCalculator.BuildHistory(await _cycleLog.GetMarkedDatesAsync().ConfigureAwait(false));
        var forecast = CycleForecastCalculator.Describe(history, profile, now.Date, now.Date);

        return CycleReminderPlanner.For(profile, forecast, now);
    }

    /// <summary>"Expected in 2 days", or "tomorrow": true at the moment the reminder comes.</summary>
    public static string TextFor(int daysBefore) => daysBefore == 1
        ? AppResources.CycleReminderBodyTomorrow
        : string.Format(AppResources.Culture ?? CultureInfo.CurrentCulture, AppResources.CycleReminderBodyDaysFormat, daysBefore);
}
