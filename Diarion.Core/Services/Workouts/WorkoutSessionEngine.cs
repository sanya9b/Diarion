using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Diarion.Models.Workouts;

namespace Diarion.Services.Workouts;

/// <summary>
/// One session being done (spec 22, R3). The engine keeps no timer: where the session stands is
/// worked out from the timeline, the moment it started, the pauses and the clock, each time somebody
/// asks. A screen that was in the background for forty seconds asks again and gets the truth.
/// <para>
/// The session has a clock of its own, in seconds from its start: a pause stops it, a skipped
/// stretch jumps it forward. Cues are placed on that clock and handed out by <see cref="Advance"/>
/// exactly once; a cue found more than <see cref="CueTolerance"/> late is dropped, not played in
/// a queue, because "three, two, one" said after the exercise began is worse than silence.
/// </para>
/// <para>Not thread-safe: one screen drives it from one thread.</para>
/// </summary>
public sealed class WorkoutSessionEngine
{
    /// <summary>How late a cue may be and still be played.</summary>
    public static readonly TimeSpan CueTolerance = TimeSpan.FromSeconds(1);

    /// <summary>"Halfway" in a shorter exercise would collide with its start or its countdown.</summary>
    private const int HalfwayMinimumSeconds = 20;

    /// <summary>A segment shorter than this has no room for "three, two, one".</summary>
    private const int CountdownMinimumSeconds = 5;

    private readonly TimeProvider _time;
    private readonly List<WorkoutCue> _cues;
    private readonly HashSet<int> _skippedSegments = [];
    private readonly TimeSpan _total;

    private int _cursor;
    private DateTimeOffset _startedAt;
    private DateTimeOffset _pausedAt;
    private TimeSpan _pausedFor = TimeSpan.Zero;
    private TimeSpan _skippedFor = TimeSpan.Zero;

    /// <summary>The pauses that are over, in the order they were made.</summary>
    private readonly List<WorkoutPause> _pauses = [];

    /// <summary>The session clock as last read. It never goes back, and after a natural end it
    /// keeps running past the total, which is how a cue knows how late it is.</summary>
    private TimeSpan _clock = TimeSpan.Zero;

    public WorkoutSessionEngine(WorkoutTimeline timeline, TimeProvider? time = null)
    {
        Timeline = timeline ?? throw new ArgumentNullException(nameof(timeline));
        if (timeline.Segments.Count == 0)
        {
            throw new ArgumentException("A session needs at least one segment.", nameof(timeline));
        }

        _time = time ?? TimeProvider.System;
        _total = TimeSpan.FromSeconds(timeline.TotalSeconds);
        _cues = BuildCues(timeline);
    }

    public WorkoutTimeline Timeline { get; }

    /// <summary>The session's own id: its result carries it, and so does its record in the diary.</summary>
    public Guid SessionId { get; } = Guid.NewGuid();

    public WorkoutSessionPhase Phase { get; private set; } = WorkoutSessionPhase.NotStarted;

    /// <summary>Set once the session has ended, however it ended.</summary>
    public WorkoutSessionResult? Result { get; private set; }

    /// <summary>Every cue of the session in the order it falls due, for whoever prepares the phrases ahead.</summary>
    public IReadOnlyList<WorkoutCue> Cues => _cues;

    // ---- Commands. Each is ignored in a phase where it means nothing: a double tap is not an error.

    public void Start()
    {
        if (Phase != WorkoutSessionPhase.NotStarted) return;

        _startedAt = _time.GetUtcNow();
        Phase = WorkoutSessionPhase.Running;
    }

    public void Pause()
    {
        Settle();
        if (Phase != WorkoutSessionPhase.Running) return;

        _pausedAt = _time.GetUtcNow();
        Phase = WorkoutSessionPhase.Paused;
    }

    public void Resume()
    {
        if (Phase != WorkoutSessionPhase.Paused) return;

        var now = _time.GetUtcNow();
        var pause = now - _pausedAt;
        if (pause > TimeSpan.Zero)
        {
            _pausedFor += pause;
            _pauses.Add(new WorkoutPause(_pausedAt, now));
        }

        Phase = WorkoutSessionPhase.Running;
    }

