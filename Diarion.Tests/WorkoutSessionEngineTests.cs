using System;
using System.Collections.Generic;
using System.Linq;
using Diarion.Models.Workouts;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// A session walked through with a clock the test moves by hand (spec 22, R3): pause, skip, the
/// jump of time a backgrounded app comes back to, and cues that are handed out once or not at all.
/// The session is the classic circuit at the intermediate level unless a test says otherwise:
/// prepare 0–10 s, jumping jacks 10–40, rest 40–50, glute bridge 50–80, and so on through its
/// twelve exercises to 480 s.
/// </summary>
public class WorkoutSessionEngineTests
{
    private static readonly WorkoutCatalog Catalog = WorkoutCatalog.LoadEmbedded();
    private static readonly WorkoutTimelineBuilder Builder = new(Catalog);

    private readonly FakeTimeProvider _clock = new(new DateTime(2026, 12, 7, 8, 0, 0));

    // ---- Start and the plain walk --------------------------------------------

    [Fact]
    public void BeforeTheStart_NothingRuns_AndNothingIsCued()
    {
        var engine = Classic();

        var state = engine.GetState();

        state.Phase.Should().Be(WorkoutSessionPhase.NotStarted);
        state.SegmentIndex.Should().Be(-1);
        state.RemainingSeconds.Should().Be(480);
        state.NextExerciseId.Should().Be("jumping-jacks");
        engine.Advance().Should().BeEmpty();
        engine.Result.Should().BeNull();
    }

    [Fact]
    public void Start_CuesThePrepare_AndNamesTheFirstExercise()
    {
        var engine = Classic();
        engine.Start();

        var cues = engine.Advance();

        cues.Select(c => c.Kind).Should().Equal(WorkoutCueKind.SegmentStarted, WorkoutCueKind.NextExercise);
        cues.Should().OnlyContain(c => c.SegmentIndex == 0 && c.ExerciseId == "jumping-jacks");
        engine.GetState().Segment!.Kind.Should().Be(WorkoutSegmentKind.Prepare);
    }

    [Fact]
    public void AWholeSession_HandsOutEveryCueExactlyOnce_AndEndsCompleted()
    {
        var engine = Classic();
        engine.Start();
        var heard = new List<WorkoutCue>();

        // A screen timer: four ticks a second, for a little longer than the session.
        for (var tick = 0; tick <= 481 * 4; tick++)
        {
            heard.AddRange(engine.Advance());
            _clock.Advance(TimeSpan.FromMilliseconds(250));
        }

        heard.Should().Equal(engine.Cues);
        heard[^1].Kind.Should().Be(WorkoutCueKind.Finished);
        engine.Phase.Should().Be(WorkoutSessionPhase.Finished);
        engine.Result.Should().BeEquivalentTo(new
        {
            WorkoutId = "classic-circuit",
            Level = WorkoutLevel.Intermediate,
            Completed = true,
            EndedEarly = false,
            PlannedSeconds = 480,
            ActiveSeconds = 480,
            ExercisesDone = 12,
            ExercisesPlanned = 12
        });
        engine.Result!.EndedAt.Should().Be(engine.Result.StartedAt + TimeSpan.FromSeconds(480));
        engine.Advance().Should().BeEmpty("a cue is never handed out twice");
    }

    [Fact]
    public void State_InTheMiddleOfAnExercise_CountsFromItsStart()
    {
        var engine = Classic();
        engine.Start();
        _clock.Advance(TimeSpan.FromSeconds(25));

        var state = engine.GetState();

        state.Phase.Should().Be(WorkoutSessionPhase.Running);
        state.SegmentIndex.Should().Be(1);
        state.Segment!.ExerciseId.Should().Be("jumping-jacks");
        state.SegmentElapsedSeconds.Should().Be(15);
        state.SegmentRemainingSeconds.Should().Be(15);
        state.PositionSeconds.Should().Be(25);
        state.RemainingSeconds.Should().Be(455);
        state.NextExerciseId.Should().Be("glute-bridge");
        state.ProjectedEnd.Should().Be(_clock.GetUtcNow() + TimeSpan.FromSeconds(455));
    }

