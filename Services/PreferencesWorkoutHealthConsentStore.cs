using System;
using Diarion.Services.Workouts;
using Microsoft.Maui.Storage;

namespace Diarion.Services;

/// <summary>
/// What the person said about writing the phone's workouts to Health, in device preferences
/// (spec 22, R16), beside the switches of sleep and steps (<see cref="PreferencesHealthConsentStore"/>)
/// and for the same reason: the device remembers, not the database.
/// </summary>
public sealed class PreferencesWorkoutHealthConsentStore : IWorkoutHealthConsentStore
{
    private const string Key = "health_workouts";

    public WorkoutHealthConsent Consent
    {
        // A word this build does not know is no answer: the person is asked again.
        get => Enum.TryParse<WorkoutHealthConsent>(Preferences.Default.Get(Key, string.Empty), out var said)
            ? said
            : WorkoutHealthConsent.NotAsked;
        set => Preferences.Default.Set(Key, value.ToString());
    }
}
