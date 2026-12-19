using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models.Widgets;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Widgets;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The workout section of the widget snapshot (spec 22, R13): one workout and the streak, worked
/// out from a real diary in memory. "Today" is Monday the 7th of December 2026. The privacy tests
/// matter most: below the top level the name a person gave a workout they built never travels.
/// </summary>
public class WorkoutWidgetSourceTests : IDisposable
{
    private const string OwnName = "MARKER_OWN_morning";

    private static readonly WorkoutCatalog Catalog = WorkoutCatalog.LoadEmbedded();
    private static readonly DateTime Today = new(2026, 12, 7);
    private static readonly DayOfWeek[] MonWedFri = [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday];

    private readonly CultureInfo? _previousCulture = AppResources.Culture;
    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly ProfileService _profiles;
    private readonly WorkoutService _workouts;
    private readonly WorkoutWidgetSource _source;

    public WorkoutWidgetSourceTests()
    {
        AppResources.Culture = new CultureInfo("uk");
        _profiles = new ProfileService(_db);
        _workouts = new WorkoutService(_db, Catalog, _profiles);
        _source = new WorkoutWidgetSource(_workouts, _profiles, Catalog);
    }

    public void Dispose()
    {
        AppResources.Culture = _previousCulture;
        _db.Dispose();
    }

    private static string FirstOnOffer => WorkoutText.WorkoutName(Catalog.FeaturedWorkouts[0].Id);

    private static string NameOf(int week, int day) =>
        WorkoutText.WorkoutName(Catalog.FindPlan("month")!.Weeks[week].Days[day].Workout);

    private Task<WidgetWorkout> Counts() => _source.BuildAsync(Today, withText: false);

    private Task<WidgetWorkout> WithText() => _source.BuildAsync(Today, withText: true);

    private async Task Remember(string? workoutId)
    {
        var profile = await _profiles.GetUserProfileAsync();
        profile.WorkoutId = workoutId;
        await _profiles.SaveUserProfileAsync(profile);
    }

    private Task<CustomWorkout> Build(string name = OwnName) => _workouts.SaveCustomWorkoutAsync(new CustomWorkout
    {
        Name = name,
        Exercises = Catalog.Exercises.Take(3).Select(exercise => exercise.Id).ToList()
    });