    // ---- Cues ----------------------------------------------------------------

    [Fact]
    public void AnExercise_IsCuedAtItsStart_Halfway_ThreeTwoOne_AndAtItsEnd()
    {
        var engine = Classic();

        var jumpingJacks = engine.Cues.Where(c => c.SegmentIndex == 1).Select(c => (c.Kind, c.AtSeconds, c.Count));

        jumpingJacks.Should().Equal(
            (WorkoutCueKind.SegmentStarted, 10, null),
            (WorkoutCueKind.Halfway, 25, null),
            (WorkoutCueKind.Countdown, 37, 3),
            (WorkoutCueKind.Countdown, 38, 2),
            (WorkoutCueKind.Countdown, 39, 1),
            (WorkoutCueKind.SegmentEnded, 40, null));
    }

    [Fact]
    public void ARest_NamesTheExerciseThatFollows_AndCountsDown()
    {
        var engine = Classic();

        var rest = engine.Cues.Where(c => c.SegmentIndex == 2).ToList();

        rest.Select(c => c.Kind).Should().Equal(
            WorkoutCueKind.SegmentStarted, WorkoutCueKind.NextExercise,
            WorkoutCueKind.Countdown, WorkoutCueKind.Countdown, WorkoutCueKind.Countdown,
            WorkoutCueKind.SegmentEnded);
        rest.Should().OnlyContain(c => c.ExerciseId == "glute-bridge");
    }

    [Fact]
    public void AnExerciseHeldOnEachSide_SaysSwitchSidesInsteadOfHalfway()
    {
        var engine = Engine("core", WorkoutLevel.Intermediate);
        var sidePlank = engine.Timeline.Segments.First(s => s.Kind == WorkoutSegmentKind.Work && s.ExerciseId == "side-plank");

        var cues = engine.Cues.Where(c => c.SegmentIndex == sidePlank.Index).Select(c => c.Kind).ToList();

        cues.Should().Contain(WorkoutCueKind.SwitchSide).And.NotContain(WorkoutCueKind.Halfway);

        engine.Start();
        _clock.Advance(TimeSpan.FromSeconds(sidePlank.StartSeconds + 14));
        engine.GetState().IsSecondSide.Should().BeFalse();
        _clock.Advance(TimeSpan.FromSeconds(2));
        engine.GetState().IsSecondSide.Should().BeTrue();
    }

    [Fact]
    public void WarmupAndStretch_AreNotCountedOutLoud()
    {
        var timeline = Builder.Build(Catalog.FindWorkout("classic-circuit")!, WorkoutLevel.Intermediate,
            new WorkoutOptions { Warmup = true, Stretch = true });
        var engine = new WorkoutSessionEngine(timeline, _clock);
        var blocks = timeline.Segments.Where(s => s.Part != WorkoutSessionPart.Circuit).Select(s => s.Index).ToHashSet();

        engine.Cues.Where(c => blocks.Contains(c.SegmentIndex)).Should().NotContain(c => c.Kind == WorkoutCueKind.Halfway);
    }

    // ---- Pause ---------------------------------------------------------------

    [Fact]
    public void Pause_StopsTheSessionClock_AndResumeGoesOnFromThere()
    {
        var engine = Classic();
        engine.Start();
        _clock.Advance(TimeSpan.FromSeconds(25));
        engine.Advance();

        engine.Pause();
        _clock.Advance(TimeSpan.FromMinutes(3));

        var paused = engine.GetState();
        paused.Phase.Should().Be(WorkoutSessionPhase.Paused);
        paused.PositionSeconds.Should().Be(25);
        paused.ProjectedEnd.Should().BeNull();
        engine.Advance().Should().BeEmpty();

        engine.Resume();
        _clock.Advance(TimeSpan.FromSeconds(5));

        var resumed = engine.GetState();
        resumed.Phase.Should().Be(WorkoutSessionPhase.Running);
        resumed.PositionSeconds.Should().Be(30);
        resumed.ProjectedEnd.Should().Be(_clock.GetUtcNow() + TimeSpan.FromSeconds(450));
    }

