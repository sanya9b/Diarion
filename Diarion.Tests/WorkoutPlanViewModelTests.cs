using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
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
/// The page of the training plan (spec 22, phase D): choosing a plan and the days of the week,
/// beginning it, looking at where it stands, leaving it. The diary behind it is real and in
/// memory; "now" is Monday the 7th of December 2026.
/// </summary>
public class WorkoutPlanViewModelTests : IDisposable
{
    private static readonly WorkoutCatalog Catalog = WorkoutCatalog.LoadEmbedded();
    private static readonly DateTime Now = new(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Today = new(2026, 12, 7);

    private readonly CultureInfo? _previousCulture = AppResources.Culture;
    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly WorkoutService _workouts;
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly Mock<IAccessGuard> _access = new();
    private readonly Mock<INavigationService> _navigation = new();
    private readonly Mock<IDialogService> _dialogs = new();
    private readonly Mock<IWorkoutReminderService> _reminders = new();

    public WorkoutPlanViewModelTests()
    {
        AppResources.Culture = new CultureInfo("uk");
        _workouts = new WorkoutService(_db, Catalog, new ProfileService(_db));
        _access.SetupGet(a => a.CanWrite).Returns(true);
        _navigation.Setup(n => n.NavigateBackAsync()).Returns(Task.CompletedTask);
        _reminders.Setup(r => r.RefreshAsync()).Returns(Task.CompletedTask);
    }

    public void Dispose()
    {
        AppResources.Culture = _previousCulture;
        _db.Dispose();
    }

    private WorkoutPlanViewModel Page() =>
        new(Catalog, _workouts, _access.Object, WorkoutGuards.Open(), _navigation.Object, _dialogs.Object, _clock,
            _reminders.Object);

    private async Task<WorkoutPlanViewModel> Loaded()
    {
        var page = Page();
        await page.LoadAsync();
        return page;
    }

    private static WorkoutPlanWeekday Day(WorkoutPlanViewModel page, DayOfWeek day) => page.Weekdays.Single(d => d.Day == day);

    private static string[] Names(WorkoutPlanDefinition plan, int week, int days) =>
        plan.Weeks[week].Days.Take(days).Select(d => WorkoutText.WorkoutName(d.Workout)).ToArray();

    private void TheQuestionIsAnsweredWith(bool agreed) =>
        _dialogs.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(agreed);

    /// <summary>A session that does a day of the plan being followed, on <paramref name="day"/>.</summary>
    private async Task Do(int dayIndex, DateTime day)
    {
        var plan = (await _workouts.GetActivePlanAsync())!;
        var start = new DateTimeOffset(day.AddHours(9), TimeSpan.Zero);
        await _workouts.RecordSessionAsync(
            new WorkoutSessionResult
            {
                WorkoutId = WorkoutPlanStatus.DayAt(plan.Plan!, dayIndex, plan.DaysPerWeek)!.Workout,
                Level = WorkoutLevel.Beginner,
                StartedAt = start,
                EndedAt = start.AddSeconds(400),
                Completed = true,
                EndedEarly = false,
                PlannedSeconds = 400,
                ActiveSeconds = 400,
                ExercisesDone = 9,
                ExercisesPlanned = 9
            },
            new WorkoutSessionContext { PlanRunId = plan.Run.Id, PlanDayIndex = dayIndex });
    }

    // ---- Choosing -----------------------------------------------------------------------------

    [Fact]
    public async Task ThePage_OffersAMonthTwoAndThree_TheMonthInHand_OnThreeDaysAWeek()
    {
        var page = await Loaded();
        var month = Catalog.FindPlan("month")!;

        page.IsChoosing.Should().BeTrue();
        page.IsFollowing.Should().BeFalse();
        page.Plans.Select(p => p.Name).Should().Equal("Місяць", "Два місяці", "Три місяці");
        page.Plans.Single(p => p.IsSelected).Plan.Should().Be(month);
        page.PlanName.Should().Be("Місяць");

        page.Weekdays.Should().HaveCount(7);
        page.Weekdays[0].Day.Should().Be(DayOfWeek.Monday, "the week of a Ukrainian calendar begins on Monday");
        page.Weekdays.Where(d => d.IsSelected).Select(d => d.Day)
            .Should().Equal(DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday);
        page.DaysText.Should().Be(string.Join(", ", page.Weekdays.Where(d => d.IsSelected).Select(d => d.Name)));

        page.SummaryText.Should().Be("Тижнів: 4 · тренувань: 12");
        page.Weeks.Select(w => w.Title).Should().Equal("Тиждень 1", "Тиждень 2", "Тиждень 3", "Тиждень 4");
        page.Weeks[0].Days.Select(d => d.Name).Should().Equal(Names(month, 0, 3));
        page.Weeks.SelectMany(w => w.Days).Should().OnlyContain(d => d.IsAhead);
        page.CanStart.Should().BeTrue();
        page.ProgressText.Should().BeEmpty();
    }

    [Fact]
    public async Task ThePage_OffersWhatAPlanMayBeFor_TheGeneralOneInHand_WithALineOnWhatItHolds()
    {
        var page = await Loaded();

        page.Goals.Select(g => g.Name).Should().Equal("Загальний", "Спалювання жиру", "Прес", "Пружні сідниці");
        page.Goals.Select(g => g.Goal).Should().Equal(
            WorkoutPlanGoal.General, WorkoutPlanGoal.FatBurn, WorkoutPlanGoal.Abs, WorkoutPlanGoal.Glutes);
        page.Goals.Single(g => g.IsSelected).Goal.Should().Be(WorkoutPlanGoal.General);
        page.GoalAbout.Should().Be("Програми на все тіло, кор і ноги по черзі. Пізніші тижні складніші");
        page.PlanId.Should().Be("month");
    }

    [Fact]
    public async Task AnotherGoal_ShowsTheLengthsItComesIn_AndItsOwnWeeks()
    {
        var page = await Loaded();
        var abs = Catalog.FindPlan("abs-month")!;

        page.SelectGoalCommand.Execute(page.Goals.Single(g => g.Goal == WorkoutPlanGoal.Abs));

        page.Goals.Where(g => g.IsSelected).Select(g => g.Goal).Should().Equal(WorkoutPlanGoal.Abs);
        page.GoalAbout.Should().StartWith("Більше програм для преса й кора");
        page.Plans.Select(p => p.Name).Should().Equal("Місяць", "Два місяці", "Три місяці");
        page.Plans.Single(p => p.IsSelected).Plan.Should().Be(abs);
        page.PlanId.Should().Be("abs-month");
        page.PlanName.Should().Be("Прес", "a plan with a goal goes by the goal's name");
        page.SummaryText.Should().Be("Тижнів: 4 · тренувань: 12");
        page.Weeks.Should().HaveCount(4);
        page.Weeks[0].Days.Select(d => d.Name).Should().Equal(Names(abs, 0, 3));
        page.Weeks[0].Days.Select(d => d.Name).Should().Contain("Прес на підлозі");
        page.CanStart.Should().BeTrue();
    }

    [Fact]
    public async Task AnotherGoal_KeepsTheLengthInHand_WhereItComesInIt_AndTheDaysOfTheWeek()
    {
        var page = await Loaded();
        page.SelectPlanCommand.Execute(page.Plans[1]);
        page.ToggleWeekdayCommand.Execute(Day(page, DayOfWeek.Saturday));
        page.PlanId.Should().Be("two-months");

        // The glutes come in two months as well: the length in hand stays.
        page.SelectGoalCommand.Execute(page.Goals.Single(g => g.Goal == WorkoutPlanGoal.Glutes));

        page.PlanId.Should().Be("glutes-two-months");
        page.Plans.Select(p => p.Name).Should().Equal("Місяць", "Два місяці", "Три місяці");
        page.Weekdays.Count(d => d.IsSelected).Should().Be(4, "the days are the person's, whatever the plan");
        page.SummaryText.Should().Be("Тижнів: 8 · тренувань: 32");

        // Back to the general plan: its two months, and all three lengths on offer.
        page.SelectGoalCommand.Execute(page.Goals[0]);

        page.Plans.Select(p => p.Name).Should().Equal("Місяць", "Два місяці", "Три місяці");
        page.PlanId.Should().Be("two-months");

        // Three months in hand: since the third wave every goal comes in three as well. (A goal
        // without the length in hand would get the shortest it has; no shipped goal is like that now.)
        page.SelectPlanCommand.Execute(page.Plans[2]);
        page.SelectGoalCommand.Execute(page.Goals.Single(g => g.Goal == WorkoutPlanGoal.Glutes));
        page.PlanId.Should().Be("glutes-three-months");
        page.SummaryText.Should().Be("Тижнів: 12 · тренувань: 48");

        // The goal already in hand, pressed again, changes nothing.
        page.SelectPlanCommand.Execute(page.Plans[1]);
        page.SelectGoalCommand.Execute(page.Goals.Single(g => g.Goal == WorkoutPlanGoal.Glutes));
        page.PlanId.Should().Be("glutes-two-months");
    }

    [Fact]
    public void EveryGoal_HasItsNameAndItsLine_InBothLanguages_AndItsPlansGoByItsName()
    {
        foreach (var language in new[] { "uk", "en" })
        {
            var culture = new CultureInfo(language);
            AppResources.Culture = culture;

            foreach (var goal in Enum.GetValues<WorkoutPlanGoal>())
            {
                foreach (var prefix in new[] { WorkoutText.PlanGoalKeyPrefix, WorkoutText.PlanGoalAboutKeyPrefix })
                {
                    AppResources.ResourceManager.GetString(WorkoutText.ResourceKey(prefix, goal.ToString()), culture)
                        .Should().NotBeNullOrWhiteSpace($"{prefix}{goal} in '{language}'");
                }
            }

            foreach (var plan in Catalog.Plans.Where(p => p.Goal != WorkoutPlanGoal.General))
            {
                WorkoutText.PlanName(plan.Id).Should().Be(WorkoutText.PlanGoalName(plan.Goal), plan.Id);
            }

            foreach (var plan in Catalog.Plans.Where(p => p.Goal == WorkoutPlanGoal.General))
            {
                WorkoutText.PlanName(plan.Id).Should().Be(WorkoutText.PlanLengthName(plan.Weeks.Count), plan.Id);
            }
        }
    }

    [Fact]
    public async Task AnotherPlan_ShowsItsOwnWeeks()
    {
        var page = await Loaded();

        page.SelectPlanCommand.Execute(page.Plans[2]);

        page.Plans.Select(p => p.IsSelected).Should().Equal(false, false, true);
        page.PlanName.Should().Be("Три місяці");
        page.SummaryText.Should().Be("Тижнів: 12 · тренувань: 36");
        page.Weeks.Should().HaveCount(12);
        page.Weeks[11].Days.Select(d => d.Name).Should().Equal(Names(Catalog.FindPlan("three-months")!, 11, 3));
    }

    [Fact]
    public async Task ADayMore_AddsAProgramToEveryWeek_AndThePlanLastsAsLong()
    {
        var page = await Loaded();
        var month = Catalog.FindPlan("month")!;

        page.ToggleWeekdayCommand.Execute(Day(page, DayOfWeek.Saturday));

        page.Weekdays.Count(d => d.IsSelected).Should().Be(4);
        page.SummaryText.Should().Be("Тижнів: 4 · тренувань: 16");
        page.Weeks.Should().HaveCount(4).And.OnlyContain(w => w.Days.Count == 4);
        page.Weeks[0].Days.Select(d => d.Name).Should().Equal(Names(month, 0, 4));
        page.CanStart.Should().BeTrue();
    }

    [Fact]
    public async Task TheDays_AreNeverFewerThanTwo_NorMoreThanFive()
    {
        var page = await Loaded();

        // Up: a fourth, a fifth, and the sixth is refused.
        page.ToggleWeekdayCommand.Execute(Day(page, DayOfWeek.Tuesday));
        page.ToggleWeekdayCommand.Execute(Day(page, DayOfWeek.Thursday));
        page.ToggleWeekdayCommand.Execute(Day(page, DayOfWeek.Saturday));
        page.Weekdays.Where(d => d.IsSelected).Select(d => d.Day).Should().Equal(
            DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday);
        page.SummaryText.Should().Be("Тижнів: 4 · тренувань: 20");

        // Down: to two, and the last two stay.
        foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday })
        {
            page.ToggleWeekdayCommand.Execute(Day(page, day));
        }

