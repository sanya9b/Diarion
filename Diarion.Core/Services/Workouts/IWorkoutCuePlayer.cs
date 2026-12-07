using System.Collections.Generic;
using System.Threading.Tasks;

namespace Diarion.Services.Workouts;

/// <summary>
/// The mouth of a session (spec 22, R6): says recorded lines and plays a signal. The app
/// implements it per platform; the person's own music is never stopped, only lowered while a line
/// is said. What to say and when is decided by <see cref="WorkoutCueScript"/> and the session,
/// not here.
/// </summary>
public interface IWorkoutCuePlayer
{
    /// <summary>
    /// Gets the sound ready before the first cue, so that the first signal and the first words are
    /// not late: the signals, and every line of <see cref="WorkoutVoiceLine"/> the session can call for.
    /// </summary>
    Task PrepareAsync(IReadOnlyCollection<string> lines);

    void Play(WorkoutSignal signal);

    /// <summary>
    /// Says the lines one after another, in place of whatever is still being said: the session
    /// keeps time, and a line that is late is worse than one cut short.
    /// </summary>
    void Say(IReadOnlyList<string> lines);

    /// <summary>Cuts off what is being said: the session was paused, or the stretch it spoke of was skipped.</summary>
    void Interrupt();

    /// <summary>The session is over: lets the last line end, then gives the sound back to whoever had it.</summary>
    void Release();
}
