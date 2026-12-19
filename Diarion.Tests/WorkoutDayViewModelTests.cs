using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Workouts;
using Diarion.ViewModels.Workouts;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The "Workouts" block of the day screen (spec 22, D8): today's workout of the plan while it
/// waits, the workouts done on the day, and nothing at all when the day has nothing to say. The
/// diary behind it is real and in memory; "now" is the morning of Monday the 7th of December 2026.
/// </summary>
public class WorkoutDayViewModelTests : IDisposable
{
    private static readonly WorkoutCatalog Catalog = WorkoutCatalog.LoadEmbedded();
    private static readonly DateTime Today = new(2026, 12, 7);
    private static readonly DayOfWeek[] MonWedFri = [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday];

    private readonly CultureInfo? _previousCulture = AppResources.Culture;
    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly WorkoutService _workouts;
    private readonly FakeTimeProvider _clock = new(new DateTime(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc));
    private readonly Mock<INavigationService> _navigation = new();
    private readonly List<IDictionary<string, object>?> _handed = [];

    public WorkoutDayViewModelTests()
    {
        AppResources.Culture = new CultureInfo("uk");
        _workouts = new WorkoutService(_db, Catalog, new ProfileService(_db));
        _navigation.Setup(n => n.NavigateToAsync(It.IsAny<string>(), It.IsAny<IDictionary<string, object>?>()))
            .Callback<string, IDictionary<string, object>?>((_, parameters) => _handed.Add(parameters))
            .Returns(Task.CompletedTask);
    }

    public void Dispose()
    {
        AppResources.Culture = _previousCulture;
        _db.Dispose();
    }

    private WorkoutDayViewModel Block(IWorkoutService? workouts = null) => new(workouts ?? _workouts, _navigation.Object, _clock);

    private async Task<WorkoutDayViewModel> BlockOf(DateTime day)
    {
        var block = Block();
        await block.LoadAsync(day, shown: true);
        return block;
    }

    private static string NameOf(int week, int day) =>
        WorkoutText.WorkoutName(Catalog.FindPlan("month")!.Weeks[week].Days[day].Workout);

    /// <summary>A session of <paramref name="workout"/> on <paramref name="day"/>, done to its end unless told otherwise.</summary>
    private async Task<WorkoutSessionRecord> Do(
        string workout, DateTime day, int hour = 7, int done = 9, WorkoutSessionContext? context = null)
    {
        var start = new DateTimeOffset(day.AddHours(hour), TimeSpan.Zero);
        return await _workouts.RecordSessionAsync(
            new WorkoutSessionResult
            {
                WorkoutId = workout,
                Level = WorkoutLevel.Beginner,
                StartedAt = start,
                EndedAt = start.AddSeconds(350),
                Completed = done == 9,
                EndedEarly = done != 9,
                PlannedSeconds = 350,
                ActiveSeconds = 350,
                ExercisesDone = done,
                ExercisesPlanned = 9
            },
            context);
    }

    /// <summary>The day of the plan being followed that comes next, done on <paramref name="day"/>.</summary>
    private async Task DoThePlansDay(DateTime day)
    {
        var plan = (await _workouts.GetActivePlanAsync())!;
        await Do(plan.NextDay!.Workout, day, context: new WorkoutSessionContext { PlanRunId = plan.Run.Id, PlanDayIndex = plan.NextDayIndex });
    }

    // ---- Nothing to say ---------------------------------------------------------------------------

    [Fact]
    public async Task WithNothingDone_AndNoPlan_TheBlockIsNotThere()
    {
        var block = await BlockOf(Today);

        block.IsVisible.Should().BeFalse("a person who never opened the module sees no empty card in their diary");
        block.HasPlanDay.Should().BeFalse();
        block.HasSessions.Should().BeFalse();
        block.Sessions.Should().BeEmpty();
    }

    [Fact]
    public async Task OnADayOfRest_WithNothingDone_TheBlockIsNotThere()
    {
        // Begun today, Monday, on Wednesdays and Fridays: nothing of the plan waits yet.
        await _workouts.StartPlanAsync("month", [DayOfWeek.Wednesday, DayOfWeek.Friday], Today);

        var block = await BlockOf(Today);

        block.IsVisible.Should().BeFalse();
    }

