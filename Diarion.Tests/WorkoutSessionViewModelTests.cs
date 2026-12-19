using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Diagnostics;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Store;
using Diarion.Services.Workouts;
using Diarion.ViewModels.Workouts;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The session screen without a screen (spec 22, R11): a clock the test moves by hand, a timer the
/// test ticks, a voice that writes down what it was told to say, and a real diary in memory for
/// the record. The session is the classic circuit as a full circle at the intermediate level:
/// get ready 0–10 s, jumping jacks 10–40, rest 40–50, glute bridge 50–80 … side plank 450–480.
/// </summary>
public class WorkoutSessionViewModelTests : IDisposable
{
    private static readonly WorkoutCatalog Catalog = WorkoutCatalog.LoadEmbedded();

    private readonly CultureInfo? _previousCulture = AppResources.Culture;
    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly ProfileService _profiles;
    private readonly WorkoutService _workouts;
    private readonly FakeTimeProvider _clock = new(new DateTime(2026, 12, 7, 8, 0, 0));
    private readonly HandTimer _timer = new();
    private readonly WrittenDownCues _cues = new();
    private readonly WrittenDownCards _cards = new();
    private readonly Mock<IScreenAwakeService> _screen = new();
    private readonly Mock<INavigationService> _navigation = new();
    private readonly Mock<IDialogService> _dialogs = new();
    private readonly Mock<ICrashReporter> _crashes = new();

    public WorkoutSessionViewModelTests()
    {
        AppResources.Culture = new CultureInfo("uk");
        _profiles = new ProfileService(_db);
        _workouts = new WorkoutService(_db, Catalog, _profiles);
    }

    public void Dispose()
    {
        AppResources.Culture = _previousCulture;
        _db.Dispose();
    }

    // ---- Helpers ----------------------------------------------------------------

    private static WorkoutLaunch Classic(WorkoutSessionContext? context = null) => new()
    {
        Workout = Catalog.FindWorkout("classic-circuit")!,
        Level = WorkoutLevel.Intermediate,
        Options = new WorkoutOptions(),
        Context = context
    };

    private WorkoutSessionViewModel Screen(WorkoutLaunch? launch = null, IWorkoutService? workouts = null) =>
        new(new WorkoutTimelineBuilder(Catalog), workouts ?? _workouts, _profiles, _cues, _timer, _screen.Object,
            _navigation.Object, _dialogs.Object, _clock, _crashes.Object, _cards)
        {
            Launch = launch ?? Classic()
        };

    private async Task<WorkoutSessionViewModel> Started(WorkoutLaunch? launch = null, IWorkoutService? workouts = null)
    {
        var screen = Screen(launch, workouts);
        await screen.StartAsync();
        return screen;
    }

    /// <summary>
    /// Lets time pass the way the screen lives it: a tick every <see cref="WorkoutSessionViewModel.TickInterval"/>,
    /// the last one landing exactly on the moment asked for.
    /// </summary>
    private void Walk(double seconds)
    {
        var left = TimeSpan.FromSeconds(seconds);
        while (left > TimeSpan.Zero)
        {
            var step = left < WorkoutSessionViewModel.TickInterval ? left : WorkoutSessionViewModel.TickInterval;
            _clock.Advance(step);
            _timer.Tick();
            left -= step;
        }
    }

