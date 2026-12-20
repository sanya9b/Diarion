using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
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
/// The screens of the programs to a result (spec 22, R18): the leaf of cards, the screen of a
/// program, a day of it set by set, and what the summary says of such a day. The database is a
/// real one in memory; the clock and the timer are moved by hand.
/// </summary>
public class ProgressionViewModelsTests : IDisposable
{
    private readonly CultureInfo? _previousCulture = AppResources.Culture;
    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly ProfileService _profiles;
    private readonly WorkoutService _workouts;
    private readonly ProgressionService _progressions;
    private readonly IWorkoutCatalog _catalog = WorkoutCatalog.LoadEmbedded();
    private readonly FakeTimeProvider _clock = new(new DateTime(2026, 12, 7, 10, 0, 0));
    private readonly HandTimer _timer = new();
    private readonly PlayedSignals _cues = new();
    private readonly Mock<IScreenAwakeService> _screen = new();
    private readonly Mock<INavigationService> _navigation = new();
    private readonly Mock<IDialogService> _dialogs = new();
    private readonly Mock<IWorkoutAccess> _gate = new();
    private readonly Mock<IAccessGuard> _access = new();
    private readonly Mock<IWorkoutHabitMarker> _habit = new();
    private readonly List<PaywallReason> _paywalls = [];

    public ProgressionViewModelsTests()
    {
        AppResources.Culture = new CultureInfo("uk");
        _profiles = new ProfileService(_db);
        _workouts = new WorkoutService(_db, WorkoutCatalog.LoadEmbedded(), _profiles);
        _progressions = new ProgressionService(_db);
        _access.SetupGet(a => a.CanWrite).Returns(true);
        _dialogs.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(true);
        WeakReferenceMessenger.Default.Register<ProgressionViewModelsTests, PaywallRequestedMessage>(
            this, static (test, message) => test._paywalls.Add(message.Reason));
    }

    public void Dispose()
    {
        WeakReferenceMessenger.Default.UnregisterAll(this);
        AppResources.Culture = _previousCulture;
        _db.Dispose();
    }

    private DateTime Today => _clock.GetLocalNow().Date;

    // ---- Helpers -------------------------------------------------------------

    private ProgressionsViewModel Leaf() => new(_progressions, _gate.Object, _navigation.Object);

    private async Task<ProgressionViewModel> Page(string programId)
    {
        var page = new ProgressionViewModel(
            _progressions, _profiles, _gate.Object, _access.Object, _navigation.Object, _dialogs.Object, _clock)
        {
            ProgramId = programId
        };
        await page.LoadAsync();
        return page;
    }

    private async Task<ProgressionSessionViewModel> Day(string programId)
    {
        var day = new ProgressionSessionViewModel(
            _progressions, _workouts, _profiles, _cues, _timer, _screen.Object, _navigation.Object, _dialogs.Object,
            _clock, habitMarker: _habit.Object)
        {
            ProgramId = programId
        };
        await day.LoadAsync();
        return day;
    }

    /// <summary>A run begun today with its first test done as given.</summary>
    private async Task<ProgressionStatus> Tested(string programId, int result)
    {
        var begun = await _progressions.StartAsync(programId, Today);
        var plan = ProgressionPlanner.Plan(begun)!;
        var done = await _progressions.RecordDayAsync(begun.Run!.Id, plan, [result], _clock.GetUtcNow(), _clock.GetUtcNow().AddMinutes(2));
        return done.Status;
    }

    /// <summary>The person's answer "yes" to the offer of a warm-up, as the profile keeps it.</summary>
    private async Task WarmUpOn()
    {
        var profile = await _profiles.GetUserProfileAsync();
        profile.IsWorkoutWarmupEnabled = true;
        await _profiles.SaveUserProfileAsync(profile);
    }

    private void Pass(double seconds)
    {
        _clock.Advance(TimeSpan.FromSeconds(seconds));
        _timer.Tick();
    }

    private IDictionary<string, object>? SummaryParameters()
    {
        IDictionary<string, object>? given = null;
        foreach (var call in _navigation.Invocations.Where(i => i.Method.Name == nameof(INavigationService.NavigateToAsync)))
        {
            if ((string)call.Arguments[0] == "../" + WorkoutRoutes.Summary) given = (IDictionary<string, object>?)call.Arguments[1];
        }

        return given;
    }

    // ---- The words -----------------------------------------------------------

    [Theory]
    [InlineData("uk")]
    [InlineData("en")]
    public void EveryProgram_HasItsNameAndItsLine_InBothLanguages(string language)
    {
        AppResources.Culture = new CultureInfo(language);

        foreach (var program in ProgressionPrograms.All)
        {
            ProgressionText.Name(program.Id).Should().NotBe(program.Id, $"{program.Id} has no name in '{language}'");
            ProgressionText.About(program.Id).Should().NotBeEmpty($"{program.Id} has no line in '{language}'");
        }
    }

    [Fact]
    public void Numbers_ReadAsRepetitions_OrAsAClock()
    {
        var pushUps = ProgressionPrograms.Find(ProgressionPrograms.PushUps)!;
        var plank = ProgressionPrograms.Find(ProgressionPrograms.PlankHold)!;

        ProgressionText.Amount(ProgressionUnit.Reps, 12).Should().Be("12");
        ProgressionText.Amount(ProgressionUnit.Seconds, 95).Should().Be("1:35");
        ProgressionText.Goal(pushUps, pushUps.Steps[^1]).Should().Be("50 за один раз");
        ProgressionText.Goal(plank, plank.Steps[1]).Should().Be("2:00 без перерви");
        // A program with an easier form names the exercise of each step; one with one form does not.
        ProgressionText.Step(pushUps, pushUps.Steps[0]).Should().Be("Відтискання з колін · 10 за один раз");
        ProgressionText.Step(plank, plank.Steps[0]).Should().Be("1:00 без перерви");
        ProgressionText.Sets(ProgressionUnit.Reps, [new() { Planned = 6 }, new() { Planned = 7 }, new() { Planned = 6, Open = true }])
            .Should().Be("6 · 7 · 6+");
        ProgressionText.Day(Today, Today).Should().Be("сьогодні");
        ProgressionText.Day(Today.AddDays(1), Today).Should().Be("завтра");
        ProgressionText.Day(Today.AddDays(2), Today).Should().Be(new CultureInfo("uk").DateTimeFormat.GetDayName(Today.AddDays(2).DayOfWeek));
    }

