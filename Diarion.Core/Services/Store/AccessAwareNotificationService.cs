namespace Diarion.Services.Store;

/// <summary>
/// Wraps the platform notification service so that no daily, habit, workout or cycle reminder is scheduled
/// while the diary is read-only (spec 15, R1.6) — the settings toggle still saves, and
/// <see cref="ReminderAccessCoordinator"/> schedules it the moment access returns. Cancelling,
/// task reminders and permission requests pass straight through.
/// </summary>
public sealed class AccessAwareNotificationService : INotificationService
{
    private readonly INotificationService _inner;
    private readonly IAccessGuard _guard;

    public AccessAwareNotificationService(INotificationService inner, IAccessGuard guard)
    {
        _inner = inner;
        _guard = guard;
    }

    public void ScheduleDailyJournalReminder(TimeSpan timeOfDay)
    {
        if (_guard.CanWrite) _inner.ScheduleDailyJournalReminder(timeOfDay);
    }

    public void ScheduleHabitReminder(Guid habitId, string habitName, TimeSpan timeOfDay, IReadOnlyList<int>? weekdays)
    {
        if (_guard.CanWrite) _inner.ScheduleHabitReminder(habitId, habitName, timeOfDay, weekdays);
    }

    /// <summary>A read-only diary starts no workout (spec 22, AC7), so it is not reminded of one.</summary>
    public void ScheduleWorkoutReminders(string title, string text, IReadOnlyList<DateTime> moments)
    {
        if (_guard.CanWrite) _inner.ScheduleWorkoutReminders(title, text, moments);
        else _inner.CancelWorkoutReminders();
    }

    public void CancelWorkoutReminders() => _inner.CancelWorkoutReminders();

    /// <summary>
    /// A read-only diary records no period, so its forecast goes stale and is not reminded of
    /// (spec 24, A3); the one already placed is taken away.
    /// </summary>
    public void ScheduleCycleReminder(string title, string text, DateTime moment)
    {
        if (_guard.CanWrite) _inner.ScheduleCycleReminder(title, text, moment);
        else _inner.CancelCycleReminder();
    }

    public void CancelCycleReminder() => _inner.CancelCycleReminder();
    public void CancelDailyJournalReminder() => _inner.CancelDailyJournalReminder();
    public void CancelHabitReminder(Guid habitId) => _inner.CancelHabitReminder(habitId);

    public void ScheduleTodoReminder(Guid todoId, string title, string description, DateTime targetTime, bool spoken = false) =>
        _inner.ScheduleTodoReminder(todoId, title, description, targetTime, spoken);

    public void CancelTodoReminder(Guid todoId) => _inner.CancelTodoReminder(todoId);

    public void ScheduleRepeatingTaskReminder(Guid ruleId, string title, TimeSpan timeOfDay, IReadOnlyList<int>? weekdays, bool spoken = false) =>
        _inner.ScheduleRepeatingTaskReminder(ruleId, title, timeOfDay, weekdays, spoken);

    public void ScheduleTaskOccurrenceReminders(Guid ruleId, string title, IReadOnlyList<DateTime> moments, bool spoken = false) =>
        _inner.ScheduleTaskOccurrenceReminders(ruleId, title, moments, spoken);

    public void CancelRepeatingTaskReminder(Guid ruleId) => _inner.CancelRepeatingTaskReminder(ruleId);

    public Task<bool> RequestPermissionsAsync() => _inner.RequestPermissionsAsync();
}