        page.Weekdays.Where(d => d.IsSelected).Select(d => d.Day).Should().Equal(DayOfWeek.Thursday, DayOfWeek.Friday);
        page.SummaryText.Should().Be("Тижнів: 4 · тренувань: 8");
        page.CanStart.Should().BeTrue();
    }

    // ---- Beginning ----------------------------------------------------------------------------

    [Fact]
    public async Task Start_BeginsThePlanToday_OnTheDaysInHand_AndGoesBack()
    {
        var page = await Loaded();
        page.SelectPlanCommand.Execute(page.Plans[1]);
        page.ToggleWeekdayCommand.Execute(Day(page, DayOfWeek.Sunday));

        await page.StartCommand.ExecuteAsync(null);

        var plan = (await _workouts.GetActivePlanAsync())!;
        plan.Run.PlanId.Should().Be("two-months");
        plan.Run.StartDate.Should().Be(Today);
        plan.Run.Schedule.DaysOfWeek.Should().BeEquivalentTo(new[] { 0, 1, 3, 5 });
        plan.TotalDays.Should().Be(32);
        _navigation.Verify(n => n.NavigateBackAsync(), Times.Once);
    }

    [Fact]
    public async Task Start_BeginsThePlanOfTheGoalInHand()
    {
        var page = await Loaded();
        page.SelectGoalCommand.Execute(page.Goals.Single(g => g.Goal == WorkoutPlanGoal.FatBurn));

        await page.StartCommand.ExecuteAsync(null);

        var plan = (await _workouts.GetActivePlanAsync())!;
        plan.Run.PlanId.Should().Be("burn-month");
        plan.TotalDays.Should().Be(12);

        // Looked at again, the page shows the plan under the name of its goal.
        var again = await Loaded();
        again.IsFollowing.Should().BeTrue();
        again.PlanName.Should().Be("Спалювання жиру");
        again.PlanId.Should().Be("burn-month");
        again.Weeks[0].Days[0].Name.Should().Be("Кардіо без стрибків");
    }

    [Fact]
    public async Task APlanBegun_HasItsRemindersPlaced_AndLookingAtThePagePlacesNone()
    {
        var page = await Loaded();
        page.ToggleWeekdayCommand.Execute(Day(page, DayOfWeek.Sunday));
        _reminders.Verify(r => r.RefreshAsync(), Times.Never);

        await page.StartCommand.ExecuteAsync(null);

        _reminders.Verify(r => r.RefreshAsync(), Times.Once);
    }

    [Fact]
    public async Task InADiaryThatIsOnlyRead_NoPlanBegins()
    {
        _access.SetupGet(a => a.CanWrite).Returns(false);
        var page = await Loaded();

        await page.StartCommand.ExecuteAsync(null);

        (await _workouts.GetActivePlanAsync()).Should().BeNull();
        _navigation.Verify(n => n.NavigateBackAsync(), Times.Never);
        _reminders.Verify(r => r.RefreshAsync(), Times.Never);
    }

    // ---- Following ----------------------------------------------------------------------------

    [Fact]
    public async Task WhileAPlanIsFollowed_ThePageShowsWhereItStands_AndOffersNoChoice()
    {
        await _workouts.StartPlanAsync("month", [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday], Today);
        await Do(0, Today);

        var page = await Loaded();

        page.IsFollowing.Should().BeTrue();
        page.IsChoosing.Should().BeFalse();
        page.PlanName.Should().Be("Місяць");
        page.ProgressText.Should().Be("Зроблено 1 з 12");
        page.SummaryText.Should().Be("Тижнів: 4 · тренувань: 12");
        page.DaysText.Should().Be(string.Join(", ", new[] { DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday }.Select(d => Day(page, d).Name)));
        page.CanStart.Should().BeFalse();

        var days = page.Weeks.SelectMany(w => w.Days).ToList();
        days.Should().HaveCount(12);
        days[0].IsDone.Should().BeTrue();
        days[1].IsNext.Should().BeTrue();
        days.Skip(2).Should().OnlyContain(d => d.IsAhead);

        // The plan in hand and its days are the run's, not to be changed here.
        page.SelectPlanCommand.Execute(page.Plans[2]);
        page.SelectGoalCommand.Execute(page.Goals[2]);
        page.ToggleWeekdayCommand.Execute(Day(page, DayOfWeek.Sunday));
        page.PlanName.Should().Be("Місяць");
        page.PlanId.Should().Be("month");
        page.Weeks.Should().HaveCount(4);
    }

    [Fact]
    public async Task AFiveDayPlan_IsShownWithFiveDaysInEveryWeek()
    {
        await _workouts.StartPlanAsync("month", WorkoutPlanProgress.DefaultTrainingDays(5), Today);

        var page = await Loaded();

        page.SummaryText.Should().Be("Тижнів: 4 · тренувань: 20");
        page.Weeks.Should().OnlyContain(w => w.Days.Count == 5);
        page.Weeks[0].Days[0].IsNext.Should().BeTrue();
    }

    [Fact]
    public async Task Leave_AsksFirst_AndTheSessionsDoneStay()
    {
        await _workouts.StartPlanAsync("month", [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday], Today);
        await Do(0, Today);
        var page = await Loaded();

        TheQuestionIsAnsweredWith(false);
        await page.LeaveCommand.ExecuteAsync(null);
        page.IsFollowing.Should().BeTrue("the person changed their mind");
        _reminders.Verify(r => r.RefreshAsync(), Times.Never);

        TheQuestionIsAnsweredWith(true);
        await page.LeaveCommand.ExecuteAsync(null);

        _reminders.Verify(r => r.RefreshAsync(), Times.Once, "a plan left takes its reminders with it");
        page.IsFollowing.Should().BeFalse();
        page.IsChoosing.Should().BeTrue();
        page.ProgressText.Should().BeEmpty();
        page.CanStart.Should().BeTrue();
        (await _workouts.GetActivePlanAsync()).Should().BeNull();
        (await _workouts.GetSessionsAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task APlanDoneToItsEnd_LeavesThePageWithTheChoiceAgain()
    {
        await _workouts.StartPlanAsync("month", [DayOfWeek.Monday, DayOfWeek.Thursday], Today);
        for (var i = 0; i < 8; i++)
        {
            await Do(i, Today.AddDays(i * 3));
        }

        var page = await Loaded();

        page.IsFollowing.Should().BeFalse();
        (await _workouts.GetPlanRunsAsync()).Single().IsCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task Close_GoesBack_AndBeginsNothing()
    {
        var page = await Loaded();
        Day(page, DayOfWeek.Saturday).IsSelected.Should().BeFalse();
        page.ToggleWeekdayCommand.Execute(Day(page, DayOfWeek.Saturday));

        await page.CloseCommand.ExecuteAsync(null);

        _navigation.Verify(n => n.NavigateBackAsync(), Times.Once);
        (await _workouts.GetActivePlanAsync()).Should().BeNull("a plan begins with its button, not with a choice of days");
    }
}