    private void TheQuestionIsAnsweredWith(string? choice) =>
        _dialogs.Setup(d => d.ShowActionSheetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string[]>()))
            .ReturnsAsync(choice);

    private void VerifyAsked(Times times) =>
        _dialogs.Verify(d => d.ShowActionSheetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string[]>()), times);

    private void VerifyWentBack(Times times) => _navigation.Verify(n => n.NavigateBackAsync(), times);

    private void VerifyWentToTheSummary(Times times) => _navigation.Verify(
        n => n.NavigateToAsync("../" + WorkoutRoutes.Summary, It.IsAny<IDictionary<string, object>?>()), times);

    // ---- Before the start and the start -----------------------------------------

    [Fact]
    public void BeforeTheStart_TheScreenShowsWhatTheSessionOpensWith()
    {
        var screen = Screen();

        screen.Title.Should().Be("Класичне коло");
        screen.Phase.Should().Be(WorkoutSessionPhase.NotStarted);
        screen.IsPrepare.Should().BeTrue();
        screen.ExerciseId.Should().Be("jumping-jacks");
        screen.ExerciseName.Should().Be("Джампінг-джек");
        screen.NextExerciseName.Should().Be("Сідничний місток");
        screen.ExerciseNumber.Should().Be(1);
        screen.ExerciseCount.Should().Be(12);
        screen.SecondsLeft.Should().Be(10);
        screen.SessionTimeLeft.Should().Be("8:00");
        screen.SessionProgress.Should().Be(0);

        // The figure loads nothing until it is told which one it is, and that is the profile's word.
        screen.Figure.Should().BeNull();
        _timer.IsRunning.Should().BeFalse();
        _cues.Said.Should().BeEmpty();
    }

    [Fact]
    public async Task Start_ReadsTheProfile_KeepsTheScreenAwake_StartsTheClock_AndSaysGetReady()
    {
        var profile = await _profiles.GetUserProfileAsync();
        profile.Gender = GenderType.Male;
        profile.WorkoutShirtColor = "#C26D53";
        profile.WorkoutSkinColor = "#8D5B3E";
        await _profiles.SaveUserProfileAsync(profile);

        var screen = await Started();

        screen.Figure.Should().Be(ExerciseFigure.Male);
        screen.ShirtColor.Should().Be("#C26D53");
        screen.SkinColor.Should().Be("#8D5B3E");
        screen.HairColor.Should().BeNull("a colour that was not chosen stays the model's own");
        screen.ShortsColor.Should().BeNull();

        screen.Phase.Should().Be(WorkoutSessionPhase.Running);
        screen.IsFigurePlaying.Should().BeTrue();
        _screen.Verify(s => s.KeepAwake(true), Times.Once);
        _timer.Interval.Should().Be(WorkoutSessionViewModel.TickInterval);
        _timer.IsRunning.Should().BeTrue();
        _cues.Prepared.Should().Be(1);
        _cues.Said.Should().Equal("Приготуйтесь. Джампінг-джек");
        _cues.SaidLines.Should().Equal("get-ready+exercise-jumping-jacks");
        _cues.Ready.Should().Contain(["get-ready", "rest-next", "three", "finished", "exercise-jumping-jacks", "exercise-side-plank"],
            "every line of the session is got ready before the first one is due");
        _cues.Played.Should().BeEmpty();
    }

    [Fact]
    public async Task TheScreenAppearingAgain_DoesNotStartTheSessionTwice()
    {
        var screen = await Started();
        Walk(3);

        await screen.StartAsync();

        _timer.Started.Should().Be(1);
        _cues.Prepared.Should().Be(1);
        _cues.Said.Should().HaveCount(1);
        screen.SecondsLeft.Should().Be(7);
    }

    // ---- The walk ----------------------------------------------------------------

    [Fact]
    public async Task TheClock_LeadsThroughGetReady_Exercise_AndRest()
    {
        var screen = await Started();

        Walk(10);
        screen.IsWork.Should().BeTrue();
        screen.ExerciseName.Should().Be("Джампінг-джек");
        screen.SecondsLeft.Should().Be(30);
        screen.ExerciseNumber.Should().Be(1);
        _cues.Played.Should().Equal(WorkoutSignal.EndingSoon, WorkoutSignal.ExerciseStart);
        _cues.Said.Should().Equal("Приготуйтесь. Джампінг-джек", "Три", "Два", "Один");

        Walk(15);
        _cues.Said.Last().Should().Be("Половина");
        screen.SegmentProgress.Should().BeApproximately(0.5, 0.001);

        Walk(15);
        screen.IsRest.Should().BeTrue();
        screen.SecondsLeft.Should().Be(10);

        // A rest shows what comes next: the figure demonstrates it while the person catches breath.
        screen.ExerciseId.Should().Be("glute-bridge");
        screen.ExerciseName.Should().Be("Сідничний місток");
        screen.ExerciseNumber.Should().Be(2);
        screen.NextExerciseName.Should().Be("Відтискання");
        _cues.Said.Last().Should().Be("Відпочинок. Далі: Сідничний місток");
        _cues.SaidLines.Last().Should().Be("rest-next+exercise-glute-bridge");
        _cues.Played.Last().Should().Be(WorkoutSignal.Rest);
        screen.SessionTimeLeft.Should().Be("7:20");
    }

    [Fact]
    public async Task SecondsLeft_CountDownLikeAClock_ThirtyAtTheStart_OneInTheLastSecond()
    {
        var screen = await Started();
        Walk(10);

        screen.SecondsLeft.Should().Be(30);
        Walk(0.5);
        screen.SecondsLeft.Should().Be(30);
        Walk(0.5);
        screen.SecondsLeft.Should().Be(29);
        Walk(28.9);
        screen.SecondsLeft.Should().Be(1);
        screen.IsWork.Should().BeTrue();
    }

    [Fact]
    public async Task AnExerciseHeldOnEachSide_ShowsTheSide_AndTheLastExerciseHasNoNext()
    {
        var screen = await Started();

        Walk(455);
        screen.ExerciseName.Should().Be("Бічна планка");
        screen.ExerciseNumber.Should().Be(12);
        screen.HasTwoSides.Should().BeTrue();
        screen.IsSecondSide.Should().BeFalse();
        screen.HasNextExercise.Should().BeFalse();

        Walk(10);
        screen.IsSecondSide.Should().BeTrue();
        _cues.Said.Last().Should().Be("Змініть сторону");
    }

    [Fact]
    public async Task AScreenThatSleptFortySeconds_WakesAtTheRightExercise_AndSaysNothingStale()
    {
        // AC2: the app was in the background, nothing ticked, the wall clock went on.
        var screen = await Started();
        Walk(12);
        var saidBefore = _cues.Said.Count;
        var playedBefore = _cues.Played.Count;

        _clock.Advance(TimeSpan.FromSeconds(40));
        _timer.Tick();

        screen.IsWork.Should().BeTrue();
        screen.ExerciseName.Should().Be("Сідничний місток");
        screen.SecondsLeft.Should().Be(28);
        _cues.Said.Should().HaveCount(saidBefore, "what fell due while the screen slept is dropped, not played in a queue");
        _cues.Played.Should().HaveCount(playedBefore);
    }

    [Fact]
    public async Task TheWordsOnTheScreen_FollowTheSession()
    {
        var screen = await Started();
        screen.StageText.Should().Be("Приготуйтесь");
        screen.NextText.Should().BeEmpty("the exercise that follows the get-ready is the one on screen");
        screen.ProgressText.Should().Be("1 з 12");

        Walk(12);
        screen.HasStageText.Should().BeFalse("an exercise being done needs no word over its name");
        screen.NextText.Should().Be("Далі: Сідничний місток");

        screen.TogglePauseCommand.Execute(null);
        screen.StageText.Should().Be("Пауза");
        screen.TogglePauseCommand.Execute(null);

        Walk(30);
        screen.StageText.Should().Be("Відпочинок");
        screen.HasNextText.Should().BeFalse();
        screen.ProgressText.Should().Be("2 з 12");

        Walk(418);
        screen.ExerciseName.Should().Be("Бічна планка");
        screen.HasSideText.Should().BeFalse();
        screen.HasNextText.Should().BeFalse("the last exercise has nothing after it");
        Walk(10);
        screen.SideText.Should().Be("Друга сторона");
    }

    // ---- Pause and skip ------------------------------------------------------------

    [Fact]
    public async Task Pause_FreezesTheSessionAndTheFigure_AndCutsTheVoice_ResumeGoesOnFromThere()
    {
        var screen = await Started();
        Walk(15);
        var said = _cues.Said.Count;

        screen.TogglePauseCommand.Execute(null);

        screen.IsPaused.Should().BeTrue();
        screen.IsFigurePlaying.Should().BeFalse();
        _cues.Interrupted.Should().Be(1);

        Walk(60);
        screen.SecondsLeft.Should().Be(25);
        _cues.Said.Should().HaveCount(said);

        screen.TogglePauseCommand.Execute(null);

        screen.IsPaused.Should().BeFalse();
        screen.IsFigurePlaying.Should().BeTrue();
        Walk(10);
        screen.SecondsLeft.Should().Be(15);
        _cues.Said.Last().Should().Be("Половина");
    }

    [Fact]
    public async Task Skip_JumpsToTheNextStretch_AndSaysWhatItOpensWith()
    {
        var screen = await Started();
        Walk(15);

        screen.SkipCommand.Execute(null);

        screen.IsRest.Should().BeTrue();
        screen.ExerciseName.Should().Be("Сідничний місток");
        screen.SecondsLeft.Should().Be(10);
        _cues.Interrupted.Should().Be(1);
        _cues.Said.Last().Should().Be("Відпочинок. Далі: Сідничний місток");
        _cues.Said.Should().NotContain("Половина", "the half of the skipped exercise never came");
    }

    // ---- Voice and signals -----------------------------------------------------------

    [Fact]
    public async Task WithTheVoiceOff_NothingIsSaid_AndTheSignalsStillSound()
    {
        var profile = await _profiles.GetUserProfileAsync();
        profile.IsWorkoutVoiceEnabled = false;
        await _profiles.SaveUserProfileAsync(profile);

        var screen = await Started();
        Walk(45);

        screen.IsVoiceEnabled.Should().BeFalse();
        _cues.Said.Should().BeEmpty();
        _cues.Played.Should().Equal(
            WorkoutSignal.EndingSoon, WorkoutSignal.ExerciseStart, WorkoutSignal.EndingSoon, WorkoutSignal.Rest);
    }

    [Fact]
    public async Task WithTheSignalsOff_NothingSounds_AndTheVoiceStillSpeaks()
    {
        var profile = await _profiles.GetUserProfileAsync();
        profile.IsWorkoutSoundsEnabled = false;
        await _profiles.SaveUserProfileAsync(profile);

        var screen = await Started();
        Walk(45);

        screen.IsSoundsEnabled.Should().BeFalse();
        _cues.Played.Should().BeEmpty();
        _cues.Said.Should().Contain("Половина");
    }

    [Fact]
    public async Task TurningTheVoiceOffMidSession_CutsThePhrase_AndIsRemembered()
    {
        var screen = await Started();
        Walk(2);

        await screen.ToggleVoiceCommand.ExecuteAsync(null);
        await screen.ToggleSoundsCommand.ExecuteAsync(null);
        Walk(10);

        _cues.Interrupted.Should().Be(1);
        _cues.Said.Should().Equal("Приготуйтесь. Джампінг-джек");
        _cues.Played.Should().BeEmpty();

        var profile = await _profiles.GetUserProfileAsync();
        profile.IsWorkoutVoiceEnabled.Should().BeFalse();
        profile.IsWorkoutSoundsEnabled.Should().BeFalse();
    }

    // ---- The end -------------------------------------------------------------------

    [Fact]
    public async Task AWholeSession_EndsByItself_WritesTheRecord_AndAsksHowItWas()
    {
        IDictionary<string, object>? handedOver = null;
        _navigation.Setup(n => n.NavigateToAsync(It.IsAny<string>(), It.IsAny<IDictionary<string, object>?>()))
            .Callback<string, IDictionary<string, object>?>((_, parameters) => handedOver = parameters)
            .Returns(Task.CompletedTask);
        var screen = await Started();

        Walk(480);
        await screen.Closed;

        screen.Phase.Should().Be(WorkoutSessionPhase.Finished);
        _cues.Said.Last().Should().Be("Тренування завершено");
        _cues.Played.Last().Should().Be(WorkoutSignal.Finish);
        _cues.Released.Should().Be(1);
        _timer.IsRunning.Should().BeFalse();
        _screen.Verify(s => s.KeepAwake(false), Times.Once);

        var record = (await _workouts.GetSessionsAsync()).Should().ContainSingle().Subject;
        record.WorkoutId.Should().Be("classic-circuit");
        record.Level.Should().Be(WorkoutLevel.Intermediate);
        record.Outcome.Should().Be(WorkoutOutcome.Completed);
        record.ExercisesDone.Should().Be(12);
        record.ExercisesPlanned.Should().Be(12);
        record.ActiveSeconds.Should().Be(480);
        record.Counts.Should().BeTrue();

        VerifyWentToTheSummary(Times.Once());
        VerifyWentBack(Times.Never());
        handedOver.Should().ContainKey(WorkoutRoutes.SessionParameter);
        ((WorkoutSessionRecord)handedOver![WorkoutRoutes.SessionParameter]).Id.Should().Be(record.Id);

        // A timer that fires once more after the end changes nothing.
        _clock.Advance(TimeSpan.FromSeconds(5));
        screen.Tick();
        (await _workouts.GetSessionsAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task Close_DuringGetReady_LeavesWithoutAQuestion_AndWithoutARecord()
    {
        var screen = await Started();
        Walk(5);

        await screen.CloseCommand.ExecuteAsync(null);
        await screen.Closed;

        VerifyAsked(Times.Never());
        VerifyWentBack(Times.Once());
        VerifyWentToTheSummary(Times.Never());
        (await _workouts.GetSessionsAsync()).Should().BeEmpty("nothing was begun");
        _screen.Verify(s => s.KeepAwake(false), Times.Once);
        _cues.Released.Should().Be(1);
        _timer.IsRunning.Should().BeFalse();
    }

    [Fact]
    public async Task Close_BeforeTheSessionStarted_JustLeaves()
    {
        var screen = Screen();

        await screen.CloseCommand.ExecuteAsync(null);
        await screen.Closed;
        await screen.StartAsync();

        VerifyWentBack(Times.Once());
        _timer.IsRunning.Should().BeFalse();
        _cues.Prepared.Should().Be(0);
        screen.Phase.Should().Be(WorkoutSessionPhase.NotStarted);
    }

    [Fact]
    public async Task Close_AfterAnExerciseBegan_PausesAndAsks_AndKeepGoingResumesWhereItStood()
    {
        var screen = await Started();
        Walk(15);
        var pausedWhileAsked = false;
        _dialogs.Setup(d => d.ShowActionSheetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string[]>()))
            .Callback(() =>
            {
                // The person reads the question for twenty seconds; the session must not run on.
                pausedWhileAsked = screen.IsPaused;
                Walk(20);
            })
            .ReturnsAsync((string?)null);

        await screen.CloseCommand.ExecuteAsync(null);

        pausedWhileAsked.Should().BeTrue();
        _dialogs.Verify(d => d.ShowActionSheetAsync(
            "Закінчити тренування?", "Продовжити",
            It.Is<string[]>(options => options.SequenceEqual(new[] { "Завершити на цьому" }))), Times.Once);
        screen.IsPaused.Should().BeFalse();
        screen.SecondsLeft.Should().Be(25);
        screen.Closed.IsCompleted.Should().BeFalse();
        (await _workouts.GetSessionsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Close_WhilePaused_AndKeepGoing_LeavesThePauseAsItWas()
    {
        var screen = await Started();
        Walk(15);
        screen.TogglePauseCommand.Execute(null);
        TheQuestionIsAnsweredWith(null);

        await screen.CloseCommand.ExecuteAsync(null);

        screen.IsPaused.Should().BeTrue("the person paused it themselves; answering 'keep going' does not start it");
    }

    [Fact]
    public async Task Close_FinishHere_KeepsTheSessionAsEndedEarly_AndAsksHowItWas()
    {
        var screen = await Started();
        Walk(285); // seven exercises done, in the rest before the eighth
        TheQuestionIsAnsweredWith("Завершити на цьому");

        await screen.CloseCommand.ExecuteAsync(null);
        await screen.Closed;

        var record = (await _workouts.GetSessionsAsync()).Should().ContainSingle().Subject;
        record.Outcome.Should().Be(WorkoutOutcome.EndedEarly);
        record.ExercisesDone.Should().Be(7);
        record.Counts.Should().BeTrue("more than half of the exercises were done");
        VerifyWentToTheSummary(Times.Once());
        VerifyWentBack(Times.Never());
        _cues.Said.Should().NotContain("Тренування завершено", "a session ended by hand is not announced as run to its end");
    }

    [Fact]
    public async Task Close_FinishHere_BeforeHalfIsDone_KeepsTheSession_ButDoesNotCountIt()
    {
        var screen = await Started();
        Walk(100);
        TheQuestionIsAnsweredWith("Завершити на цьому");

        await screen.CloseCommand.ExecuteAsync(null);
        await screen.Closed;

        var record = (await _workouts.GetSessionsAsync()).Should().ContainSingle().Subject;
        record.Outcome.Should().Be(WorkoutOutcome.EndedEarly);
        record.ExercisesDone.Should().Be(2);
        record.Counts.Should().BeFalse("half of the exercises is what counts (the owner's word, 2026-12-08)");
        VerifyWentToTheSummary(Times.Once());
        VerifyWentBack(Times.Never());
    }

    [Fact]
    public async Task Close_TappedTwice_AsksOnce()
    {
        var screen = await Started();
        Walk(15);
        var answer = new TaskCompletionSource<string?>();
        _dialogs.Setup(d => d.ShowActionSheetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string[]>()))
            .Returns(answer.Task);

        var first = screen.CloseCommand.ExecuteAsync(null);
        await screen.CloseCommand.ExecuteAsync(null);
        answer.SetResult("Завершити на цьому");
        await first;
        await screen.Closed;

        VerifyAsked(Times.Once());
        (await _workouts.GetSessionsAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task ABuiltWorkoutOnAPlanDay_GoesUnderItsOwnName_AndTheRecordKeepsWhereItCameFrom()
    {
        var built = await _workouts.SaveCustomWorkoutAsync(new CustomWorkout
        {
            Name = "Ранкова трійка",
            Exercises = ["squat", "plank", "crunches"],
            WorkSeconds = 20,
            RestSeconds = 5
        });
        var run = Guid.NewGuid();
        var launch = new WorkoutLaunch
        {
            Workout = built.ToDefinition(),
            Level = WorkoutLevel.Beginner,
            Options = new WorkoutOptions(),
            Context = new WorkoutSessionContext { CustomWorkout = built, PlanRunId = run, PlanDayIndex = 4 }
        };

        var screen = await Started(launch);
        screen.Title.Should().Be("Ранкова трійка");
        screen.ExerciseCount.Should().Be(3);

        Walk(10 + 20 + 5 + 20 + 5 + 20);
        await screen.Closed;

        var record = (await _workouts.GetSessionsAsync()).Should().ContainSingle().Subject;
        record.CustomWorkoutId.Should().Be(built.Id);
        record.WorkoutName.Should().Be("Ранкова трійка");
        record.PlanRunId.Should().Be(run);
        record.PlanDayIndex.Should().Be(4);
        record.Outcome.Should().Be(WorkoutOutcome.Completed);
    }

    [Fact]
    public async Task ADiaryThatTurnedReadOnlyMeanwhile_StillLetsThePersonOut()
    {
        var refusing = new WorkoutService(_db, Catalog, _profiles, new RefusingGuard());
        var screen = await Started(workouts: refusing);

        Walk(480);
        await screen.Closed;

        (await _workouts.GetSessionsAsync()).Should().BeEmpty();
        VerifyWentBack(Times.Once());
        _crashes.Verify(c => c.Record(It.IsAny<string>(), It.IsAny<Exception?>()), Times.Never);
    }

    [Fact]
    public async Task ARecordThatCouldNotBeWritten_IsReported_AndStillLetsThePersonOut()
    {
        var broken = new Mock<IWorkoutService>();
        broken.Setup(w => w.RecordSessionAsync(It.IsAny<WorkoutSessionResult>(), It.IsAny<WorkoutSessionContext?>()))
            .ThrowsAsync(new InvalidOperationException("disk full"));
        var screen = await Started(workouts: broken.Object);

        Walk(480);
        await screen.Closed;

        VerifyWentBack(Times.Once());
        _crashes.Verify(c => c.Record(It.Is<string>(s => s.Contains("survived")), It.IsAny<InvalidOperationException>()), Times.Once);
        _screen.Verify(s => s.KeepAwake(false), Times.Once);
    }

    [Fact]
    public async Task AScreenTakenAway_BreaksTheSessionOff_RecordsIt_AndTakesNobodyAnywhere()
    {
        var screen = await Started();
        Walk(100);

        await screen.AbandonAsync();

        screen.Closed.IsCompleted.Should().BeTrue();
        var record = (await _workouts.GetSessionsAsync()).Should().ContainSingle().Subject;
        record.Outcome.Should().Be(WorkoutOutcome.Aborted);
        _navigation.VerifyNoOtherCalls();
        _timer.IsRunning.Should().BeFalse();
        _screen.Verify(s => s.KeepAwake(false), Times.Once);
        _cues.Interrupted.Should().Be(1);
        _cues.Released.Should().Be(1);

        // And a second farewell is not a second record.
        await screen.AbandonAsync();
        (await _workouts.GetSessionsAsync()).Should().ContainSingle();
    }

    // ---- The card outside the app (R14) --------------------------------------------

    [Fact]
    public void BeforeTheStart_ThereIsNoCard()
    {
        Screen();

        _cards.Shown.Should().BeEmpty();
        _cards.Ended.Should().Be(0);
    }

    [Fact]
    public async Task TheCard_GoesUpAtTheStart_WithTheWorkout_TheExercise_AndTheWholeTime()
    {
        await Started();

        var card = _cards.Shown.Should().ContainSingle().Subject;
        card.Workout.Should().Be("Класичне коло");
        card.Exercise.Should().Be("Джампінг-джек");
        card.Note.Should().Be("1 з 12");
        card.Finished.Should().Be("Тренування завершено");
        card.SecondsLeft.Should().BeApproximately(480, 0.01);
        card.IsPaused.Should().BeFalse();
        _cards.Ended.Should().Be(0);
    }

    [Fact]
    public async Task TheCard_IsWrittenAgainWhenTheExerciseChanges_AndNotAtEveryTick()
    {
        await Started();

        // "Get ready" and the exercise it leads into read the same on the card.
        Walk(39);
        _cards.Shown.Should().ContainSingle();

        Walk(2);
        _cards.Shown.Should().HaveCount(2);
        var card = _cards.Shown.Last();
        card.Exercise.Should().Be("Сідничний місток");
        card.Note.Should().Be("2 з 12");
        card.SecondsLeft.Should().BeApproximately(440, 0.05);
        card.IsPaused.Should().BeFalse();
    }

    [Fact]
    public async Task APause_StopsTheTimeOnTheCard_AndGoingOnStartsItAgain()
    {
        var screen = await Started();
        Walk(15);

        screen.TogglePauseCommand.Execute(null);

        _cards.Shown.Should().HaveCount(2);
        var paused = _cards.Shown.Last();
        paused.IsPaused.Should().BeTrue();
        paused.Note.Should().Be("Пауза");
        paused.Exercise.Should().Be("Джампінг-джек");
        paused.SecondsLeft.Should().BeApproximately(465, 0.01);

        // However long the pause, the card is not written again.
        Walk(60);
        _cards.Shown.Should().HaveCount(2);

        screen.TogglePauseCommand.Execute(null);

        _cards.Shown.Should().HaveCount(3);
        var running = _cards.Shown.Last();
        running.IsPaused.Should().BeFalse();
        running.Note.Should().Be("1 з 12");
        running.SecondsLeft.Should().BeApproximately(465, 0.01);
    }

    [Fact]
    public async Task ASkip_BringsTheEndOnTheCardNearer()
    {
        var screen = await Started();
        Walk(15);

        screen.SkipCommand.Execute(null);

        _cards.Shown.Should().HaveCount(2);
        var card = _cards.Shown.Last();
        card.Exercise.Should().Be("Сідничний місток");
        card.SecondsLeft.Should().BeApproximately(440, 0.01);
    }

    [Fact]
    public async Task ASkipThatLeavesTheExerciseAsItWas_StillMovesTheTimeOnTheCard()
    {
        var screen = await Started();
        Walk(4);

        screen.SkipCommand.Execute(null);

        _cards.Shown.Should().HaveCount(2);
        var card = _cards.Shown.Last();
        card.Exercise.Should().Be("Джампінг-джек");
        card.Note.Should().Be("1 з 12");
        card.SecondsLeft.Should().BeApproximately(470, 0.01);
    }

    [Fact]
    public async Task AWholeSession_WritesTheCardOncePerExercise_AndTakesItDownAtTheEnd()
    {
        var screen = await Started();

        Walk(480);
        await screen.Closed;

        _cards.Shown.Select(card => card.Note).Should().Equal(Enumerable.Range(1, 12).Select(n => $"{n} з 12"));
        _cards.Ended.Should().Be(1);
    }

    [Fact]
    public async Task ASessionBrokenOff_TakesItsCardDown_AndWritesNothingAfter()
    {
        var screen = await Started();
        Walk(100);

        await screen.AbandonAsync();

        _cards.Ended.Should().Be(1);
        var written = _cards.Shown.Count;

        _clock.Advance(TimeSpan.FromSeconds(5));
        screen.Tick();
        _cards.Shown.Should().HaveCount(written);
        _cards.Ended.Should().Be(1);
    }

    [Fact]
    public async Task WhereThereIsNoSuchCard_TheSessionRunsAsItDid()
    {
        var screen = new WorkoutSessionViewModel(
            new WorkoutTimelineBuilder(Catalog), _workouts, _profiles, _cues, _timer, _screen.Object,
            _navigation.Object, _dialogs.Object, _clock)
        {
            Launch = Classic()
        };
        await screen.StartAsync();

        Walk(480);
        await screen.Closed;

        screen.Phase.Should().Be(WorkoutSessionPhase.Finished);
        (await _workouts.GetSessionsAsync()).Should().ContainSingle();
    }

    // ---- The reminders of the plan (D8) --------------------------------------------

    private WorkoutSessionViewModel ScreenWith(Mock<IWorkoutReminderService> reminders, IWorkoutService? workouts = null)
    {
        reminders.Setup(r => r.RefreshAsync()).Returns(Task.CompletedTask);
        return new WorkoutSessionViewModel(
            new WorkoutTimelineBuilder(Catalog), workouts ?? _workouts, _profiles, _cues, _timer, _screen.Object,
            _navigation.Object, _dialogs.Object, _clock, reminders: reminders.Object)
        {
            Launch = Classic()
        };
    }

    [Fact]
    public async Task ASessionWritten_HasTheRemindersOfThePlanPlacedAnew()
    {
        var reminders = new Mock<IWorkoutReminderService>();
        var screen = ScreenWith(reminders);
        await screen.StartAsync();
        Walk(100);
        reminders.Verify(r => r.RefreshAsync(), Times.Never);

        Walk(380);
        await screen.Closed;

        (await _workouts.GetSessionsAsync()).Should().ContainSingle();
        reminders.Verify(r => r.RefreshAsync(), Times.Once);
    }

    [Fact]
    public async Task ASessionThatCouldNotBeWritten_LeavesTheRemindersAsTheyWere()
    {
        var broken = new Mock<IWorkoutService>();
        broken.Setup(w => w.RecordSessionAsync(It.IsAny<WorkoutSessionResult>(), It.IsAny<WorkoutSessionContext?>()))
            .ThrowsAsync(new InvalidOperationException("disk full"));
        var reminders = new Mock<IWorkoutReminderService>();
        var screen = ScreenWith(reminders, broken.Object);
        await screen.StartAsync();

        Walk(480);
        await screen.Closed;

        reminders.Verify(r => r.RefreshAsync(), Times.Never);
    }

    // ---- The habit "Physical activity" (the owner's word, 2026-12-12) -----------------

    private WorkoutSessionViewModel ScreenWith(Mock<IWorkoutHabitMarker> marker, IWorkoutService? workouts = null) =>
        new(new WorkoutTimelineBuilder(Catalog), workouts ?? _workouts, _profiles, _cues, _timer, _screen.Object,
            _navigation.Object, _dialogs.Object, _clock, habitMarker: marker.Object)
        {
            Launch = Classic()
        };

    [Fact]
    public async Task ASessionWritten_IsHandedOnForTheHabitOfItsDay_BeforeTheSummaryOpensTheDay()
    {
        var steps = new List<string>();
        var marker = new Mock<IWorkoutHabitMarker>();
        marker.Setup(m => m.MarkAsync(It.IsAny<WorkoutSessionRecord>()))
            .Callback(() => steps.Add("habit"))
            .ReturnsAsync(true);
        _navigation.Setup(n => n.NavigateToAsync(It.IsAny<string>(), It.IsAny<IDictionary<string, object>?>()))
            .Callback(() => steps.Add("summary"))
            .Returns(Task.CompletedTask);
        var screen = ScreenWith(marker);
        await screen.StartAsync();

        Walk(480);
        await screen.Closed;

        var record = (await _workouts.GetSessionsAsync()).Should().ContainSingle().Subject;
        marker.Verify(m => m.MarkAsync(It.Is<WorkoutSessionRecord>(session => session.Id == record.Id)), Times.Once);
        steps.Should().Equal("habit", "summary");
    }

    [Fact]
    public async Task ASessionThatCouldNotBeWritten_TicksNoHabit()
    {
        var broken = new Mock<IWorkoutService>();
        broken.Setup(w => w.RecordSessionAsync(It.IsAny<WorkoutSessionResult>(), It.IsAny<WorkoutSessionContext?>()))
            .ThrowsAsync(new InvalidOperationException("disk full"));
        var marker = new Mock<IWorkoutHabitMarker>();
        var screen = ScreenWith(marker, broken.Object);
        await screen.StartAsync();

        Walk(480);
        await screen.Closed;

        marker.Verify(m => m.MarkAsync(It.IsAny<WorkoutSessionRecord>()), Times.Never);
    }

    // ---- Health (R16; the owner's word, 2026-12-19) -----------------------------------

    private WorkoutSessionViewModel ScreenWith(Mock<IWorkoutHealthWriter> health, IWorkoutService? workouts = null) =>
        new(new WorkoutTimelineBuilder(Catalog), workouts ?? _workouts, _profiles, _cues, _timer, _screen.Object,
            _navigation.Object, _dialogs.Object, _clock, health: health.Object)
        {
            Launch = Classic(),
            HealthPatience = TimeSpan.FromMilliseconds(50)
        };

    [Fact]
    public async Task ASessionWritten_IsHandedToHealthWithItsPauses_BeforeTheSummaryOpens()
    {
        var steps = new List<string>();
        IReadOnlyList<WorkoutPause>? pauses = null;
        var health = new Mock<IWorkoutHealthWriter>();
        health.Setup(h => h.WriteAsync(It.IsAny<WorkoutSessionRecord>(), It.IsAny<IReadOnlyList<WorkoutPause>?>()))
            .Callback((WorkoutSessionRecord _, IReadOnlyList<WorkoutPause>? handed) =>
            {
                steps.Add("health");
                pauses = handed;
            })
            .ReturnsAsync(true);
        _navigation.Setup(n => n.NavigateToAsync(It.IsAny<string>(), It.IsAny<IDictionary<string, object>?>()))
            .Callback(() => steps.Add("summary"))
            .Returns(Task.CompletedTask);
        var screen = ScreenWith(health);
        await screen.StartAsync();

        Walk(100);
        var pausedAt = _clock.GetUtcNow();
        screen.TogglePauseCommand.Execute(null);
        _clock.Advance(TimeSpan.FromSeconds(40));
        screen.TogglePauseCommand.Execute(null);
        Walk(380);
        await screen.Closed;

        var record = (await _workouts.GetSessionsAsync()).Should().ContainSingle().Subject;
        health.Verify(
            h => h.WriteAsync(It.Is<WorkoutSessionRecord>(session => session.Id == record.Id), It.IsAny<IReadOnlyList<WorkoutPause>?>()),
            Times.Once);
        pauses.Should().Equal(new WorkoutPause(pausedAt, pausedAt.AddSeconds(40)));
        steps.Should().Equal("health", "summary");
    }

    [Fact]
    public async Task ASessionThatCouldNotBeWritten_IsNotHandedToHealth()
    {
        var broken = new Mock<IWorkoutService>();
        broken.Setup(w => w.RecordSessionAsync(It.IsAny<WorkoutSessionResult>(), It.IsAny<WorkoutSessionContext?>()))
            .ThrowsAsync(new InvalidOperationException("disk full"));
        var health = new Mock<IWorkoutHealthWriter>();
        var screen = ScreenWith(health, broken.Object);
        await screen.StartAsync();

        Walk(480);
        await screen.Closed;

        health.Verify(h => h.WriteAsync(It.IsAny<WorkoutSessionRecord>(), It.IsAny<IReadOnlyList<WorkoutPause>?>()), Times.Never);
    }

    [Fact]
    public async Task ASessionLeftDuringGetReady_LeavesNothingForHealth()
    {
        var health = new Mock<IWorkoutHealthWriter>();
        var screen = ScreenWith(health);
        await screen.StartAsync();

        Walk(5);
        await screen.CloseCommand.ExecuteAsync(null);
        await screen.Closed;

        health.Verify(h => h.WriteAsync(It.IsAny<WorkoutSessionRecord>(), It.IsAny<IReadOnlyList<WorkoutPause>?>()), Times.Never);
    }

    [Fact]
    public async Task AHealthThatDoesNotAnswer_DoesNotKeepThePersonOnAFinishedSession()
    {
        var never = new TaskCompletionSource<bool>();
        var health = new Mock<IWorkoutHealthWriter>();
        health.Setup(h => h.WriteAsync(It.IsAny<WorkoutSessionRecord>(), It.IsAny<IReadOnlyList<WorkoutPause>?>()))
            .Returns(never.Task);
        var screen = ScreenWith(health);
        await screen.StartAsync();

        Walk(480);
        var closed = await Task.WhenAny(screen.Closed, Task.Delay(TimeSpan.FromSeconds(20)));

        closed.Should().BeSameAs(screen.Closed, "the summary opens after a short patience, Health or no Health");
        VerifyWentToTheSummary(Times.Once());
    }

    // ---- The watch follows (R17; the owner's word, 2026-12-19) ---------------------

    private WorkoutSessionViewModel ScreenWith(Mock<IWorkoutWatchMirror> watch, Mock<IWorkoutHealthWriter>? health = null) =>
        new(new WorkoutTimelineBuilder(Catalog), _workouts, _profiles, _cues, _timer, _screen.Object,
            _navigation.Object, _dialogs.Object, _clock, health: health?.Object, watch: watch.Object)
        {
            Launch = Classic(),
            HealthPatience = TimeSpan.FromMilliseconds(50)
        };

    [Fact]
    public async Task TheWatchIsToldOfTheStart_OfEveryMoveByHand_AndOfTheEnd()
    {
        var said = new List<string>();
        var begun = Guid.Empty;
        WorkoutSessionResult? ended = null;
        bool? kept = null;
        var watch = new Mock<IWorkoutWatchMirror>();
        watch.Setup(w => w.Begin(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<WorkoutTimeline>(), It.IsAny<WorkoutSessionState>()))
            .Callback((Guid id, string _, WorkoutTimeline _, WorkoutSessionState state) =>
            {
                begun = id;
                said.Add("begin " + state.Phase);
            });
        watch.Setup(w => w.Move(It.IsAny<WorkoutSessionState>()))
            .Callback((WorkoutSessionState state) => said.Add("move " + state.Phase));
        watch.Setup(w => w.End(It.IsAny<WorkoutSessionResult>(), It.IsAny<bool>()))
            .Callback((WorkoutSessionResult result, bool keeps) =>
            {
                ended = result;
                kept = keeps;
                said.Add("end");
            });
        var screen = ScreenWith(watch);
        await screen.StartAsync();

        Walk(100);
        screen.TogglePauseCommand.Execute(null);
        screen.TogglePauseCommand.Execute(null);
        screen.SkipCommand.Execute(null);
        Walk(480);
        await screen.Closed;

        said.Should().Equal("begin Running", "move Paused", "move Running", "move Running", "end");
        var record = (await _workouts.GetSessionsAsync()).Should().ContainSingle().Subject;
        record.Id.Should().Be(begun, "the watch names the session by the id its record has");
        ended!.Id.Should().Be(begun);
        kept.Should().BeTrue();
        watch.VerifyRemove(w => w.Command -= It.IsAny<Action<WatchLiveCommandKind>>(), Times.Once());
    }

    [Fact]
    public async Task ATapOnTheWrist_DoesWhatTheButtonHereDoes()
    {
        var watch = new Mock<IWorkoutWatchMirror>();
        var screen = ScreenWith(watch);
        await screen.StartAsync();
        Walk(15);

        watch.Raise(w => w.Command += null, WatchLiveCommandKind.Pause);
        screen.IsPaused.Should().BeTrue();

        // A second "pause" changes nothing here, and the watch is told where the session stands.
        watch.Invocations.Clear();
        watch.Raise(w => w.Command += null, WatchLiveCommandKind.Pause);
        screen.IsPaused.Should().BeTrue();
        watch.Verify(w => w.Move(It.Is<WorkoutSessionState>(state => state.Phase == WorkoutSessionPhase.Paused)), Times.Once);

        watch.Raise(w => w.Command += null, WatchLiveCommandKind.Resume);
        screen.IsPaused.Should().BeFalse();

        var stretch = screen.SegmentKind;
        watch.Raise(w => w.Command += null, WatchLiveCommandKind.Skip);
        screen.SegmentKind.Should().NotBe(stretch, "the session went on to its next stretch");

        Walk(60);
        watch.Raise(w => w.Command += null, WatchLiveCommandKind.Finish);
        await screen.Closed;

        var record = (await _workouts.GetSessionsAsync()).Should().ContainSingle().Subject;
        record.Outcome.Should().Be(WorkoutOutcome.EndedEarly);
        VerifyWentToTheSummary(Times.Once());
    }

    [Fact]
    public async Task ASessionTheWatchMeasures_IsLeftToTheWatch_AndThePhoneWritesNothingToHealth()
    {
        var steps = new List<string>();
        var watch = new Mock<IWorkoutWatchMirror>();
        watch.Setup(w => w.WatchMeasures(It.IsAny<Guid>())).Callback(() => steps.Add("asked")).Returns(true);
        watch.Setup(w => w.End(It.IsAny<WorkoutSessionResult>(), It.IsAny<bool>())).Callback(() => steps.Add("end"));
        var health = new Mock<IWorkoutHealthWriter>();
        var screen = ScreenWith(watch, health);
        await screen.StartAsync();

        Walk(480);
        await screen.Closed;

        var record = (await _workouts.GetSessionsAsync()).Should().ContainSingle().Subject;
        health.Verify(h => h.LeaveToWatch(It.Is<WorkoutSessionRecord>(session => session.Id == record.Id)), Times.Once);
        health.Verify(h => h.WriteAsync(It.IsAny<WorkoutSessionRecord>(), It.IsAny<IReadOnlyList<WorkoutPause>?>()), Times.Never);
        steps.Should().Equal(new[] { "asked", "end" }, "what the watch says after it heard of the end is about nothing");
    }

    [Fact]
    public async Task AWatchThatOnlyShowsTheSession_LeavesTheWritingToThePhone()
    {
        var watch = new Mock<IWorkoutWatchMirror>();
        var health = new Mock<IWorkoutHealthWriter>();
        health.Setup(h => h.WriteAsync(It.IsAny<WorkoutSessionRecord>(), It.IsAny<IReadOnlyList<WorkoutPause>?>())).ReturnsAsync(true);
        var screen = ScreenWith(watch, health);
        await screen.StartAsync();

        Walk(480);
        await screen.Closed;

        health.Verify(h => h.WriteAsync(It.IsAny<WorkoutSessionRecord>(), It.IsAny<IReadOnlyList<WorkoutPause>?>()), Times.Once);
        health.Verify(h => h.LeaveToWatch(It.IsAny<WorkoutSessionRecord>()), Times.Never);
    }

    [Fact]
    public async Task ASessionClosedBeforeItStarted_NeverTroublesTheWatch()
    {
        var watch = new Mock<IWorkoutWatchMirror>();
        var screen = ScreenWith(watch);

        await screen.CloseCommand.ExecuteAsync(null);
        await screen.Closed;

        watch.VerifyNoOtherCalls();
    }

    // ---- Doubles -------------------------------------------------------------------

    /// <summary>A timer that fires only when the test says so.</summary>
    private sealed class HandTimer : IUiTimer
    {
        private Action? _tick;

        public TimeSpan Interval { get; private set; }

        public int Started { get; private set; }

        public bool IsRunning => _tick is not null;

        public IDisposable Start(TimeSpan interval, Action tick)
        {
            Interval = interval;
            Started++;
            _tick = tick;
            return new Handle(this);
        }

        public void Tick() => _tick?.Invoke();

        private sealed class Handle(HandTimer timer) : IDisposable
        {
            public void Dispose() => timer._tick = null;
        }
    }

    /// <summary>A voice that writes down what it was asked to say and play.</summary>
    private sealed class WrittenDownCues : IWorkoutCuePlayer
    {
        /// <summary>What was said, as the words its lines stand for.</summary>
        public List<string> Said { get; } = [];

        /// <summary>The same, as the recorded lines that were asked for.</summary>
        public List<string> SaidLines { get; } = [];

        /// <summary>The lines the session asked to have ready.</summary>
        public List<string> Ready { get; } = [];

        public List<WorkoutSignal> Played { get; } = [];

        public int Prepared { get; private set; }

        public int Interrupted { get; private set; }

        public int Released { get; private set; }

        public Task PrepareAsync(IReadOnlyCollection<string> lines)
        {
            Prepared++;
            Ready.AddRange(lines);
            return Task.CompletedTask;
        }

        public void Play(WorkoutSignal signal) => Played.Add(signal);

        public void Say(IReadOnlyList<string> lines)
        {
            Said.Add(string.Join(' ', lines.Select(WorkoutCueScript.Words)));
            SaidLines.Add(string.Join('+', lines));
        }

        public void Interrupt() => Interrupted++;

        public void Release() => Released++;
    }

    /// <summary>A lock screen that writes down the cards it was handed.</summary>
    private sealed class WrittenDownCards : IWorkoutLiveActivity
    {
        public List<WorkoutLiveActivityCard> Shown { get; } = [];

        public int Ended { get; private set; }

        public void Show(WorkoutLiveActivityCard card) => Shown.Add(card);

        public void End() => Ended++;
    }

    private sealed class RefusingGuard : IAccessGuard
    {
        public bool CanWrite => false;

        public void EnsureWritable() => throw new ReadOnlyAccessException();
    }
}