    [Fact]
    public async Task SwitchedOffInTheSettings_TheBlockIsNotThere_AndReadsNothing()
    {
        var workouts = new Mock<IWorkoutService>(MockBehavior.Strict);
        var block = Block(workouts.Object);

        await block.LoadAsync(Today, shown: false);

        block.IsVisible.Should().BeFalse();
        workouts.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SwitchedOff_ABlockThatWasThere_Goes()
    {
        await Do("easy-start", Today);
        var block = await BlockOf(Today);
        block.IsVisible.Should().BeTrue();

        await block.LoadAsync(Today, shown: false);

        block.IsVisible.Should().BeFalse();
        block.Sessions.Should().BeEmpty();
    }

    // ---- What was done ----------------------------------------------------------------------------

    [Fact]
    public async Task ADayWithAWorkoutDone_ShowsIt_ByNameAndTime()
    {
        await Do("easy-start", Today);

        var block = await BlockOf(Today);

        block.IsVisible.Should().BeTrue();
        block.HasSessions.Should().BeTrue();
        block.HasPlanDay.Should().BeFalse();
        block.HasBoth.Should().BeFalse();
        var session = block.Sessions.Should().ContainSingle().Subject;
        session.Name.Should().Be(WorkoutText.WorkoutName("easy-start"));
        session.Detail.Should().Be("5:50", "nobody said how it felt");
    }

    [Fact]
    public async Task HowItFelt_StandsBesideTheTime()
    {
        var record = await Do("easy-start", Today);
        await _workouts.SetRatingAsync(record.Id, WorkoutRating.JustRight);

        var block = await BlockOf(Today);

        var session = block.Sessions.Single();
        session.Detail.Should().Be("5:50 · Якраз");
        session.Rating.Should().Be(WorkoutRating.JustRight, "the mark beside the words is drawn from it");
    }

    [Fact]
    public async Task AWorkoutDoneOnTheWatch_ShowsWhatTheWatchMeasured_UnderItsName()
    {
        // As it arrives from the wrist (spec 22, AC9): once, with the heart rate and the calories.
        await _workouts.SaveSessionAsync(new WorkoutSessionRecord
        {
            Date = Today,
            StartedAt = Today.AddHours(7),
            EndedAt = Today.AddHours(7).AddSeconds(350),
            WorkoutId = "easy-start",
            ActiveSeconds = 350,
            ExercisesPlanned = 9,
            ExercisesDone = 9,
            Outcome = WorkoutOutcome.Completed,
            Source = WorkoutSource.Watch,
            AverageHeartRate = 121,
            ActiveCalories = 54.3
        });
        await Do("easy-start", Today, hour: 18);

        var block = await BlockOf(Today);

        block.Sessions.Should().HaveCount(2);
        block.Sessions[0].Measured.Should().Be("121 уд/хв · 54 ккал");
        block.Sessions[0].HasMeasured.Should().BeTrue();
        block.Sessions[0].Detail.Should().Be("5:50", "the time stays where it was");
        block.Sessions[1].HasMeasured.Should().BeFalse("the phone measures nothing");
        block.Sessions[1].Measured.Should().BeEmpty();
    }

    [Fact]
    public async Task TwoWorkoutsOfADay_StandInTheOrderTheyWereDone()
    {
        await Do("core-stability", Today, hour: 18);
        await Do("easy-start", Today, hour: 7);

        var block = await BlockOf(Today);

        block.Sessions.Select(s => s.Name).Should().Equal(
            WorkoutText.WorkoutName("easy-start"), WorkoutText.WorkoutName("core-stability"));
    }

    [Fact]
    public async Task ASessionBrokenOffEarly_IsNoWorkoutOfTheDay()
    {
        await Do("easy-start", Today, done: 2);

        var block = await BlockOf(Today);

        block.IsVisible.Should().BeFalse("fewer than half of the exercises were done: the session counts nowhere");
    }

    [Fact]
    public async Task AnotherDay_ShowsWhatWasDoneOnIt_AndNothingOfThePlan()
    {
        await _workouts.StartPlanAsync("month", MonWedFri, Today.AddDays(-7));
        await Do("core-stability", Today.AddDays(-1));

        var yesterday = await BlockOf(Today.AddDays(-1));
        var tomorrow = await BlockOf(Today.AddDays(1));

        yesterday.Sessions.Single().Name.Should().Be(WorkoutText.WorkoutName("core-stability"));
        yesterday.HasPlanDay.Should().BeFalse("the plan's workout is today's: there is nothing to begin on a day gone");
        tomorrow.IsVisible.Should().BeFalse("nor on a day that has not come");
    }

    // ---- Today's workout of the plan --------------------------------------------------------------

    [Fact]
    public async Task TodaysWorkoutOfThePlan_IsOffered_WhileItWaits()
    {
        await _workouts.StartPlanAsync("month", MonWedFri, Today);

        var block = await BlockOf(Today);

        block.IsVisible.Should().BeTrue();
        block.HasPlanDay.Should().BeTrue();
        block.PlanWorkout.Should().Be(NameOf(0, 0));
        block.HasSessions.Should().BeFalse();
    }

    [Fact]
    public async Task OnceTodaysWorkoutIsDone_TheBlockShowsItDone_AndOffersNothing()
    {
        await _workouts.StartPlanAsync("month", MonWedFri, Today);
        await DoThePlansDay(Today);

        var block = await BlockOf(Today);

        block.HasPlanDay.Should().BeFalse();
        block.PlanWorkout.Should().BeEmpty();
        block.Sessions.Single().Name.Should().Be(NameOf(0, 0));
        block.IsVisible.Should().BeTrue();
    }

    [Fact]
    public async Task AMissedDayOfThePlan_IsOfferedOnTheDaysAfter_EvenOnADayOfRest()
    {
        // Begun last Friday on Wednesdays and Fridays and not done then: on Monday it still waits.
        await _workouts.StartPlanAsync("month", [DayOfWeek.Wednesday, DayOfWeek.Friday], Today.AddDays(-3));

        var block = await BlockOf(Today);

        block.HasPlanDay.Should().BeTrue();
        block.PlanWorkout.Should().Be(NameOf(0, 0));
    }

    [Fact]
    public async Task APlanADayBehind_OffersTheNextWorkout_UnderTheOneJustDone()
    {
        // Begun last Friday, not done then; today, a training day too, the first day is done:
        // the second one waits at once.
        await _workouts.StartPlanAsync("month", MonWedFri, Today.AddDays(-3));
        await DoThePlansDay(Today);

        var block = await BlockOf(Today);

        block.HasPlanDay.Should().BeTrue();
        block.PlanWorkout.Should().Be(NameOf(0, 1));
        block.Sessions.Single().Name.Should().Be(NameOf(0, 0));
        block.HasBoth.Should().BeTrue();
    }

    [Fact]
    public async Task APlanLeft_OffersNothing()
    {
        await _workouts.StartPlanAsync("month", MonWedFri, Today);
        await _workouts.StopPlanAsync(Today);

        var block = await BlockOf(Today);

        block.IsVisible.Should().BeFalse();
    }

    // ---- Reading ----------------------------------------------------------------------------------

    [Fact]
    public async Task TheBlockIsReadAnew_EachTimeTheDayIs()
    {
        await _workouts.StartPlanAsync("month", MonWedFri, Today);
        var block = await BlockOf(Today);
        block.HasPlanDay.Should().BeTrue();

        await DoThePlansDay(Today);
        await block.LoadAsync(Today, shown: true);

        block.HasPlanDay.Should().BeFalse();
        block.Sessions.Should().ContainSingle();
    }

    [Fact]
    public async Task AFailureToRead_HidesTheBlock_AndFailsNothing()
    {
        var workouts = new Mock<IWorkoutService>();
        workouts.Setup(w => w.GetSessionsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>()))
            .ThrowsAsync(new InvalidOperationException("db closed"));
        var block = Block(workouts.Object);

        var load = async () => await block.LoadAsync(Today, shown: true);

        await load.Should().NotThrowAsync();
        block.IsVisible.Should().BeFalse();
    }

