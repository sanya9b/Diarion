using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Diarion.Services;

public interface INotificationService
{
    /// <summary>
    /// A one-shot reminder for a task. With <paramref name="spoken"/> the task is also read aloud by the
    /// device's own synthesizer when the reminder fires (spec 19); the platform decides how — a
    /// pre-rendered sound on the notification, or speech at the moment it arrives.
    /// </summary>
    void ScheduleTodoReminder(Guid todoId, string title, string description, DateTime targetTime, bool spoken = false);
    void CancelTodoReminder(Guid todoId);

    /// <summary>
    /// Schedules a repeating reminder for a habit at <paramref name="timeOfDay"/>. When
    /// <paramref name="weekdays"/> is null or empty the reminder repeats daily; otherwise it repeats
    /// weekly on each listed weekday (<c>(int)DayOfWeek</c>). Replaces any existing reminder for the habit.
    /// </summary>
    void ScheduleHabitReminder(Guid habitId, string habitName, TimeSpan timeOfDay, IReadOnlyList<int>? weekdays);
    void CancelHabitReminder(Guid habitId);

    /// <summary>
    /// A standing reminder for a repeating task, using the platform's own repeat so it fires whether or
    /// not the app has been opened. Null or empty <paramref name="weekdays"/> repeats daily; otherwise
    /// weekly on each listed weekday (<c>(int)DayOfWeek</c>). Replaces any existing one for the rule.
    /// </summary>
    void ScheduleRepeatingTaskReminder(Guid ruleId, string title, TimeSpan timeOfDay, IReadOnlyList<int>? weekdays, bool spoken = false);

    /// <summary>
    /// One reminder per listed moment, for the rules no platform repeat can express — every N days, or a
    /// day of the month, or anything that stops on a date. Replaces any existing ones for the rule.
    /// </summary>
    void ScheduleTaskOccurrenceReminders(Guid ruleId, string title, IReadOnlyList<DateTime> moments, bool spoken = false);

    void CancelRepeatingTaskReminder(Guid ruleId);

    /// <summary>Schedules a repeating daily reminder to write the diary at the given time of day.</summary>
    void ScheduleDailyJournalReminder(TimeSpan timeOfDay);
    void CancelDailyJournalReminder();

    /// <summary>
    /// One reminder per listed moment that a workout of the training plan waits (spec 22, D8).
    /// They are placed one by one, not as a repeat: a day whose workout is done stays silent, and
    /// the reminders end with the plan. Replaces the ones placed before.
    /// </summary>
    void ScheduleWorkoutReminders(string title, string text, IReadOnlyList<DateTime> moments);
    void CancelWorkoutReminders();

    /// <summary>
    /// The one reminder that a period is expected in a few days (spec 24, A3). Placed for a single
    /// moment and not as a repeat: the expected day moves with every period recorded. Replaces the
    /// one placed before.
    /// </summary>
    void ScheduleCycleReminder(string title, string text, DateTime moment);
    void CancelCycleReminder();

    Task<bool> RequestPermissionsAsync();
}