    /// <summary>A session of <paramref name="workout"/> on <paramref name="day"/>, done to its end unless told otherwise.</summary>
    private Task<WorkoutSessionRecord> Do(
        string workout, DateTime day, int hour = 7, int done = 9, WorkoutSessionContext? context = null)
    {
        var start = new DateTimeOffset(day.AddHours(hour), TimeSpan.Zero);
        return _workouts.RecordSessionAsync(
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
    private async Task<WorkoutSessionRecord> DoThePlansDay(DateTime day)
    {
        var plan = (await _workouts.GetActivePlanAsync())!;
        return await Do(
            plan.NextDay!.Workout, day,
            context: new WorkoutSessionContext { PlanRunId = plan.Run.Id, PlanDayIndex = plan.NextDayIndex });
    }

    // ---- No plan, nothing done: the workout in hand -----------------------------------------------

    [Fact]
    public async Task WithNoPlan_AndNothingDone_TheWidgetNamesTheWorkoutInHand()
    {
        var section = await Counts();

        section.State.Should().Be(WidgetWorkoutStates.Idle);
        section.Caption.Should().Be("Обране тренування");
        section.Title.Should().Be(FirstOnOffer, "until one is chosen the module's screen opens with the first on offer");
        section.OwnTitle.Should().BeFalse("a shipped workout's name is the app's");
        section.Hint.Should().Be("Почати");
        section.StreakDays.Should().Be(0);
        section.StreakLabel.Should().Be("Серії ще нема");
    }

    [Fact]
    public async Task TheWorkoutInHand_IsTheOneTheProfileRemembers()
    {
        await Remember("easy-start");

        (await Counts()).Title.Should().Be(WorkoutText.WorkoutName("easy-start"));
    }

    [Fact]
    public async Task ARememberedWorkoutTheScreenNoLongerOffers_GivesWayToTheFirstOnOffer()
    {
        await Remember("a-workout-of-another-build");

        (await Counts()).Title.Should().Be(FirstOnOffer);
    }

    [Fact]
    public async Task ABuiltWorkoutInHand_HasItsNameOnlyAtTheTopLevel()
    {
        var built = await Build();
        await Remember(built.DefinitionId);

        var counts = await Counts();
        var withText = await WithText();

        counts.Title.Should().Be("Власне тренування", "the name is the person's own text");
        counts.OwnTitle.Should().BeFalse("these words are the app's");
        withText.Title.Should().Be(OwnName);
        withText.OwnTitle.Should().BeTrue("a locked screen hides it, as it hides a task's title");
    }

    [Fact]
    public async Task ABuiltWorkoutSinceRemoved_GivesWayToTheFirstOnOffer()
    {
        var built = await Build();
        await Remember(built.DefinitionId);
        await _workouts.DeleteCustomWorkoutAsync(built.Id);

        (await WithText()).Title.Should().Be(FirstOnOffer);
    }

    // ---- The plan ---------------------------------------------------------------------------------

    [Fact]
    public async Task OnADayOfThePlan_TheWidgetOffersItsWorkout()
    {
        await _workouts.StartPlanAsync("month", MonWedFri, Today);

        var section = await Counts();

        section.State.Should().Be(WidgetWorkoutStates.Due);
        section.Caption.Should().Be("Сьогодні за планом");
        section.Title.Should().Be(NameOf(0, 0), "a plan is a schedule of shipped programs: the name is the app's");
        section.Hint.Should().Be("Почати");
    }

    [Fact]
    public async Task AMissedDayOfThePlan_IsOfferedOnADayOfRestToo()
    {
        // Begun last Friday on Wednesdays and Fridays and not done then.
        await _workouts.StartPlanAsync("month", [DayOfWeek.Wednesday, DayOfWeek.Friday], Today.AddDays(-3));

        var section = await Counts();

        section.State.Should().Be(WidgetWorkoutStates.Due);
        section.Title.Should().Be(NameOf(0, 0));
    }

    [Theory]
    [InlineData(DayOfWeek.Tuesday, DayOfWeek.Thursday, "Далі: завтра")]
    [InlineData(DayOfWeek.Wednesday, DayOfWeek.Friday, "Далі: середа")]
    public async Task OnADayOfRest_TheWidgetSaysWhenTheNextWorkoutFalls(DayOfWeek first, DayOfWeek second, string caption)
    {
        await _workouts.StartPlanAsync("month", [first, second], Today);

        var section = await Counts();

        section.State.Should().Be(WidgetWorkoutStates.Rest);
        section.Caption.Should().Be(caption);
        section.Title.Should().Be(NameOf(0, 0));
        section.Hint.Should().BeEmpty("there is nothing to begin today");
    }

    [Fact]
    public async Task APlanLeft_LeavesTheWorkoutInHand()
    {
        await _workouts.StartPlanAsync("month", MonWedFri, Today);
        await _workouts.StopPlanAsync(Today);

        var section = await Counts();

        section.State.Should().Be(WidgetWorkoutStates.Idle);
        section.Title.Should().Be(FirstOnOffer);
    }

    // ---- A workout done today ---------------------------------------------------------------------

    [Fact]
    public async Task OnceTodaysWorkoutIsDone_TheWidgetSaysSo_WithItsTimeAndHowItFelt()
    {
        await _workouts.StartPlanAsync("month", MonWedFri, Today);
        var record = await DoThePlansDay(Today);
        await _workouts.SetRatingAsync(record.Id, WorkoutRating.JustRight);

        var section = await Counts();

        section.State.Should().Be(WidgetWorkoutStates.Done);
        section.Caption.Should().Be("Сьогодні зроблено");
        section.Title.Should().Be(NameOf(0, 0));
        section.Hint.Should().Be("5:50 · Якраз");
        section.StreakDays.Should().Be(1);
        section.StreakLabel.Should().Be("1 день поспіль");
    }

    [Fact]
    public async Task AWorkoutDoneWithoutAPlan_IsTheDaysWorkout()
    {
        await Do("core-stability", Today);

        var section = await Counts();

        section.State.Should().Be(WidgetWorkoutStates.Done);
        section.Title.Should().Be(WorkoutText.WorkoutName("core-stability"));
        section.Hint.Should().Be("5:50", "nobody said how it felt");
    }

    [Fact]
    public async Task OfTwoWorkoutsOfADay_TheLaterOneIsNamed()
    {
        await Do("core-stability", Today, hour: 18);
        await Do("easy-start", Today, hour: 7);

        (await Counts()).Title.Should().Be(WorkoutText.WorkoutName("core-stability"));
    }

    [Fact]
    public async Task ASessionBrokenOffEarly_IsNoWorkoutOfTheDay()
    {
        await Do("easy-start", Today, done: 2);

        var section = await Counts();

        section.State.Should().Be(WidgetWorkoutStates.Idle);
        section.StreakDays.Should().Be(0);
    }

    [Fact]
    public async Task APlanADayBehind_StillOffersItsNextWorkout_AfterOneIsDone()
    {
        // Begun last Friday, not done then; today, a training day too, the first day is done: the second waits.
        await _workouts.StartPlanAsync("month", MonWedFri, Today.AddDays(-3));
        await DoThePlansDay(Today);

        var section = await Counts();

        section.State.Should().Be(WidgetWorkoutStates.Due, "what waits to be done comes before what is done");
        section.Title.Should().Be(NameOf(0, 1));
    }

    [Fact]
    public async Task ABuiltWorkoutDoneToday_HasItsNameOnlyAtTheTopLevel()
    {
        var built = await Build();
        await Do(built.DefinitionId, Today, context: new WorkoutSessionContext { CustomWorkout = built });

        var counts = await Counts();
        var withText = await WithText();

        counts.Title.Should().Be("Власне тренування");
        counts.OwnTitle.Should().BeFalse();
        withText.Title.Should().Be(OwnName);
        withText.OwnTitle.Should().BeTrue();
    }

    [Fact]
    public async Task BelowTheTopLevel_TheSnapshotCarriesNoNameThePersonGave()
    {
        // The whole file, as the widget process reads it: a built workout in hand and one done today.
        var built = await Build();
        await Remember(built.DefinitionId);
        await Do(built.DefinitionId, Today, context: new WorkoutSessionContext { CustomWorkout = built });
        var diary = new DiaryService(_db, new TodoService(_db, null), _profiles);
        var snapshots = new WidgetSnapshotService(
            diary, new TodoService(_db, null), new HabitService(_db), workouts: _source);

        var counts = WidgetSnapshotJson.Serialize(await snapshots.BuildAsync(Today, WidgetPrivacyLevel.Counts));
        var withText = WidgetSnapshotJson.Serialize(await snapshots.BuildAsync(Today, WidgetPrivacyLevel.WithText));
        var buttonOnly = WidgetSnapshotJson.Serialize(await snapshots.BuildAsync(Today, WidgetPrivacyLevel.ButtonOnly));

        counts.Should().Contain("\"workout\":{").And.NotContain(OwnName);
        withText.Should().Contain(OwnName);
        buttonOnly.Should().NotContain("\"workout\"").And.NotContain(OwnName);
    }

    // ---- The streak -------------------------------------------------------------------------------

    [Theory]
    [InlineData(1, "1 день поспіль")]
    [InlineData(3, "3 дні поспіль")]
    [InlineData(5, "5 днів поспіль")]
    public async Task TheStreak_IsCountedInTheRightForm(int days, string label)
    {
        for (var back = 0; back < days; back++)
        {
            await Do("easy-start", Today.AddDays(-back));
        }

        var section = await Counts();

        section.StreakDays.Should().Be(days);
        section.StreakLabel.Should().Be(label);
    }

    // ---- The language -----------------------------------------------------------------------------

    [Fact]
    public async Task TheWordsFollowTheAppsLanguage()
    {
        AppResources.Culture = new CultureInfo("en");
        await _workouts.StartPlanAsync("month", [DayOfWeek.Wednesday, DayOfWeek.Friday], Today);

        var rest = await Counts();
        await _workouts.StopPlanAsync(Today);
        var idle = await Counts();

        rest.Caption.Should().Be("Next: Wednesday");
        idle.Caption.Should().Be("Selected workout");
        idle.Hint.Should().Be("Start");
        idle.StreakLabel.Should().Be("No streak yet");
    }
}
