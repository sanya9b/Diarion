using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;

namespace Diarion.Services.Workouts;

/// <summary>
/// When the reminders of a training plan fall (spec 22, D8): one on each of the person's training
/// days, at the time they chose.
/// </summary>
public static class WorkoutReminderMoments
{
    /// <summary>
    /// How many reminders are placed ahead. They are placed one by one and not as a weekly repeat,
    /// because a repeat cannot stay silent on the day the workout is already done, nor stop when
    /// the plan does. Each opening of the app, each session and each change of the plan places
    /// them anew, so the number only says how long a person who never opens the app is still
    /// reminded: ten training days, then silence.
    /// </summary>
    public const int MaxAhead = 10;

    /// <summary>
    /// The moments still to come, nearest first: the person's training days from today on, no more
    /// than the plan has days left and no more than <see cref="MaxAhead"/>. Today is among them
    /// only while a workout of the plan still waits and the time has not passed. A day missed is
    /// not chased on the days of rest after it: the reminder is one for a training day.
    /// </summary>
    public static IReadOnlyList<DateTime> For(WorkoutPlanStatus? plan, TimeSpan timeOfDay, DateTime now)
    {
        if (plan is null || !plan.IsActive) return [];

        var wanted = Math.Min(MaxAhead, plan.TotalDays - plan.DaysDone.Count);
        var moments = new List<DateTime>();
        var today = now.Date;

        // A schedule has at least one day in every seven, so this many days hold every moment wanted.
        for (var ahead = 0; moments.Count < wanted && ahead <= MaxAhead * 7; ahead++)
        {
            var day = today.AddDays(ahead);
            if (day < plan.Run.StartDate.Date || !plan.Run.Schedule.IsOccurrenceOn(day)) continue;

            var moment = day.Add(timeOfDay);
            if (ahead == 0 && (moment <= now || !plan.IsDueOn(today))) continue;

            moments.Add(moment);
        }

        return moments;
    }
}

/// <summary>Keeps the reminders of the training plan in step with the plan and the settings.</summary>
public interface IWorkoutReminderService
{
    /// <summary>
    /// Places the reminders anew from what the profile and the plan say now, or takes them away
    /// when there is nothing to remind of. Never throws: a reminder is not worth a failure of what
    /// the person was doing.
    /// </summary>
    Task RefreshAsync();
}

/// <summary>
/// The reminder of a training day (spec 22, D8). It is there only while a plan is being followed
/// and the person asked for it: without a plan there is no "training day" to speak of.
/// <para>
/// Every reminder names the workout that comes next in the plan. That is true whenever it fires:
/// the plan goes by sessions, so the next workout stays the next one until a session is recorded,
/// and a recorded session places the reminders anew.
/// </para>
/// </summary>
public sealed class WorkoutReminderService : IWorkoutReminderService, IDisposable
{
    private readonly IWorkoutService _workouts;
    private readonly IProfileService _profiles;
    private readonly INotificationService _notifications;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public WorkoutReminderService(
        IWorkoutService workouts,
        IProfileService profiles,
        INotificationService notifications,
        TimeProvider time)
    {
        _workouts = workouts;
        _profiles = profiles;
        _notifications = notifications;
        _time = time;
    }

    public void Dispose() => _gate.Dispose();

    public async Task RefreshAsync()
    {
        // One at a time: two changes in a row must not leave the reminders of the earlier one.
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var profile = await _profiles.GetUserProfileAsync().ConfigureAwait(false);
            var plan = profile.IsWorkoutReminderEnabled
                ? await _workouts.GetActivePlanAsync().ConfigureAwait(false)
                : null;
            var moments = WorkoutReminderMoments.For(plan, profile.WorkoutReminderTime, _time.GetLocalNow().DateTime);

            if (moments.Count == 0 || plan?.NextDay is not { } next)
            {
                _notifications.CancelWorkoutReminders();
                return;
            }

            _notifications.ScheduleWorkoutReminders(
                AppResources.WorkoutReminderTitle,
                string.Format(
                    AppResources.Culture ?? CultureInfo.CurrentCulture,
                    AppResources.WorkoutPlanCardTodayFormat,
                    WorkoutText.WorkoutName(next.Workout)),
                moments);
        }
        catch (Exception ex)
        {
            // The next change, or the next start of the app, places them again.
            System.Diagnostics.Debug.WriteLine($"Workout reminders were not placed: {ex}");
        }
        finally
        {
            _gate.Release();
        }
    }
}
