namespace Diarion.Services.Workouts;

/// <summary>
/// The card a running session keeps outside the app: on the lock screen and in the Dynamic Island
/// (spec 22, R14). The app writes it only while it is in front. Once the person leaves, the system
/// counts the time down by itself and the rest of the card stands as it was last written; the
/// session screen rewrites it when the person comes back.
/// </summary>
public interface IWorkoutLiveActivity
{
    /// <summary>Puts the card up, or rewrites the one that is up.</summary>
    void Show(WorkoutLiveActivityCard card);

    /// <summary>Takes the card down. Safe to call with no card up.</summary>
    void End();
}

/// <summary>What the card says.</summary>
/// <param name="Workout">The name of the workout.</param>
/// <param name="Exercise">The exercise on the session screen.</param>
/// <param name="Note">"3 of 12", or the word for a pause.</param>
/// <param name="Finished">What the card says once the time has run out and the app has not come back.</param>
/// <param name="SecondsLeft">The time left of the whole session, counted from now.</param>
/// <param name="IsPaused">The time stands still.</param>
public sealed record WorkoutLiveActivityCard(
    string Workout,
    string Exercise,
    string Note,
    string Finished,
    double SecondsLeft,
    bool IsPaused);

/// <summary>
/// Where there is no such card: Windows, and Android, where the owner turned down a notification
/// that stays up during a session.
/// </summary>
public sealed class NullWorkoutLiveActivity : IWorkoutLiveActivity
{
    public void Show(WorkoutLiveActivityCard card)
    {
    }

    public void End()
    {
    }
}