    [Fact]
    public void ADayOfAProgram_IsNamedInTheDiaryAfterItsProgram()
    {
        var id = ProgressionSessions.WorkoutId(ProgressionPrograms.PlankHold);

        id.Should().Be("progression-plank-hold");
        ProgressionSessions.ProgramIdOf(id).Should().Be("plank-hold");
        ProgressionSessions.ProgramIdOf("classic-circuit").Should().BeNull();
        ProgressionSessions.ProgramIdOf(null).Should().BeNull();
        WorkoutText.WorkoutName(id).Should().Be("Планка на час");
        WorkoutText.SessionName(new WorkoutSessionRecord { WorkoutId = id }).Should().Be("Планка на час");
        WorkoutText.WorkoutName("classic-circuit").Should().NotBe("classic-circuit");
    }

    // ---- The leaf of cards ---------------------------------------------------

    [Fact]
    public async Task TheLeaf_ShowsEveryProgram_AndWhereThePersonStands()
    {
        var leaf = Leaf();

        // Before anything is read the cards stand already.
        leaf.Cards.Select(card => card.Name).Should().Equal(
            "Відтискання", "Прес", "Присідання", "Планка на час",
            "Підтягування", "Відтискання на брусах", "Вис на час", "Підйом колін у висі");
        // They stand by what they need: the name of a kind is over its first card.
        leaf.Cards.Select(card => card.KindTitle).Should().Equal("Без інвентарю", "", "", "", "Турнік і бруси", "", "", "");
        leaf.Cards.Select(card => card.HasKindTitle).Should().Equal(true, false, false, false, true, false, false, false);
        leaf.Cards.Should().OnlyContain(card => !card.IsActive && card.NextText == "Починається з тесту" && card.Share == 0);
        leaf.Cards[0].GoalText.Should().Be("Ціль: 50 за один раз");

        await Tested(ProgressionPrograms.PushUps, 12); // ten reached, twenty next, level 12
        await leaf.LoadAsync(Today, exercise => exercise + ".png");

        var card = leaf.Cards[0];
        card.IsActive.Should().BeTrue();
        card.GoalText.Should().Be("Ціль: 20 за один раз", "the card's own name says the exercise");
        card.LevelText.Should().Be("Зараз: 12");
        card.Share.Should().BeApproximately(0.6, 1e-9);
        card.StepText.Should().Be("Сходинка 4 з 6");
        card.IsDue.Should().BeFalse("a day of rest follows the test");
        card.NextText.Should().Be("Наступний день: " + new CultureInfo("uk").DateTimeFormat.GetDayName(Today.AddDays(2).DayOfWeek));
        card.Picture.Should().Be("push-up.png");
        leaf.DueCount.Should().Be(0);

        _clock.Advance(TimeSpan.FromDays(2));
        await leaf.LoadAsync(Today);

        card.IsDue.Should().BeTrue();
        card.NextText.Should().Be("Наступний день: сьогодні");
        leaf.DueCount.Should().Be(1);
        leaf.HasDue.Should().BeTrue();
        leaf.Cards[1].IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task ACard_NamesTheEasierForm_AndKnowsNoStepBeforeTheFirstTest()
    {
        var leaf = Leaf();

        // Begun, the test not done: nobody knows the step yet, the card speaks of the program.
        await _progressions.StartAsync(ProgressionPrograms.Abs, Today);
        await leaf.LoadAsync(Today);

        var abs = leaf.Cards[1];
        abs.IsActive.Should().BeTrue();
        abs.GoalText.Should().Be("Ціль: 100 за один раз");
        abs.HasStepText.Should().BeFalse();
        abs.NextText.Should().Be("Починається з тесту");

        // A first test of next to none leads to the easier form: the card names it.
        await Tested(ProgressionPrograms.PushUps, 2);
        await leaf.LoadAsync(Today);

        var pushUps = leaf.Cards[0];
        pushUps.GoalText.Should().Be("Ціль: Відтискання з колін · 10 за один раз");
        pushUps.StepText.Should().Be("Сходинка 1 з 6");
        pushUps.HasLevelText.Should().BeFalse();
    }

    [Fact]
    public async Task ACard_LeadsToItsProgram_AndWithoutPlusToThePlusScreen()
    {
        var leaf = Leaf();

        await leaf.OpenCommand.ExecuteAsync(leaf.Cards[2]);

        _navigation.Verify(n => n.NavigateToAsync(
            WorkoutRoutes.Progression,
            It.Is<IDictionary<string, object>>(p => (string)p[WorkoutRoutes.ProgramParameter] == ProgressionPrograms.Squats)));
        _paywalls.Should().BeEmpty();

        _gate.SetupGet(g => g.IsPlusNeeded).Returns(true);
        leaf.ShowLocks();
        leaf.Cards.Should().OnlyContain(card => card.IsLocked);

        await leaf.OpenCommand.ExecuteAsync(leaf.Cards[0]);

        _paywalls.Should().Equal(PaywallReason.PlusNeeded);
        _navigation.Verify(n => n.NavigateToAsync(WorkoutRoutes.Progression, It.IsAny<IDictionary<string, object>>()), Times.Once);
    }

    // ---- The screen of a program ---------------------------------------------

    [Fact]
    public async Task AProgramOnTheBar_ShowsItsExercise_AndTheTestOfAHangHasItsOwnWords()
    {
        var pullUps = await Page(ProgressionPrograms.PullUps);

        pullUps.Title.Should().Be("Підтягування");
        pullUps.ExerciseId.Should().Be("pull-up");
        pullUps.GoalText.Should().Be("Ціль: 20 за один раз");
        pullUps.Steps.Should().HaveCount(6);

        var hang = await Page(ProgressionPrograms.DeadHang);

        hang.Title.Should().Be("Вис на час");
        hang.ExerciseId.Should().Be("dead-hang");
        hang.GoalText.Should().Be("Ціль: 2:00 без перерви");
        hang.DayText.Should().Be("Один підхід: висіть на прямих руках, скільки зможете, поки тримає хват.");

        // The plank is told what it was told before: a hold is known by what gives way first.
        (await Page(ProgressionPrograms.PlankHold)).DayText
            .Should().Be("Один підхід: тримайте планку, скільки зможете, поки тіло рівне.");
    }

    [Fact]
    public async Task AProgramNotBegun_ShowsItsLadder_AndStartsWithATest()
    {
        var page = await Page(ProgressionPrograms.PushUps);

        page.Title.Should().Be("Відтискання");
        page.About.Should().NotBeEmpty();
        page.ExerciseId.Should().Be("push-up");
        page.GoalText.Should().Be("Ціль: 50 за один раз", "no step is the person's before the test");
        page.IsActive.Should().BeFalse();
        page.HasDay.Should().BeTrue();
        page.DayTitle.Should().Be("Тест");
        page.DayText.Should().Be("Один підхід: скільки зможете за один раз. Рахуйте лише чисті повторення.");
        page.HasRestText.Should().BeFalse();
        page.HasRestAdvice.Should().BeFalse();
        page.StartText.Should().Be("Пройти тест");
        page.Steps.Should().HaveCount(6).And.OnlyContain(step => !step.IsReached && !step.IsCurrent);
        page.HasDays.Should().BeFalse();

        await page.StartCommand.ExecuteAsync(null);

        (await _progressions.GetStatusAsync(ProgressionPrograms.PushUps))!.IsActive.Should().BeTrue();
        page.IsActive.Should().BeTrue();
        _navigation.Verify(n => n.NavigateToAsync(
            WorkoutRoutes.ProgressionSession,
            It.Is<IDictionary<string, object>>(p => (string)p[WorkoutRoutes.ProgramParameter] == ProgressionPrograms.PushUps)));
    }

    [Fact]
    public async Task TheWarmUp_IsOfferedBeforeTheDay_AndTheAnswerIsTheOneOfEveryWorkout()
    {
        var page = await Page(ProgressionPrograms.Abs);

        page.IsWarmupOffered.Should().BeTrue();
        page.IsWarmupOn.Should().BeFalse("nobody asked for it yet");
        page.WarmupText.Should().Be("4 вправи · 1:20", "four moves of twenty seconds");

        await page.ToggleWarmupCommand.ExecuteAsync(null);

        page.IsWarmupOn.Should().BeTrue();
        (await _profiles.GetUserProfileAsync()).IsWorkoutWarmupEnabled
            .Should().BeTrue("it is the answer the list before a circuit shows too");

        // The screen reads the answer each time it is seen.
        (await Page(ProgressionPrograms.Squats)).IsWarmupOn.Should().BeTrue();

        await page.ToggleWarmupCommand.ExecuteAsync(null);

        page.IsWarmupOn.Should().BeFalse();
        (await _profiles.GetUserProfileAsync()).IsWorkoutWarmupEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task TheGoal_IsThePersons_AndChangingItLaysTheStepsAnew()
    {
        await Tested(ProgressionPrograms.PushUps, 25); // ten and twenty reached, thirty in hand
        var page = await Page(ProgressionPrograms.PushUps);

        page.GoalText.Should().Be("Ціль: 30 за один раз");
        page.ProgramGoalText.Should().Be("Ціль програми: 50 за один раз");

        // The dialog stands on the goal there is, and asks within the program's bounds.
        _dialogs.Setup(d => d.ShowNumberPromptAsync(
                "Відтискання", "Скільки разів за один раз — ваша ціль? Від 1 до 1000.",
                "Зберегти", "Скасувати", "50", 4))
            .ReturnsAsync("35");
        await page.ChangeGoalCommand.ExecuteAsync(null);

        page.ProgramGoalText.Should().Be("Ціль програми: 35 за один раз");
        page.GoalText.Should().Be("Ціль: 30 за один раз", "what was reached stays reached");
        page.LevelText.Should().Be("Зараз: 25");
        page.Steps.Select(step => step.Text).Should().Equal(
            "Відтискання з колін · 10 за один раз",
            "Відтискання з колін · 20 за один раз",
            "Відтискання · 10 за один раз",
            "Відтискання · 20 за один раз",
            "Відтискання · 30 за один раз",
            "Відтискання · 35 за один раз");
        page.Steps.Select(step => step.IsCurrent).Should().Equal(false, false, false, false, true, false);

        // A goal that is the step in hand: the line below has nothing to add.
        _dialogs.Setup(d => d.ShowNumberPromptAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>()))
            .ReturnsAsync(" 28 ");
        await page.ChangeGoalCommand.ExecuteAsync(null);

        page.GoalText.Should().Be("Ціль: 28 за один раз");
        page.HasProgramGoalText.Should().BeFalse();

        // What is not a number within the bounds is said and changes nothing; so does backing out.
        foreach (var typed in new[] { "багато", "0", "1001", "" })
        {
            _dialogs.Setup(d => d.ShowNumberPromptAsync(
                    It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>()))
                .ReturnsAsync(typed);
            await page.ChangeGoalCommand.ExecuteAsync(null);
        }

        _dialogs.Verify(
            d => d.ShowAlertAsync("Відтискання", "Ціль має бути числом від 1 до 1000.", It.IsAny<string>()),
            Times.Exactly(4));

        _dialogs.Setup(d => d.ShowNumberPromptAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>()))
            .ReturnsAsync((string?)null);
        await page.ChangeGoalCommand.ExecuteAsync(null);

        (await _progressions.GetStatusAsync(ProgressionPrograms.PushUps))!.Program.Goal.Should().Be(28);
        page.GoalText.Should().Be("Ціль: 28 за один раз");
    }