    [Fact]
    public async Task TheLastDayAskedFor_Wins_HoweverLateAnEarlierOneIsRead()
    {
        var slow = new TaskCompletionSource<List<WorkoutSessionRecord>>();
        var yesterdays = new WorkoutSessionRecord
        {
            WorkoutId = "core-stability", Date = Today.AddDays(-1), StartedAt = Today.AddDays(-1).AddHours(7),
            ActiveSeconds = 190, ExercisesDone = 5, ExercisesPlanned = 5, Outcome = WorkoutOutcome.Completed
        };
        var workouts = new Mock<IWorkoutService>();
        workouts.Setup(w => w.GetSessionsAsync(Today.AddDays(-1), Today.AddDays(-1))).Returns(slow.Task);
        workouts.Setup(w => w.GetSessionsAsync(Today, Today)).ReturnsAsync([]);
        workouts.Setup(w => w.GetActivePlanAsync()).ReturnsAsync((WorkoutPlanStatus?)null);
        var block = Block(workouts.Object);

        var first = block.LoadAsync(Today.AddDays(-1), shown: true);
        await block.LoadAsync(Today, shown: true);
        slow.SetResult([yesterdays]);
        await first;

        block.IsVisible.Should().BeFalse("today, the day asked for last, has nothing: yesterday's workout is not shown on it");
        block.Sessions.Should().BeEmpty();
    }

    // ---- Where it leads ---------------------------------------------------------------------------

    [Fact]
    public async Task Open_GoesToTheModule()
    {
        var block = await BlockOf(Today);

        await block.OpenCommand.ExecuteAsync(null);

        _navigation.Verify(n => n.NavigateToAsync(WorkoutRoutes.Module, null), Times.Once);
    }

    [Fact]
    public async Task Start_GoesToTheModule_ForTodaysWorkoutOfThePlan_EachPressAnAskingOfItsOwn()
    {
        await _workouts.StartPlanAsync("month", MonWedFri, Today);
        var block = await BlockOf(Today);

        await block.StartCommand.ExecuteAsync(null);
        await block.StartCommand.ExecuteAsync(null);

        _navigation.Verify(n => n.NavigateToAsync(WorkoutRoutes.Module, It.IsAny<IDictionary<string, object>?>()), Times.Exactly(2));
        var intents = _handed.Select(p => (string)p![WorkoutRoutes.IntentParameter]).ToList();
        intents.Should().OnlyContain(intent => WorkoutRoutes.IsPlanDayIntent(intent));
        intents.Should().OnlyHaveUniqueItems("the module's screen answers an asking once, so a second press must be another one");
    }
}