    /// <summary>Jumps to the end of the current segment. What was left of it is neither played nor counted as done.</summary>
    public void SkipSegment()
    {
        Settle();
        if (Phase is not (WorkoutSessionPhase.Running or WorkoutSessionPhase.Paused)) return;

        var segment = Timeline.Segments[SegmentIndexAt(Position)];
        var end = TimeSpan.FromSeconds(segment.EndSeconds);
        _skippedSegments.Add(segment.Index);
        _skippedFor += end - _clock;
        _clock = end;

        while (_cursor < _cues.Count && _cues[_cursor].SegmentIndex <= segment.Index)
        {
            _cursor++;
        }

        if (_clock >= _total)
        {
            End(WorkoutSessionPhase.Finished, endedEarly: false, _time.GetUtcNow());
        }
    }

    /// <summary>Ends the session now and keeps it as done: the person had enough of the stretch, say.</summary>
    public void Finish() => EndByHand(WorkoutSessionPhase.Finished);

    /// <summary>Ends the session now as broken off.</summary>
    public void Abort() => EndByHand(WorkoutSessionPhase.Aborted);

    // ---- Reading

    /// <summary>
    /// The cues that fell due since the last call, each handed out once. Nothing while the session
    /// is paused, and nothing that is already more than <see cref="CueTolerance"/> late.
    /// </summary>
    public IReadOnlyList<WorkoutCue> Advance()
    {
        Settle();
        if (Phase is not (WorkoutSessionPhase.Running or WorkoutSessionPhase.Finished)) return [];

        List<WorkoutCue>? due = null;
        while (_cursor < _cues.Count && TimeSpan.FromSeconds(_cues[_cursor].AtSeconds) <= _clock)
        {
            var cue = _cues[_cursor++];
            if (_clock - TimeSpan.FromSeconds(cue.AtSeconds) <= CueTolerance)
            {
                (due ??= []).Add(cue);
            }
        }

        return due ?? (IReadOnlyList<WorkoutCue>)[];
    }

    public WorkoutSessionState GetState()
    {
        Settle();
        if (Phase == WorkoutSessionPhase.NotStarted)
        {
            return new WorkoutSessionState
            {
                Phase = Phase,
                SegmentIndex = -1,
                RemainingSeconds = _total.TotalSeconds,
                NextExerciseId = NextWorkAfter(-1)
            };
        }

        var position = Position;
        var segment = Timeline.Segments[SegmentIndexAt(position)];
        var elapsed = Math.Min(position.TotalSeconds - segment.StartSeconds, segment.DurationSeconds);

        return new WorkoutSessionState
        {
            Phase = Phase,
            SegmentIndex = segment.Index,
            Segment = segment,
            SegmentElapsedSeconds = elapsed,
            SegmentRemainingSeconds = segment.DurationSeconds - elapsed,
            PositionSeconds = position.TotalSeconds,
            RemainingSeconds = (_total - position).TotalSeconds,
            IsSecondSide = segment.SwitchSideAtSeconds is { } switchAt && elapsed >= switchAt,
            NextExerciseId = NextWorkAfter(segment.Index),
            ProjectedEnd = Phase == WorkoutSessionPhase.Running ? _time.GetUtcNow() + (_total - position) : null
        };
    }

    /// <summary>The state as JSON, for the Live Activity and the watch: camelCase names, enums by name.</summary>
    public static string ToJson(WorkoutSessionState state) =>
        JsonSerializer.Serialize(state, WorkoutJsonContext.Default.WorkoutSessionState);

    // ---- Inside

    /// <summary>The session clock, never past the end of the timeline.</summary>
    private TimeSpan Position => _clock < _total ? _clock : _total;

    /// <summary>Reads the clock and, if the timeline has run out meanwhile, ends the session at the moment it ran out.</summary>
    private void Settle()
    {
        if (Phase != WorkoutSessionPhase.Running) return;

        var now = _time.GetUtcNow();
        var clock = now - _startedAt - _pausedFor + _skippedFor;
        if (clock > _clock)
        {
            // A wall clock set back leaves the session where it was until the clock catches up.
            _clock = clock;
        }

        if (_clock >= _total)
        {
            End(WorkoutSessionPhase.Finished, endedEarly: false, now - (_clock - _total));
        }
    }