    [Fact]
    public void ACueDueJustBeforeThePause_IsStillPlayedAfterIt()
    {
        // Halfway falls at 25 s. The pause comes at 25.2 s, before the screen asked for cues.
        var engine = Classic();
        engine.Start();
        _clock.Advance(TimeSpan.FromSeconds(24));
        engine.Advance();
        _clock.Advance(TimeSpan.FromSeconds(1.2));
        engine.Pause();
        _clock.Advance(TimeSpan.FromMinutes(1));

        engine.Resume();

        engine.Advance().Select(c => c.Kind).Should().Equal(WorkoutCueKind.Halfway);
    }

    // ---- Skip ----------------------------------------------------------------

    [Fact]
    public void Skip_JumpsToTheNextSegment_AndDropsWhatWasLeftOfThisOne()
    {
        var engine = Classic();
        engine.Start();
        _clock.Advance(TimeSpan.FromSeconds(20));
        engine.Advance();

        engine.SkipSegment();

        var state = engine.GetState();
        state.SegmentIndex.Should().Be(2);
        state.Segment!.Kind.Should().Be(WorkoutSegmentKind.Rest);
        state.SegmentElapsedSeconds.Should().Be(0);
        state.PositionSeconds.Should().Be(40);

        var cues = engine.Advance();
        cues.Select(c => c.Kind).Should().Equal(WorkoutCueKind.SegmentStarted, WorkoutCueKind.NextExercise);
        cues.Should().OnlyContain(c => c.SegmentIndex == 2);
    }

    [Fact]
    public void ASkippedExercise_IsNeitherDoneNorCountedAsTimeSpent()
    {
        var engine = Classic();
        engine.Start();
        _clock.Advance(TimeSpan.FromSeconds(20));
        engine.SkipSegment(); // 20 s of jumping jacks left out
        _clock.Advance(TimeSpan.FromSeconds(440));

        engine.GetState().Phase.Should().Be(WorkoutSessionPhase.Finished);
        engine.Result.Should().BeEquivalentTo(new
        {
            Completed = true,
            EndedEarly = false,
            ActiveSeconds = 460,
            ExercisesDone = 11,
            ExercisesPlanned = 12
        });
    }

    [Fact]
    public void Skip_WhilePaused_MovesOnAndStaysPaused()
    {
        var engine = Classic();
        engine.Start();
        _clock.Advance(TimeSpan.FromSeconds(42));
        engine.Pause();

        engine.SkipSegment(); // the rest before the glute bridge
        _clock.Advance(TimeSpan.FromSeconds(30));

        engine.GetState().Should().BeEquivalentTo(new
        {
            Phase = WorkoutSessionPhase.Paused,
            SegmentIndex = 3,
            PositionSeconds = 50.0
        });

        engine.Resume();
        _clock.Advance(TimeSpan.FromSeconds(4));
        engine.GetState().PositionSeconds.Should().Be(54);
    }

    [Fact]
    public void SkippingTheLastSegment_EndsTheSession_AndTheEndIsStillCued()
    {
        var engine = Classic();
        engine.Start();
        _clock.Advance(TimeSpan.FromSeconds(455));
        engine.Advance();

        engine.SkipSegment();

        engine.Phase.Should().Be(WorkoutSessionPhase.Finished);
        engine.Advance().Select(c => c.Kind).Should().Equal(WorkoutCueKind.Finished);
        engine.Result!.ExercisesDone.Should().Be(11);
        engine.Result.ActiveSeconds.Should().Be(455);
    }

    // ---- Time that jumps (AC2) -----------------------------------------------

    [Fact]
    public void BackFromTheBackground_TheStateFollowsTheClock_AndStaleCuesAreDropped()
    {
        var engine = Classic();
        engine.Start();
        _clock.Advance(TimeSpan.FromSeconds(12));
        engine.Advance();

        // Forty seconds in the background: the rest of the jumping jacks and the whole rest passed.
        _clock.Advance(TimeSpan.FromSeconds(40.5));

        var state = engine.GetState();
        state.SegmentIndex.Should().Be(3);
        state.Segment!.ExerciseId.Should().Be("glute-bridge");
        state.SegmentElapsedSeconds.Should().Be(2.5);

        engine.Advance().Should().BeEmpty("everything due in the meantime is more than a second old");

        // From here on the session is cued as usual.
        _clock.Advance(TimeSpan.FromSeconds(12.5));
        engine.Advance().Select(c => (c.Kind, c.SegmentIndex)).Should().Equal((WorkoutCueKind.Halfway, 3));
    }

