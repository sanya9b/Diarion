using System.Threading.Tasks;

namespace Diarion.Services.Workouts;

/// <summary>
/// The mouth of a session (spec 22, R6): says a phrase in the device's voice and plays a signal.
/// The app implements it per platform; the person's own music is never stopped, only lowered while
/// a phrase is said. What to say and when is decided by <see cref="WorkoutCueScript"/> and the
/// session, not here.
/// </summary>
public interface IWorkoutCuePlayer
{
    /// <summary>Gets the sound ready before the first cue, so that the first signal is not late.</summary>
    Task PrepareAsync();

    void Play(WorkoutSignal signal);

    void Say(string phrase);

    /// <summary>Cuts off what is being said: the session was paused, or the stretch it spoke of was skipped.</summary>
    void Interrupt();

    /// <summary>The session is over: lets the last phrase end, then gives the sound back to whoever had it.</summary>
    void Release();
}
