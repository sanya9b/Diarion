using System;
using System.Runtime.InteropServices;

namespace Diarion.Services.Workouts;

/// <inheritdoc />
/// <remarks>
/// ActivityKit is Swift-only, so the card goes through the facade in native/ios-storekit
/// (WorkoutActivityBridge.swift), the way the widgets' redraw does (spec 22, R14). The facade does
/// nothing before iOS 16.2, nothing when the person has switched Live Activities off for the app,
/// and the card itself is drawn by the widget extension: a build without the extension starts
/// an activity nobody shows. None of that is an error the session should hear about.
/// </remarks>
public sealed class IosWorkoutLiveActivity : IWorkoutLiveActivity
{
    public void Show(WorkoutLiveActivityCard card)
    {
        ArgumentNullException.ThrowIfNull(card);

        try
        {
            dsk_workout_activity_show(
                card.Workout, card.Finished, card.Exercise, card.Note, card.SecondsLeft, card.IsPaused ? (byte)1 : (byte)0);
        }
        catch (EntryPointNotFoundException)
        {
            // A build without the facade (the Windows type-check never links it): the session goes on without its card.
        }
    }

    public void End() => EndLeftOver();

    /// <summary>
    /// Takes down whatever card is up. At launch that is the card of a session the app did not
    /// live to end: the card is kept by the system and outlives the process that put it up.
    /// </summary>
    public static void EndLeftOver()
    {
        try
        {
            dsk_workout_activity_end();
        }
        catch (EntryPointNotFoundException)
        {
        }
    }

    /// <summary>The same, waiting up to a second for it to happen: the app is about to be gone.</summary>
    public static void EndNow()
    {
        try
        {
            dsk_workout_activity_end_now();
        }
        catch (EntryPointNotFoundException)
        {
        }
    }

    [DllImport("__Internal")]
    private static extern void dsk_workout_activity_show(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string workout,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string finished,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string exercise,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string note,
        double secondsLeft,
        byte paused);

    [DllImport("__Internal")]
    private static extern void dsk_workout_activity_end();

    [DllImport("__Internal")]
    private static extern void dsk_workout_activity_end_now();
}