    private void EndByHand(WorkoutSessionPhase phase)
    {
        Settle();
        if (Phase is not (WorkoutSessionPhase.Running or WorkoutSessionPhase.Paused)) return;

        // Ended while paused: the pause is not session time, so the session ended when it was paused.
        var endedAt = Phase == WorkoutSessionPhase.Paused ? _pausedAt : _time.GetUtcNow();
        _cursor = _cues.Count;
        End(phase, endedEarly: true, endedAt);
    }

    private void End(WorkoutSessionPhase phase, bool endedEarly, DateTimeOffset endedAt)
    {
        var position = Position;
        var work = Timeline.Segments.Where(s => s.Kind == WorkoutSegmentKind.Work).ToList();

        Phase = phase;
        Result = new WorkoutSessionResult
        {
            Id = SessionId,
            WorkoutId = Timeline.WorkoutId,
            Level = Timeline.Level,
            StartedAt = _startedAt,
            EndedAt = endedAt,
            Completed = phase == WorkoutSessionPhase.Finished,
            EndedEarly = endedEarly,
            PlannedSeconds = Timeline.TotalSeconds,
            ActiveSeconds = (int)Math.Round(Math.Max(0, (position - _skippedFor).TotalSeconds)),
            ExercisesDone = work.Count(s => s.EndSeconds <= position.TotalSeconds && !_skippedSegments.Contains(s.Index)),
            ExercisesPlanned = work.Count,
            // A session ended while paused ended when it was paused: that pause is not inside it.
            Pauses = _pauses.Count == 0 ? [] : _pauses.ToArray()
        };
    }

    private int SegmentIndexAt(TimeSpan position)
    {
        var seconds = position.TotalSeconds;
        var segments = Timeline.Segments;
        for (var i = 0; i < segments.Count; i++)
        {
            if (seconds < segments[i].EndSeconds) return i;
        }

        return segments.Count - 1;
    }

    private string? NextWorkAfter(int index)
    {
        for (var i = index + 1; i < Timeline.Segments.Count; i++)
        {
            if (Timeline.Segments[i].Kind == WorkoutSegmentKind.Work) return Timeline.Segments[i].ExerciseId;
        }

        return null;
    }

    private static List<WorkoutCue> BuildCues(WorkoutTimeline timeline)
    {
        var cues = new List<WorkoutCue>();
        foreach (var segment in timeline.Segments)
        {
            Add(WorkoutCueKind.SegmentStarted, segment, segment.StartSeconds);

            if (segment.Kind != WorkoutSegmentKind.Work)
            {
                Add(WorkoutCueKind.NextExercise, segment, segment.StartSeconds);
            }
            else if (segment.SwitchSideAtSeconds is { } switchAt)
            {
                Add(WorkoutCueKind.SwitchSide, segment, segment.StartSeconds + switchAt);
            }
            else if (segment.Part == WorkoutSessionPart.Circuit && segment.DurationSeconds >= HalfwayMinimumSeconds)
            {
                // The warm-up and the stretch are not counted out loud: "halfway" belongs to effort.
                Add(WorkoutCueKind.Halfway, segment, segment.StartSeconds + segment.DurationSeconds / 2);
            }

            if (segment.DurationSeconds >= CountdownMinimumSeconds)
            {
                for (var count = 3; count >= 1; count--)
                {
                    Add(WorkoutCueKind.Countdown, segment, segment.EndSeconds - count, count);
                }
            }

            Add(WorkoutCueKind.SegmentEnded, segment, segment.EndSeconds);
        }

        cues.Add(new WorkoutCue
        {
            Kind = WorkoutCueKind.Finished,
            SegmentIndex = timeline.Segments.Count,
            AtSeconds = timeline.TotalSeconds
        });

        // Segments are generated in order, so only cues inside one short segment can be out of
        // order; a stable sort keeps "ended" before the next "started" at the same second.
        return cues.Select((cue, i) => (cue, i)).OrderBy(x => x.cue.AtSeconds).ThenBy(x => x.i).Select(x => x.cue).ToList();

        void Add(WorkoutCueKind kind, WorkoutSegment segment, int at, int? count = null) =>
            cues.Add(new WorkoutCue
            {
                Kind = kind,
                SegmentIndex = segment.Index,
                ExerciseId = segment.ExerciseId,
                Count = count,
                AtSeconds = at
            });
    }
}
