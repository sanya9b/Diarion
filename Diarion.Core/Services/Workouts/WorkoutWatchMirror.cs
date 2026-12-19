using System;
using System.Diagnostics;
using Diarion.Models.Workouts;

namespace Diarion.Services.Workouts;

/// <summary>
/// The line to the Apple Watch for a session in progress (spec 22, R17): the platform's end. On
/// iOS it is the same WatchConnectivity line that carries the state; elsewhere there is no watch.
/// </summary>
public interface IWatchLiveLink
{
    /// <summary>True when a watch with the app on it is paired.</summary>
    bool IsWatchThere { get; }

    /// <summary>
    /// Hands over the latest word about the session the phone leads: kept for the watch app's next
    /// look, and sent at once when the watch can hear. With <paramref name="wake"/> the watch app
    /// is started as well, as the system starts the app of a workout begun on the phone.
    /// </summary>
    void Show(string json, bool wake);

    /// <summary>True when the watch has said it measures this session and will write it to Health itself.</summary>
    bool IsFollowing(Guid sessionId);

    /// <summary>A tap on the wrist has come. Raised on the main thread.</summary>
    event Action<WatchLiveCommand>? Command;
}

/// <summary>The link of a platform without a watch.</summary>
public sealed class NullWatchLiveLink : IWatchLiveLink
{
    public bool IsWatchThere => false;

    public bool IsFollowing(Guid sessionId) => false;

    public event Action<WatchLiveCommand>? Command
    {
        add { }
        remove { }
    }

    public void Show(string json, bool wake)
    {
    }
}

/// <summary>
/// Shows the Apple Watch the session the phone leads (spec 22, R17; the owner's word, 2026-12-19:
/// a workout started on the phone is seen on the watch, and a watch that is there measures it).
/// The screen of the session tells it of the start, of every move by the person's hand and of the
/// end, and hears the taps on the wrist from it.
/// </summary>
public interface IWorkoutWatchMirror
{
    /// <summary>The session has begun on the phone: the watch app is woken and shown it.</summary>
    void Begin(Guid sessionId, string name, WorkoutTimeline timeline, WorkoutSessionState state);

    /// <summary>The session moved by a hand: a pause, a going on, a skipped stretch.</summary>
    void Move(WorkoutSessionState state);

    /// <summary>The session is over. <paramref name="keeps"/>: it is a workout worth keeping in Health.</summary>
    void End(WorkoutSessionResult result, bool keeps);

    /// <summary>True when the watch measures this session and writes it to Health itself: the phone then writes none.</summary>
    bool WatchMeasures(Guid sessionId);

    /// <summary>A tap on the wrist meant for the session being led now. Raised on the main thread.</summary>
    event Action<WatchLiveCommandKind>? Command;
}

/// <inheritdoc />
/// <remarks>Nothing here may throw into a session: a watch that shows nothing is a nuisance, a workout that stops is not.</remarks>
public sealed class WorkoutWatchMirror : IWorkoutWatchMirror
{
    private readonly IWatchLiveLink _link;
    private readonly TimeProvider _time;

    private Led? _led;

    public WorkoutWatchMirror(IWatchLiveLink link, TimeProvider? time = null)
    {
        _link = link;
        _time = time ?? TimeProvider.System;
        _link.Command += OnCommand;
    }

    public event Action<WatchLiveCommandKind>? Command;

    public void Begin(Guid sessionId, string name, WorkoutTimeline timeline, WorkoutSessionState state)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(state);

        // No watch, no work: nothing is built for a line nobody is on.
        if (!Safely(() => _link.IsWatchThere))
        {
            _led = null;
            return;
        }

        var now = _time.GetUtcNow();
        _led = new Led(sessionId, name, timeline, now - TimeSpan.FromSeconds(Math.Max(state.PositionSeconds, 0)));
        Say(state, ended: null, wake: true);
    }

    public void Move(WorkoutSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        Say(state, ended: null, wake: false);
    }

    public void End(WorkoutSessionResult result, bool keeps)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (_led is not { } led) return;

        var ended = new WatchLiveEnding
        {
            At = result.EndedAt,
            Completed = result.Completed,
            EndedEarly = result.EndedEarly,
            ActiveSeconds = result.ActiveSeconds,
            ExercisesDone = result.ExercisesDone,
            ExercisesPlanned = result.ExercisesPlanned,
            Keeps = keeps
        };

        Hand(led, position: led.LastPosition, paused: true, ended, wake: false);
        _led = null;
    }

    public bool WatchMeasures(Guid sessionId) => Safely(() => _link.IsFollowing(sessionId));

    private void Say(WorkoutSessionState state, WatchLiveEnding? ended, bool wake)
    {
        if (_led is not { } led) return;

        led.LastPosition = Math.Max(state.PositionSeconds, 0);
        Hand(led, led.LastPosition, state.Phase == WorkoutSessionPhase.Paused, ended, wake);
    }

    private void Hand(Led led, double position, bool paused, WatchLiveEnding? ended, bool wake)
    {
        try
        {
            led.Sequence++;
            _link.Show(
                WatchLiveMessage.Write(new WatchLiveSession
                {
                    Id = led.SessionId,
                    Sequence = led.Sequence,
                    Name = led.Name,
                    Timeline = led.Timeline,
                    StartedAt = led.StartedAt,
                    At = _time.GetUtcNow(),
                    PositionSeconds = position,
                    Paused = paused,
                    Ended = ended
                }),
                wake);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"The watch was not told of the session: {ex}");
        }
    }

    private void OnCommand(WatchLiveCommand command)
    {
        // A tap that was on its way while the session ended, or one meant for a session long gone.
        if (_led is not { } led || led.SessionId != command.SessionId) return;

        Command?.Invoke(command.Kind);
    }

    private static bool Safely(Func<bool> ask)
    {
        try
        {
            return ask();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"The line to the watch did not answer: {ex}");
            return false;
        }
    }

    /// <summary>The session being led.</summary>
    private sealed class Led(Guid sessionId, string name, WorkoutTimeline timeline, DateTimeOffset startedAt)
    {
        public Guid SessionId { get; } = sessionId;

        public string Name { get; } = name;

        public WorkoutTimeline Timeline { get; } = timeline;

        public DateTimeOffset StartedAt { get; } = startedAt;

        public int Sequence { get; set; }

        public double LastPosition { get; set; }
    }
}
