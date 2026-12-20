using System;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Diagnostics;
using Diarion.Messages;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Services.Store;

namespace Diarion.Services.Workouts;

/// <summary>
/// A workout that counts is physical activity, and the diary's built-in habit of that name is
/// ticked on the day of the workout by itself (the owner's word, 2026-12-12). When the person
/// counts that habit in minutes, the workout adds its own minutes instead, and the tick follows
/// the goal (the owner's word, 2026-12-20; <see cref="HabitMinutes"/>).
/// </summary>
public interface IWorkoutHabitMarker
{
    /// <summary>
    /// Ticks "Physical activity" on the day of a session that counts, or adds the session's
    /// minutes to it when it is counted in minutes. True when the day is known to carry the
    /// workout afterwards. Nothing is done for a session that does not count, on a day
    /// the habit is not kept (it was removed, or is not planned for that weekday), and while the
    /// diary is read-only. Never throws: the end of a workout is no place for an error.
    /// </summary>
    Task<bool> MarkAsync(WorkoutSessionRecord session);
}

/// <summary>
/// The tick is a part of the day's entry, and the home screen may hold that entry open, changed
/// and not yet saved. So the screen is asked first (<see cref="HabitTickRequestedMessage"/>): a
/// day it has open it ticks itself and saves the way it saves a tap. Only a day nobody holds is
/// written here, and that is said aloud (<see cref="DayEntryChangedElsewhereMessage"/>) for a
/// screen that was opening the day at that very moment. Two writers of one day would end as a
/// tick undone by the screen's next autosave, or as two entries for the day.
/// </summary>
public sealed class WorkoutHabitMarker : IWorkoutHabitMarker
{
    private readonly IHabitService _habits;
    private readonly IDiaryService _diary;
    private readonly IDiaryHabitSyncService _habitSync;
    private readonly ICrashReporter? _crashReporter;
    private readonly IMessenger _messenger;

    public WorkoutHabitMarker(
        IHabitService habits,
        IDiaryService diary,
        IDiaryHabitSyncService habitSync,
        ICrashReporter? crashReporter = null,
        IMessenger? messenger = null)
    {
        _habits = habits;
        _diary = diary;
        _habitSync = habitSync;
        _crashReporter = crashReporter;
        _messenger = messenger ?? WeakReferenceMessenger.Default;
    }

    /// <summary>
    /// How long the screen that holds the day is waited for. It answers at once unless it is
    /// opening a day at that very moment, and it ticks its entry when it has, waited for or not.
    /// </summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(5);

    public async Task<bool> MarkAsync(WorkoutSessionRecord session)
    {
        if (!session.Counts) return false;

        try
        {
            var day = session.Date.Date;
            var habit = (await _habits.GetActiveHabitsForDateAsync(day))
                .FirstOrDefault(kept => kept.ResourceKey == HabitLocalization.PhysicalActivityKey);
            if (habit is null) return false;

            var minutes = HabitMinutes.Of(session.ActiveSeconds);
            var request = new HabitTickRequestedMessage(day, habit.Id, minutes);
            _messenger.Send(request);
            if (request.Taken is { } taken)
            {
                try
                {
                    if (await taken.WaitAsync(Patience)) return true;
                }
                catch (TimeoutException)
                {
                    // The screen is still opening the day. It is the one that writes it, so
                    // nothing is written past it; the end of a workout does not stand and wait.
                    return false;
                }
            }

            var entry = await _diary.GetEntryForDateAsync(day);
            // The day gets the habits it is shown with, as when the home screen opens it.
            await _habitSync.SyncHabitsForEntryAsync(entry);
            if (entry.HabitsList.FirstOrDefault(item => item.HabitId == habit.Id) is not { } tick) return false;
            if (!HabitMinutes.Add(tick, minutes)) return true;

            await _diary.SaveEntryAsync(entry);
            _messenger.Send(new DayEntryChangedElsewhereMessage(day));
            return true;
        }
        catch (ReadOnlyAccessException)
        {
            // The subscription has lapsed: the diary takes no changes, this one included.
            return false;
        }
        catch (Exception ex)
        {
            _crashReporter?.Record("WorkoutHabitMarker.Mark (survived)", ex);
            return false;
        }
    }
}