    [Fact]
    public async Task TheGoal_CanBeSetBeforeTheFirstTest_AndWithoutPlusLeadsToThePlusScreen()
    {
        var page = await Page(ProgressionPrograms.PlankHold);
        _dialogs.Setup(d => d.ShowNumberPromptAsync(
                "Планка на час", "Скільки секунд без перерви — ваша ціль? Від 5 до 3600; наприклад, 120 — це 2:00.",
                It.IsAny<string>(), It.IsAny<string>(), "300", It.IsAny<int>()))
            .ReturnsAsync("93");

        await page.ChangeGoalCommand.ExecuteAsync(null);

        page.GoalText.Should().Be("Ціль: 1:35 без перерви", "a hold is a whole number of five seconds");
        page.HasProgramGoalText.Should().BeFalse();
        page.Steps.Select(step => step.Text).Should().Equal("1:00 без перерви", "1:35 без перерви");
        page.IsActive.Should().BeTrue("a program not begun is begun with the goal");
        page.StartText.Should().Be("Пройти тест");

        // The card of the leaf says the same goal.
        var leaf = Leaf();
        await leaf.LoadAsync(Today);
        leaf.Cards[3].GoalText.Should().Be("Ціль: 1:35 без перерви");

        _gate.SetupGet(g => g.IsPlusNeeded).Returns(true);
        await page.ChangeGoalCommand.ExecuteAsync(null);

        _paywalls.Should().Equal(PaywallReason.PlusNeeded);
        _dialogs.Verify(
            d => d.ShowNumberPromptAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>()),
            Times.Once);
    }

    [Fact]
    public async Task AProgramBeingFollowed_ShowsTheNextDay_AndAdvisesTheRest()
    {
        await Tested(ProgressionPrograms.PushUps, 10);

        var page = await Page(ProgressionPrograms.PushUps);

        page.GoalText.Should().Be("Ціль: 20 за один раз");
        page.LevelText.Should().Be("Зараз: 10");
        page.Share.Should().BeApproximately(0.5, 1e-9);
        page.Steps.Select(step => step.IsReached).Should().Equal(true, true, true, false, false, false);
        page.Steps.Select(step => step.IsCurrent).Should().Equal(false, false, false, true, false, false);
        page.DayTitle.Should().Be("Тренування");
        page.DayText.Should().Be("5 підходів: 6 · 7 · 6 · 5 · 6+");
        page.RestText.Should().Be("Відпочинок між підходами: 60 с");
        page.RestAdvice.Should().StartWith("Сьогодні краще відпочити.");
        page.StartText.Should().Be("Почати тренування");
        var row = page.Days.Should().ContainSingle().Subject;
        row.Text.Should().Be("Тест: 10");
        row.IsTest.Should().BeTrue();
        row.IsStepReached.Should().BeTrue();

        // The advice is advice: the day can be begun all the same, and a run that is on is not begun twice.
        await page.StartCommand.ExecuteAsync(null);

        _db.GetCollection<ProgressionRun>(DatabaseConstants.ProgressionRunsCollection).Count().Should().Be(1);
        _navigation.Verify(n => n.NavigateToAsync(WorkoutRoutes.ProgressionSession, It.IsAny<IDictionary<string, object>>()), Times.Once);

        _clock.Advance(TimeSpan.FromDays(2));
        await page.LoadAsync();
        page.HasRestAdvice.Should().BeFalse();
    }

    [Fact]
    public async Task ATestThatComesAfterTwoDaysBelowThePlan_SaysWhy()
    {
        var status = await Tested(ProgressionPrograms.PushUps, 10);
        for (var i = 0; i < ProgressionPlanner.ShortfallsBeforeATest; i++)
        {
            _clock.Advance(TimeSpan.FromDays(2));
            var plan = ProgressionPlanner.Plan(status)!;
            var done = plan.Sets.Select(set => set.Open ? set.Planned - 1 : set.Planned).ToList();
            status = (await _progressions.RecordDayAsync(
                status.Run!.Id, plan, done, _clock.GetUtcNow(), _clock.GetUtcNow().AddMinutes(8))).Status;
        }

        var page = await Page(ProgressionPrograms.PushUps);

        page.DayTitle.Should().Be("Тест");
        page.DayText.Should().Be("Один підхід: скільки зможете за один раз. Рахуйте лише чисті повторення.");
        page.HasDayNote.Should().BeTrue();
        page.DayNote.Should().Be("Два дні поспіль вийшло менше, ніж у плані. Тест покаже, від чого рахувати підходи далі.");
        page.StartText.Should().Be("Пройти тест");

        // The test done, the note goes with it.
        var test = ProgressionPlanner.Plan(status)!;
        await _progressions.RecordDayAsync(status.Run!.Id, test, [9], _clock.GetUtcNow(), _clock.GetUtcNow().AddMinutes(2));
        await page.LoadAsync();

        page.DayTitle.Should().Be("Тренування");
        page.HasDayNote.Should().BeFalse();
    }

    [Fact]
    public async Task TheVeryFirstSession_BeginsAfterTheHealthNotice_AskedOnce()
    {
        var page = await Page(ProgressionPrograms.PullUps);

        await page.StartCommand.ExecuteAsync(null);

        _dialogs.Verify(d => d.ShowConfirmationAsync(
            AppResources.WorkoutDisclaimerTitle, AppResources.WorkoutDisclaimerText,
            AppResources.WorkoutDisclaimerAccept, AppResources.WorkoutDisclaimerCancel), Times.Once);
        (await _profiles.GetUserProfileAsync()).WorkoutDisclaimerAcceptedAt.Should().NotBeNull();
        _navigation.Verify(n => n.NavigateToAsync(WorkoutRoutes.ProgressionSession, It.IsAny<IDictionary<string, object>>()), Times.Once);

        // The second time nobody is asked, in this program or in another.
        await page.StartCommand.ExecuteAsync(null);
        await (await Page(ProgressionPrograms.Squats)).StartCommand.ExecuteAsync(null);
        _dialogs.Verify(d => d.ShowConfirmationAsync(
            AppResources.WorkoutDisclaimerTitle, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Once);
    }

    [Fact]
    public async Task TheHealthNoticeDeclined_BeginsNoProgram()
    {
        _dialogs.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(false);
        var page = await Page(ProgressionPrograms.PullUps);

        await page.StartCommand.ExecuteAsync(null);

        (await _profiles.GetUserProfileAsync()).WorkoutDisclaimerAcceptedAt.Should().BeNull();
        (await _progressions.GetStatusAsync(ProgressionPrograms.PullUps))!.Run.Should().BeNull("declining leaves nothing begun");
        page.IsActive.Should().BeFalse();
        _navigation.Verify(n => n.NavigateToAsync(It.IsAny<string>(), It.IsAny<IDictionary<string, object>>()), Times.Never);
    }

    [Fact]
    public async Task LeavingAndBeginningAnew_AskFirst()
    {
        await Tested(ProgressionPrograms.Abs, 25);
        var page = await Page(ProgressionPrograms.Abs);

        _dialogs.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(false);
        await page.LeaveCommand.ExecuteAsync(null);
        await page.RestartCommand.ExecuteAsync(null);
        page.IsActive.Should().BeTrue("the person said no twice");
        page.HasDays.Should().BeTrue();

        _dialogs.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(true);
        await page.RestartCommand.ExecuteAsync(null);

        page.IsActive.Should().BeTrue();
        page.HasDays.Should().BeFalse("a new run begins with nothing done");
        page.DayTitle.Should().Be("Тест");

        await page.LeaveCommand.ExecuteAsync(null);

        page.IsActive.Should().BeFalse();
        page.StartText.Should().Be("Пройти тест");
        (await _progressions.GetStatusAsync(ProgressionPrograms.Abs))!.Run!.StoppedOn.Should().Be(Today);
    }

    [Fact]
    public async Task WithoutPlus_OrInAReadOnlyDiary_NothingIsBegun()
    {
        _gate.SetupGet(g => g.IsPlusNeeded).Returns(true);
        var page = await Page(ProgressionPrograms.Squats);

        page.IsLocked.Should().BeTrue();
        page.StartText.Should().Be(AppResources.WorkoutOpenWithPlus);
        await page.StartCommand.ExecuteAsync(null);
        _paywalls.Should().Equal(PaywallReason.PlusNeeded);

        _gate.SetupGet(g => g.IsPlusNeeded).Returns(false);
        _access.SetupGet(a => a.CanWrite).Returns(false);
        await page.StartCommand.ExecuteAsync(null);
        _paywalls.Should().Equal(PaywallReason.PlusNeeded, PaywallReason.WriteBlocked);

        (await _progressions.GetStatusAsync(ProgressionPrograms.Squats))!.Run.Should().BeNull();
        _navigation.Verify(n => n.NavigateToAsync(It.IsAny<string>(), It.IsAny<IDictionary<string, object>>()), Times.Never);
    }

    [Fact]
    public async Task AProgramClimbedToTheTop_SaysSo_AndOffersToStartOver()
    {
        await Tested(ProgressionPrograms.Squats, 110);

        var page = await Page(ProgressionPrograms.Squats);

        page.IsCompleted.Should().BeTrue();
        page.HasDay.Should().BeFalse();
        page.Share.Should().Be(1);
        page.CompletedText.Should().StartWith("Пройдено ");
        page.Steps.Should().OnlyContain(step => step.IsReached);
        page.StartText.Should().Be("Почати заново");
    }

    // ---- A day, set by set ---------------------------------------------------

    [Fact]
    public async Task ADay_BeginsWithTheWarmUp_WhenThePersonAskedForOne()
    {
        await WarmUpOn();
        await Tested(ProgressionPrograms.PushUps, 10); // the day asks for 6, 7, 6, 5 and at least 6
        _clock.Advance(TimeSpan.FromDays(2));

        var day = await Day(ProgressionPrograms.PushUps);

        // A few seconds to get ready, with the first move already shown.
        day.IsWarmup.Should().BeTrue();
        day.IsClockShown.Should().BeTrue();
        day.IsWorking.Should().BeFalse();
        day.IsButtonShown.Should().BeFalse("the warm-up has its own way past");
        day.StageText.Should().Be("Приготуйтесь");
        day.ExerciseId.Should().Be("march-arm-swings");
        day.ClockText.Should().Be("5");
        day.IsFigurePlaying.Should().BeTrue();

        Pass(2.5);
        _cues.Played.Should().Equal(WorkoutSignal.EndingSoon);
        Pass(2.5);

        day.StageText.Should().Be("Розминка · 1 із 4");
        day.IsWorking.Should().BeTrue();
        day.ExerciseName.Should().Be(WorkoutText.ExerciseName("march-arm-swings"));
        day.ClockText.Should().Be("20");
        day.IsNextShown.Should().BeTrue();
        day.NextText.Should().Be("Далі: " + WorkoutText.ExerciseName("shoulder-circles"));
        _cues.Played.Should().Equal(WorkoutSignal.EndingSoon, WorkoutSignal.ExerciseStart);

        Pass(10);
        day.ClockText.Should().Be("10");
        day.Progress.Should().BeApproximately(0.5, 1e-9);

        // The moves follow one another by the clock, twenty seconds each.
        Pass(10);
        day.ExerciseId.Should().Be("shoulder-circles");
        Pass(20);
        day.ExerciseId.Should().Be("big-arm-circles");
        Pass(20);
        day.StageText.Should().Be("Розминка · 4 із 4");
        day.ExerciseId.Should().Be("torso-twists");
        day.NextText.Should().Be("Далі: Відтискання");

        // After the last one the day is what it is without a warm-up.
        Pass(20);
        day.IsWarmup.Should().BeFalse();
        day.IsSet.Should().BeTrue();
        day.IsNextShown.Should().BeFalse();
        day.StageText.Should().Be("Підхід 1 із 5");
        day.ExerciseId.Should().Be("push-up");
        day.ExerciseName.Should().Be("Відтискання");
        day.AmountText.Should().Be("6");
        day.ButtonText.Should().Be("Готово");
    }

    [Fact]
    public async Task TheWarmUp_CanBePassedBy_AndLeavingInItWritesNothing()
    {
        await WarmUpOn();
        await Tested(ProgressionPrograms.PushUps, 10);
        _clock.Advance(TimeSpan.FromDays(2));

        var day = await Day(ProgressionPrograms.PushUps);
        Pass(5);
        day.IsWorking.Should().BeTrue();

        day.SkipWarmupCommand.Execute(null);

        day.IsSet.Should().BeTrue();
        day.StageText.Should().Be("Підхід 1 із 5");
        day.ExerciseId.Should().Be("push-up");

        // The cross in the warm-up: nothing is done yet, so nothing is asked and nothing written.
        var other = await Day(ProgressionPrograms.PushUps);
        other.IsWarmup.Should().BeTrue();
        await other.CloseCommand.ExecuteAsync(null);

        _dialogs.Verify(
            d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()),
            Times.Never);
        _navigation.Verify(n => n.NavigateBackAsync(), Times.Once);
        (await _progressions.GetStatusAsync(ProgressionPrograms.PushUps))!.Days.Should().ContainSingle("the test alone");
    }

    [Fact]
    public void EveryProgram_HasAWarmUpOfItsOwn_OfMovesTheFigureShows()
    {
        foreach (var program in ProgressionPrograms.All)
        {
            program.Warmup.Should().NotBeEmpty($"{program.Id} offers a warm-up");
            program.Warmup.Should().OnlyHaveUniqueItems();

            foreach (var id in program.Warmup)
            {
                var move = _catalog.FindExercise(id);
                move.Should().NotBeNull($"{program.Id} warms up with '{id}', which the catalogue does not have");
                move!.Animated.Should().BeTrue($"a figure that stands still reads as broken ({id})");

                // A day of a program runs the warm-up by its own clock and does not change sides
                // halfway, as the session of a circuit does: a move held on each side needs that
                // written first.
                move.Sides.Should().NotBe(ExerciseSides.Each, $"'{id}' is held on each side");
            }
        }

        // Its own, not one for all (the owner, 2026-12-20: not arm circles before squats).
        ProgressionPrograms.All.Select(program => string.Join(' ', program.Warmup)).Should().OnlyHaveUniqueItems();
        ProgressionPrograms.Find(ProgressionPrograms.Squats)!.Warmup
            .Should().NotContain(["arm-circles", "big-arm-circles", "shoulder-circles", "march-arm-swings"]);
        ProgressionProgram.WarmupMoveSeconds.Should().Be(20);
    }

    [Fact]
    public async Task ATrainingDay_GoesSetBySet_WithRestsBetween_AndIsWrittenWithItsWorkout()
    {
        await Tested(ProgressionPrograms.PushUps, 10); // the day asks for 6, 7, 6, 5 and at least 6
        _clock.Advance(TimeSpan.FromDays(2));

        var day = await Day(ProgressionPrograms.PushUps);

        _screen.Verify(s => s.KeepAwake(true), Times.Once);
        _timer.Interval.Should().Be(ProgressionSessionViewModel.TickInterval);
        day.Title.Should().Be("Відтискання");
        day.ExerciseId.Should().Be("push-up");
        day.IsSet.Should().BeTrue();
        day.StageText.Should().Be("Підхід 1 із 5");
        day.AmountText.Should().Be("6");
        day.HasHintText.Should().BeFalse();
        day.ButtonText.Should().Be("Готово");
        day.IsFigurePlaying.Should().BeTrue();

        await day.PrimaryCommand.ExecuteAsync(null);

        day.IsRest.Should().BeTrue();
        day.IsClockShown.Should().BeTrue();
        day.IsFigurePlaying.Should().BeFalse();
        day.StageText.Should().Be("Відпочинок");
        day.NextText.Should().Be("Далі: 7");
        day.ClockText.Should().Be("60");
        _cues.Played.Should().Equal(WorkoutSignal.Rest);

        Pass(30);
        day.ClockText.Should().Be("30");
        day.Progress.Should().BeApproximately(0.5, 1e-9);

        Pass(27.5);
        _cues.Played.Should().Equal(WorkoutSignal.Rest, WorkoutSignal.EndingSoon);

        // The rest runs out by itself, by the wall clock: a screen that slept wakes at the next set.
        Pass(40);
        day.IsSet.Should().BeTrue();
        day.StageText.Should().Be("Підхід 2 із 5");
        day.AmountText.Should().Be("7");
        _cues.Played.Should().Equal(WorkoutSignal.Rest, WorkoutSignal.EndingSoon, WorkoutSignal.ExerciseStart);

        // The other rests are skipped by hand.
        for (var set = 2; set <= 4; set++)
        {
            await day.PrimaryCommand.ExecuteAsync(null);
            day.IsRest.Should().BeTrue();
            day.SkipRestCommand.Execute(null);
            day.StageText.Should().Be($"Підхід {set + 1} із 5");
        }

        // The last set is open: "Done" asks how many it was.
        day.AmountText.Should().Be("6+");
        day.HintText.Should().Be("Скільки зможете, не менше 6");
        await day.PrimaryCommand.ExecuteAsync(null);

        day.IsEnter.Should().BeTrue();
        day.IsFigurePlaying.Should().BeFalse("the set is over");
        day.Entered.Should().Be(6);
        day.IncreaseCommand.Execute(null);
        day.IncreaseCommand.Execute(null);
        day.IncreaseCommand.Execute(null);
        day.DecreaseCommand.Execute(null);
        day.EnteredText.Should().Be("8");

        // What is typed stays as typed, and is read as the number it begins with.
        day.EnteredText = "";
        day.EnteredText.Should().BeEmpty("a field rewritten under the fingers misplaces the next digit");
        day.Entered.Should().Be(0);
        day.DecreaseCommand.Execute(null);
        day.EnteredText.Should().Be("0", "never below nothing");
        day.EnteredText = "12.5";
        day.Entered.Should().Be(12);
        day.EnteredText = "010";
        day.EnteredText.Should().Be("010");
        day.Entered.Should().Be(10);

        _clock.Advance(TimeSpan.FromMinutes(1));
        await day.SaveEnteredCommand.ExecuteAsync(null);
        await day.Closed;

        // The day is in the diary, with every set...
        var status = (await _progressions.GetStatusAsync(ProgressionPrograms.PushUps))!;
        var written = status.Days[^1];
        written.Kind.Should().Be(ProgressionDayKind.Training);
        written.Sets.Select(set => set.Done).Should().Equal(6, 7, 6, 5, 10);
        status.Level.Should().Be(12, "four over the least of six: two more");

        // ...and so is the workout it is: the streak, the habit and Health read that row.
        var session = (await _workouts.GetSessionsAsync()).Should().ContainSingle().Subject;
        session.Id.Should().Be(written.SessionId!.Value);
        session.WorkoutId.Should().Be("progression-push-ups");
        session.Date.Should().Be(Today);
        session.ExercisesPlanned.Should().Be(5);
        session.ExercisesDone.Should().Be(5);
        session.Outcome.Should().Be(WorkoutOutcome.Completed);
        session.Counts.Should().BeTrue();
        session.ActiveSeconds.Should().BeGreaterThan(150);
        WorkoutText.SessionName(session).Should().Be("Відтискання");
        _habit.Verify(h => h.MarkAsync(It.Is<WorkoutSessionRecord>(r => r.Id == session.Id)), Times.Once);

        _screen.Verify(s => s.KeepAwake(false), Times.Once);
        _timer.IsRunning.Should().BeFalse();
        _cues.Played[^1].Should().Be(WorkoutSignal.Finish);
        _cues.Released.Should().Be(1);

        // The summary gets both: the workout, and what the day gave.
        var given = SummaryParameters()!;
        ((WorkoutSessionRecord)given[WorkoutRoutes.SessionParameter]).Id.Should().Be(session.Id);
        ((ProgressionDayResult)given[WorkoutRoutes.ProgressionParameter]).Day!.Id.Should().Be(written.Id);
    }

    [Fact]
    public async Task ATest_IsOneOpenSet_WithNothingToAimAtTheFirstTime()
    {
        await _progressions.StartAsync(ProgressionPrograms.Abs, Today);

        var day = await Day(ProgressionPrograms.Abs);

        day.StageText.Should().Be("Тест");
        day.HasAmountText.Should().BeFalse();
        day.HintText.Should().Be("Скільки зможете");

        await day.PrimaryCommand.ExecuteAsync(null);
        day.Entered.Should().Be(0);
        day.EnteredText = "23";
        await day.SaveEnteredCommand.ExecuteAsync(null);
        await day.Closed;

        var status = (await _progressions.GetStatusAsync(ProgressionPrograms.Abs))!;
        status.Days.Single().Kind.Should().Be(ProgressionDayKind.Test);
        status.Level.Should().Be(23);
        status.StepIndex.Should().Be(1, "twenty is reached");
        (await _workouts.GetSessionsAsync()).Single().Counts.Should().BeTrue();
        _cues.Played.Should().Equal(WorkoutSignal.Finish);
    }

    [Fact]
    public async Task AHold_IsKeptByTheClock_CountedDownWhenSet_AndUpWhenOpen()
    {
        await Tested(ProgressionPrograms.PlankHold, 40); // level 40: 20, 25, 20, 20 and at least 25 seconds
        _clock.Advance(TimeSpan.FromDays(2));

        var day = await Day(ProgressionPrograms.PlankHold);

        day.AmountText.Should().Be("0:20");
        day.ButtonText.Should().Be("Почати");

        await day.PrimaryCommand.ExecuteAsync(null);
        day.IsGetReady.Should().BeTrue();
        day.StageText.Should().Be(AppResources.WorkoutSessionGetReady);
        day.ClockText.Should().Be("5");
        day.ButtonText.Should().Be("Стоп");

        Pass(5);
        day.IsHold.Should().BeTrue();
        day.StageText.Should().Be("Підхід 1 із 5");
        day.ClockText.Should().Be("0:20");

        Pass(12);
        day.ClockText.Should().Be("0:08");

        // The hold ends by itself, held in full, and the rest begins.
        Pass(8);
        day.IsRest.Should().BeTrue();

        // The second one is let go early: what was held is what counts.
        day.SkipRestCommand.Execute(null);
        await day.PrimaryCommand.ExecuteAsync(null);
        Pass(5);
        Pass(11.4);
        await day.PrimaryCommand.ExecuteAsync(null);
        day.IsRest.Should().BeTrue();

        // "Stop" during the "get ready" holds nothing and returns to the set.
        day.SkipRestCommand.Execute(null);
        await day.PrimaryCommand.ExecuteAsync(null);
        await day.PrimaryCommand.ExecuteAsync(null);
        day.IsSet.Should().BeTrue();
        day.StageText.Should().Be("Підхід 3 із 5");

        foreach (var _ in new[] { 3, 4 })
        {
            await day.PrimaryCommand.ExecuteAsync(null);
            Pass(5);
            Pass(20);
            day.IsRest.Should().BeTrue();
            day.SkipRestCommand.Execute(null);
        }

        // The open hold counts up until "Stop"; nobody types a number.
        day.AmountText.Should().Be("0:25+");
        await day.PrimaryCommand.ExecuteAsync(null);
        Pass(5);
        day.IsHold.Should().BeTrue();
        day.ClockText.Should().Be("0:00");
        Pass(31.7);
        day.ClockText.Should().Be("0:31");
        day.Progress.Should().Be(1, "the least asked for is behind");
        Pass(60);
        day.IsHold.Should().BeTrue("an open hold does not end by itself");

        await day.PrimaryCommand.ExecuteAsync(null);
        await day.Closed;

        var written = (await _progressions.GetStatusAsync(ProgressionPrograms.PlankHold))!.Days[^1];
        written.Sets.Select(set => set.Done).Should().Equal(20, 11, 20, 20, 91);
    }

    [Fact]
    public async Task TheCross_AsksOnceSomethingWasDone_AndKeepsTheSetsOfADayLeftEarly()
    {
        await Tested(ProgressionPrograms.Squats, 30);
        _clock.Advance(TimeSpan.FromDays(2));
        var day = await Day(ProgressionPrograms.Squats);

        await day.PrimaryCommand.ExecuteAsync(null);
        day.SkipRestCommand.Execute(null);
        await day.PrimaryCommand.ExecuteAsync(null);

        _dialogs.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(false);
        await day.CloseCommand.ExecuteAsync(null);
        day.IsRest.Should().BeTrue("the person chose to go on");

        _dialogs.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(true);
        await day.CloseCommand.ExecuteAsync(null);
        await day.Closed;

        var status = (await _progressions.GetStatusAsync(ProgressionPrograms.Squats))!;
        status.Days[^1].Sets.Should().HaveCount(2);
        status.Level.Should().Be(30, "a day left before its last set moves nothing");

        // Two sets of five are fewer than half: the workout is kept and does not count.
        var session = (await _workouts.GetSessionsAsync()).Single();
        session.Outcome.Should().Be(WorkoutOutcome.EndedEarly);
        session.Counts.Should().BeFalse();
        _cues.Played.Should().NotContain(WorkoutSignal.Finish);
        SummaryParameters().Should().NotBeNull();
    }

    [Fact]
    public async Task TheCross_WithNothingDone_LeavesAndWritesNothing()
    {
        await _progressions.StartAsync(ProgressionPrograms.Squats, Today);
        var day = await Day(ProgressionPrograms.Squats);

        await day.CloseCommand.ExecuteAsync(null);
        await day.Closed;

        _dialogs.Verify(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        (await _progressions.GetStatusAsync(ProgressionPrograms.Squats))!.Days.Should().BeEmpty();
        (await _workouts.GetSessionsAsync()).Should().BeEmpty();
        _navigation.Verify(n => n.NavigateBackAsync(), Times.Once);
        SummaryParameters().Should().BeNull();
        _screen.Verify(s => s.KeepAwake(false), Times.Once);
    }

    [Fact]
    public async Task ADayOfAProgramThatIsNotOn_OpensNothing()
    {
        var day = await Day(ProgressionPrograms.Abs);

        await day.Closed;
        day.Phase.Should().Be(SetSessionPhase.Loading);
        _navigation.Verify(n => n.NavigateBackAsync(), Times.Once);
        _screen.Verify(s => s.KeepAwake(It.IsAny<bool>()), Times.Never);
        _timer.IsRunning.Should().BeFalse();
    }

    [Fact]
    public async Task WithSignalsOff_TheDayIsSilent()
    {
        var profile = await _profiles.GetUserProfileAsync();
        profile.IsWorkoutSoundsEnabled = false;
        await _profiles.SaveUserProfileAsync(profile);
        await Tested(ProgressionPrograms.Abs, 30);
        _clock.Advance(TimeSpan.FromDays(2));

        var day = await Day(ProgressionPrograms.Abs);
        await day.PrimaryCommand.ExecuteAsync(null);
        Pass(100);

        day.IsSet.Should().BeTrue();
        _cues.Played.Should().BeEmpty();
        _cues.Prepared.Should().Be(0);
    }

    // ---- What the summary says of such a day -----------------------------------

    private WorkoutSummaryViewModel Summary(ProgressionDayResult result)
    {
        var program = result.Status.Program;
        var plan = new ProgressionDayPlan
        {
            Kind = result.Day!.Kind,
            StepIndex = result.Day.StepIndex,
            ExerciseId = result.Day.ExerciseId,
            Target = program.Steps[result.Day.StepIndex].Target,
            Sets = result.Day.Sets.Select(set => new ProgressionSetPlan { Planned = set.Planned, Open = set.Open }).ToList()
        };

        return new WorkoutSummaryViewModel(
            _workouts, _profiles, new Mock<IDiaryService>().Object, new Mock<IMoodIconSetService>().Object,
            _navigation.Object, _clock)
        {
            // Whichever the navigation hands over first, the block reads the same.
            Progression = result,
            Session = ProgressionSessions.RecordOf(program, plan, result.Day)
        };
    }

    private async Task<ProgressionDayResult> Done(ProgressionStatus status, int open)
    {
        var plan = ProgressionPlanner.Plan(status)!;
        var done = plan.Sets.Select(set => set.Open ? open : set.Planned).ToList();
        return await _progressions.RecordDayAsync(status.Run!.Id, plan, done, _clock.GetUtcNow(), _clock.GetUtcNow().AddMinutes(6));
    }

    [Fact]
    public async Task TheSummary_SaysWhatATrainingDayGave()
    {
        var tested = await Tested(ProgressionPrograms.PushUps, 10);
        _clock.Advance(TimeSpan.FromDays(2));

        var summary = Summary(await Done(tested, 9));

        summary.Title.Should().Be("Відтискання");
        summary.HasProgression.Should().BeTrue();
        summary.ProgressionTitle.Should().Be("6 · 7 · 6 · 5 · 9");
        summary.ProgressionDetail.Should().Be("За один раз: 10 → 12");
        summary.ProgressionNext.Should().Be("Наступний день: " + new CultureInfo("uk").DateTimeFormat.GetDayName(Today.AddDays(2).DayOfWeek));
        summary.IsProgressionStepReached.Should().BeFalse();
        summary.ExercisesText.Should().Be("33", "everything done in the day");
        summary.DurationText.Should().Be("6:00");
    }

    [Fact]
    public async Task TheSummary_SaysWhenAStepIsReached_AndWhenTheProgramIsDone()
    {
        var begun = await _progressions.StartAsync(ProgressionPrograms.Squats, Today);

        var reached = Summary(await Done(begun, 45));

        reached.IsProgressionStepReached.Should().BeTrue();
        reached.ProgressionTitle.Should().Be("Сходинку взято: 40 за один раз");
        reached.ProgressionDetail.Should().Be("Тест: 45", "the line above names the step, not what the test gave");
        reached.HasProgressionNext.Should().BeTrue();
        reached.ExercisesText.Should().Be("45");

        var again = await _progressions.StartAsync(ProgressionPrograms.Squats, Today);
        var top = Summary(await Done(again, 100));

        top.ProgressionTitle.Should().Be("Програму пройдено. Вітаємо!");
        top.IsProgressionStepReached.Should().BeTrue();
        top.HasProgressionNext.Should().BeFalse();
    }

    [Fact]
    public async Task TheSummary_SendsToTheEasierForm_AfterAFirstTestOfNextToNone()
    {
        var begun = await _progressions.StartAsync(ProgressionPrograms.PushUps, Today);

        var summary = Summary(await Done(begun, 1));

        summary.ProgressionTitle.Should().Be("Тест: 1");
        summary.ProgressionDetail.Should().Be("Почнемо з легшої форми: Відтискання з колін. Тест із неї можна пройти вже зараз.");
        summary.ProgressionNext.Should().Be("Наступний день: сьогодні");
    }

    [Fact]
    public async Task AFirstTestOfTwoPullUps_IsKept_AndTheSummarySendsUnderTheBars()
    {
        await _progressions.StartAsync(ProgressionPrograms.PullUps, Today);
        var day = await Day(ProgressionPrograms.PullUps);

        await day.PrimaryCommand.ExecuteAsync(null);
        day.IncreaseCommand.Execute(null);
        day.IncreaseCommand.Execute(null);
        await day.SaveEnteredCommand.ExecuteAsync(null);
        await day.Closed;

        var status = (await _progressions.GetStatusAsync(ProgressionPrograms.PullUps))!;
        status.Days.Single().Sets.Single().Done.Should().Be(2);
        status.StepIndex.Should().Be(0, "two pull-ups are next to none: the rows under the bars come first");
        (await _workouts.GetSessionsAsync()).Single().Counts.Should().BeTrue();

        var given = SummaryParameters();
        given.Should().NotBeNull("a day that was done ends with its summary, not with a silent step back");
        var summary = Summary((ProgressionDayResult)given![WorkoutRoutes.ProgressionParameter]);
        summary.ProgressionTitle.Should().Be("Тест: 2");
        summary.ProgressionDetail.Should().Be("Почнемо з легшої форми: Горизонтальні підтягування. Тест із неї можна пройти вже зараз.");
    }

    [Fact]
    public void TheSummary_OfACircuit_HasNoSuchBlock()
    {
        var summary = new WorkoutSummaryViewModel(
            _workouts, _profiles, new Mock<IDiaryService>().Object, new Mock<IMoodIconSetService>().Object,
            _navigation.Object, _clock)
        {
            Session = new WorkoutSessionRecord { WorkoutId = "classic-circuit", ExercisesPlanned = 12, ExercisesDone = 12 }
        };

        summary.HasProgression.Should().BeFalse();
        summary.ExercisesText.Should().Be("12 з 12");
    }

    [Fact]
    public async Task HowADayOfAProgramFelt_SaysNothingAboutThePaceOfTheCircuits()
    {
        // Two days of a program rated "easy" in a row: no offer to raise the level of the circuits.
        var tested = await Tested(ProgressionPrograms.Abs, 30);
        foreach (var offset in new[] { 0, 2 })
        {
            var day = tested.Days[0];
            var session = ProgressionSessions.RecordOf(
                tested.Program,
                new ProgressionDayPlan { Kind = day.Kind, StepIndex = 0, ExerciseId = day.ExerciseId, Target = 20, Sets = [new() { Planned = 0, Open = true }] },
                day);
            session.Date = Today.AddDays(offset);
            session.Rating = WorkoutRating.Easy;
            await _workouts.SaveSessionAsync(session);
        }

        (await _workouts.GetOverviewAsync(Today.AddDays(2))).LevelAdvice.Should().Be(WorkoutLevelAdvice.None);
    }

    // ---- Doubles -------------------------------------------------------------

    /// <summary>A timer that fires only when the test says so.</summary>
    private sealed class HandTimer : IUiTimer
    {
        private Action? _tick;

        public TimeSpan Interval { get; private set; }

        public bool IsRunning => _tick is not null;

        public IDisposable Start(TimeSpan interval, Action tick)
        {
            Interval = interval;
            _tick = tick;
            return new Handle(this);
        }

        public void Tick() => _tick?.Invoke();

        private sealed class Handle(HandTimer timer) : IDisposable
        {
            public void Dispose() => timer._tick = null;
        }
    }

    /// <summary>A sound that writes down the signals it was asked for.</summary>
    private sealed class PlayedSignals : IWorkoutCuePlayer
    {
        public List<WorkoutSignal> Played { get; } = [];

        public int Prepared { get; private set; }

        public int Released { get; private set; }

        public Task PrepareAsync(IReadOnlyCollection<string> lines)
        {
            Prepared++;
            return Task.CompletedTask;
        }

        public void Play(WorkoutSignal signal) => Played.Add(signal);

        public void Say(IReadOnlyList<string> lines)
        {
        }

        public void Interrupt()
        {
        }

        public void Release() => Released++;
    }
}