    [Fact]
    public void ACueWithinASecond_IsStillPlayed_AnOlderOneIsNot()
    {
        var engine = Classic();
        engine.Start();
        engine.Advance();

        // Countdown cues fall at 7, 8 and 9 s. A screen that stalled until 9.5 s plays only "one".
        _clock.Advance(TimeSpan.FromSeconds(9.5));

        engine.Advance().Select(c => c.Count).Should().Equal(1);
    }

    [Fact]
    public void ASessionThatRanOutInTheBackground_EndedWhenItRanOut_NotWhenThePersonCameBack()
    {
        var engine = Classic();
        engine.Start();
        var startedAt = _clock.GetUtcNow();
        _clock.Advance(TimeSpan.FromMinutes(30));

        var state = engine.GetState();

        state.Phase.Should().Be(WorkoutSessionPhase.Finished);
        state.PositionSeconds.Should().Be(480);
        state.RemainingSeconds.Should().Be(0);
        state.SegmentRemainingSeconds.Should().Be(0);
        engine.Result!.EndedAt.Should().Be(startedAt + TimeSpan.FromSeconds(480));
        engine.Result.ActiveSeconds.Should().Be(480);
        engine.Result.Completed.Should().BeTrue();
        engine.Advance().Should().BeEmpty("the sound of the finish half an hour late is noise");
    }

    [Fact]
    public void AClockSetBack_DoesNotTakeTheSessionBack()
    {
        var engine = Classic();
        engine.Start();
        _clock.Advance(TimeSpan.FromSeconds(60));
        engine.GetState().PositionSeconds.Should().Be(60);

        _clock.Advance(TimeSpan.FromSeconds(-30));

        engine.GetState().PositionSeconds.Should().Be(60);
        _clock.Advance(TimeSpan.FromSeconds(35));
        engine.GetState().PositionSeconds.Should().Be(65);
    }

    // ---- Ending by hand ------------------------------------------------------

    [Fact]
    public void Finish_EndsNowAsDone_Early()
    {
        var engine = Classic();
        engine.Start();
        _clock.Advance(TimeSpan.FromSeconds(95)); // two exercises done, five seconds into the third

        engine.Finish();

        engine.Phase.Should().Be(WorkoutSessionPhase.Finished);
        engine.Result.Should().BeEquivalentTo(new
        {
            Completed = true,
            EndedEarly = true,
            ActiveSeconds = 95,
            ExercisesDone = 2,
            EndedAt = _clock.GetUtcNow()
        });
        engine.Advance().Should().BeEmpty();
    }

    [Fact]
    public void Abort_EndsNowAsBrokenOff()
    {
        var engine = Classic();
        engine.Start();
        _clock.Advance(TimeSpan.FromSeconds(95));

        engine.Abort();

        engine.Phase.Should().Be(WorkoutSessionPhase.Aborted);
        engine.Result!.Completed.Should().BeFalse();
        engine.Result.EndedEarly.Should().BeTrue();
        engine.GetState().PositionSeconds.Should().Be(95);
        engine.Advance().Should().BeEmpty();
    }

    [Fact]
    public void AbortWhilePaused_EndsAtTheMomentOfThePause()
    {
        var engine = Classic();
        engine.Start();
        _clock.Advance(TimeSpan.FromSeconds(95));
        engine.Pause();
        var pausedAt = _clock.GetUtcNow();
        _clock.Advance(TimeSpan.FromMinutes(10));

        engine.Abort();

        engine.Result!.EndedAt.Should().Be(pausedAt);
        engine.Result.ActiveSeconds.Should().Be(95);
    }

    [Fact]
    public void TheResult_NamesEveryPauseThatWasOver_FromThePauseToTheGoingOn()
    {
        var engine = Classic();
        engine.Start();
        var began = _clock.GetUtcNow();
        _clock.Advance(TimeSpan.FromSeconds(30));
        engine.Pause();
        _clock.Advance(TimeSpan.FromSeconds(45));
        engine.Resume();
        _clock.Advance(TimeSpan.FromSeconds(60));
        engine.Pause();
        _clock.Advance(TimeSpan.FromSeconds(5));
        engine.Resume();
        _clock.Advance(TimeSpan.FromSeconds(10));

        engine.Finish();

        // Health is told of them, so that the workout there is as long as the time spent (R16).
        engine.Result!.Pauses.Should().Equal(
            new WorkoutPause(began.AddSeconds(30), began.AddSeconds(75)),
            new WorkoutPause(began.AddSeconds(135), began.AddSeconds(140)));
        engine.Result.ActiveSeconds.Should().Be(100);
    }

    [Fact]
    public void ASessionEndedWhilePaused_EndedBeforeThatPause_SoItIsNotAmongThePauses()
    {
        var engine = Classic();
        engine.Start();
        _clock.Advance(TimeSpan.FromSeconds(95));
        engine.Pause();
        _clock.Advance(TimeSpan.FromMinutes(10));

        engine.Finish();

        engine.Result!.Pauses.Should().BeEmpty();
    }

    [Fact]
    public void ASessionNeverPaused_HasNoPauses()
    {
        var engine = Classic();
        engine.Start();
        _clock.Advance(TimeSpan.FromSeconds(480));
        engine.Advance();

        engine.Result!.Pauses.Should().BeEmpty();
    }

    [Fact]
    public void CommandsThatMeanNothingInAPhase_AreIgnored()
    {
        var engine = Classic();

        engine.Pause();
        engine.Resume();
        engine.SkipSegment();
        engine.Finish();
        engine.Phase.Should().Be(WorkoutSessionPhase.NotStarted);

        engine.Start();
        _clock.Advance(TimeSpan.FromSeconds(20));
        engine.Start();
        engine.GetState().PositionSeconds.Should().Be(20, "a second Start does not restart the session");

        engine.Abort();
        var result = engine.Result;
        engine.Finish();
        engine.SkipSegment();
        engine.Resume();
        engine.Phase.Should().Be(WorkoutSessionPhase.Aborted);
        engine.Result.Should().BeSameAs(result);
    }

    [Fact]
    public void TheResult_CarriesTheSessionsOwnId_AndSoDoesItsRecord()
    {
        var engine = Classic();
        engine.Start();
        _clock.Advance(TimeSpan.FromSeconds(60));
        engine.Finish();

        engine.SessionId.Should().NotBe(Guid.Empty);
        engine.Result!.Id.Should().Be(engine.SessionId);
        WorkoutSessionRecord.From(engine.Result).Id.Should().Be(engine.SessionId);
        Classic().SessionId.Should().NotBe(engine.SessionId, "every session has an id of its own");
    }

    // ---- For the Live Activity -----------------------------------------------

    [Fact]
    public void State_WritesAsJson_WithPlainNamesAndNumbers()
    {
        var engine = Classic();
        engine.Start();
        _clock.Advance(TimeSpan.FromSeconds(25));

        var json = WorkoutSessionEngine.ToJson(engine.GetState());

        json.Should().Contain("\"phase\":\"Running\"")
            .And.Contain("\"segmentIndex\":1")
            .And.Contain("\"exerciseId\":\"jumping-jacks\"")
            .And.Contain("\"kind\":\"Work\"")
            .And.Contain("\"nextExerciseId\":\"glute-bridge\"")
            .And.Contain("\"projectedEnd\":\"2026-12-07T08:08:00")
            .And.NotContain("endSeconds", "a computed value is not part of the contract");
    }

    private WorkoutSessionEngine Classic() => Engine("classic-circuit", WorkoutLevel.Intermediate);

    private WorkoutSessionEngine Engine(string workoutId, WorkoutLevel level) =>
        new(Builder.Build(Catalog.FindWorkout(workoutId)!, level, new WorkoutOptions()), _clock);
}
