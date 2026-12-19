using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Workouts;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The reminder of a training day (spec 22, D8): when its moments fall, and what the service
/// places from the plan and the settings. The diary behind it is real and in memory; "now" is
/// the morning of Monday the 7th of December 2026.
/// </summary>
public class WorkoutReminderTests : IDisposable
{
    private static readonly WorkoutCatalog Catalog = WorkoutCatalog.LoadEmbedded();
    private static readonly DateTime Today = new(2026, 12, 7);
    private static readonly DateTime Morning = Today.AddHours(8);
    private static readonly TimeSpan At18 = new(18, 0, 0);
    private static readonly DayOfWeek[] MonWedFri = [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday];

    private readonly CultureInfo? _previousCulture = AppResources.Culture;
    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly ProfileService _profiles;
    private readonly WorkoutService _workouts;
    private readonly FakeTimeProvider _clock = new(new DateTime(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc));
    private readonly Mock<INotificationService> _notifications = new();

    private string? _title;
    private string? _text;
    private IReadOnlyList<DateTime>? _placed;

    public WorkoutReminderTests()
    {
        AppResources.Culture = new CultureInfo("uk");
        _profiles = new ProfileService(_db);
        _workouts = new WorkoutService(_db, Catalog, _profiles);
        _notifications
            .Setup(n => n.ScheduleWorkoutReminders(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyList<DateTime>>()))
            .Callback<string, string, IReadOnlyList<DateTime>>((title, text, moments) =>
            {
                _title = title;
                _text = text;
                _placed = moments;
            });
    }

    public void Dispose()
    {
        AppResources.Culture = _previousCulture;
        _db.Dispose();
    }

    private WorkoutReminderService Service() => new(_workouts, _profiles, _notifications.Object, _clock);

    private async Task TheReminderIs(bool on, TimeSpan? at = null)
    {
        var profile = await _profiles.GetUserProfileAsync();
        profile.IsWorkoutReminderEnabled = on;
        if (at is { } time) profile.WorkoutReminderTime = time;
        await _profiles.SaveUserProfileAsync(profile);
    }

    /// <summary>A counted session that does a day of the plan being followed, on <paramref name="day"/>.</summary>
    private async Task Do(int dayIndex, DateTime day)
    {
        var plan = (await _workouts.GetActivePlanAsync())!;
        var start = new DateTimeOffset(day.AddHours(7), TimeSpan.Zero);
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

    private static string NameOf(int week, int day) =>
        WorkoutText.WorkoutName(Catalog.FindPlan("month")!.Weeks[week].Days[day].Workout);

    // ---- When the moments fall -------------------------------------------------------------------

    [Fact]
    public void WithNoPlan_ThereIsNothingToRemindOf()
    {
        WorkoutReminderMoments.For(null, At18, Morning).Should().BeEmpty();
    }

    [Fact]
    public async Task TheMoments_AreTheTrainingDaysFromToday_AtTheChosenTime_TenAhead()
    {
        var plan = await _workouts.StartPlanAsync("month", MonWedFri, Today);

        var moments = WorkoutReminderMoments.For(plan, At18, Morning);

        moments.Should().HaveCount(WorkoutReminderMoments.MaxAhead);
        moments.Take(4).Should().Equal(
            Today.AddHours(18), Today.AddDays(2).AddHours(18), Today.AddDays(4).AddHours(18), Today.AddDays(7).AddHours(18));
        moments.Should().OnlyContain(m => MonWedFri.Contains(m.DayOfWeek) && m.TimeOfDay == At18);
        moments.Should().BeInAscendingOrder();
    }

    [Fact]
    public async Task OnceTheTimeHasPassed_TodayIsNotAmongThem()
    {
        var plan = await _workouts.StartPlanAsync("month", MonWedFri, Today);

        var moments = WorkoutReminderMoments.For(plan, At18, Today.AddHours(18));

        moments[0].Should().Be(Today.AddDays(2).AddHours(18));
    }

    [Fact]
    public async Task OnceTodaysWorkoutIsDone_TodayStaysSilent()
    {
        await _workouts.StartPlanAsync("month", MonWedFri, Today);
        await Do(0, Today);
        var plan = (await _workouts.GetActivePlanAsync())!;

        var moments = WorkoutReminderMoments.For(plan, At18, Morning);

        moments[0].Should().Be(Today.AddDays(2).AddHours(18));
        moments.Should().HaveCount(WorkoutReminderMoments.MaxAhead, "eleven days are left, and ten are placed ahead");
    }

    [Fact]
    public async Task TheMoments_EndWithThePlan()
    {
        // Eight days on Mondays and Thursdays, begun three weeks ago; the six before today are done.
        await _workouts.StartPlanAsync("month", [DayOfWeek.Monday, DayOfWeek.Thursday], Today.AddDays(-21));
        var done = new[] { -21, -18, -14, -11, -7, -4 };
        for (var i = 0; i < done.Length; i++)
        {
            await Do(i, Today.AddDays(done[i]));
        }

        var plan = (await _workouts.GetActivePlanAsync())!;
        plan.DaysDone.Should().HaveCount(6);

        var moments = WorkoutReminderMoments.For(plan, At18, Morning);

        moments.Should().Equal([Today.AddHours(18), Today.AddDays(3).AddHours(18)], "two days of the plan are left");
    }

    [Fact]
    public async Task AMissedDay_IsNotChasedOnADayOfRest()
    {
        // Begun last Friday on Wednesdays and Fridays, and not done then. Today, Monday, the day
        // still waits, and Monday is no training day: the next reminder is Wednesday's.
        var plan = await _workouts.StartPlanAsync("month", [DayOfWeek.Wednesday, DayOfWeek.Friday], Today.AddDays(-3));
        plan.IsDueOn(Today).Should().BeTrue();

        var moments = WorkoutReminderMoments.For(plan, At18, Morning);

        moments[0].Should().Be(Today.AddDays(2).AddHours(18));
    }

    [Fact]
    public async Task ATrainingDayWithAMissedDayBehindIt_IsRemindedOf()
    {
        // The plan is a day behind, and today is a training day: there is a workout to do.
        var plan = await _workouts.StartPlanAsync("month", MonWedFri, Today.AddDays(-3));

        var moments = WorkoutReminderMoments.For(plan, At18, Morning);

        moments[0].Should().Be(Today.AddHours(18));
    }

    // ---- What the service places -----------------------------------------------------------------

    [Fact]
    public async Task WhileTheReminderIsOff_NothingIsPlaced_AndWhatWasThereIsTakenAway()
    {
        await _workouts.StartPlanAsync("month", MonWedFri, Today);

        await Service().RefreshAsync();

        _placed.Should().BeNull();
        _notifications.Verify(n => n.CancelWorkoutReminders(), Times.Once);
    }

    [Fact]
    public async Task WithTheReminderOn_AndNoPlan_NothingIsPlaced()
    {
        await TheReminderIs(true);

        await Service().RefreshAsync();

        _placed.Should().BeNull();
        _notifications.Verify(n => n.CancelWorkoutReminders(), Times.Once);
    }

    [Fact]
    public async Task WithTheReminderOn_AndAPlan_TheTrainingDaysAreRemindedOf_ByTheNameOfTheNextWorkout()
    {
        await TheReminderIs(true);
        await _workouts.StartPlanAsync("month", MonWedFri, Today);

        await Service().RefreshAsync();

        _title.Should().Be("Час тренування");
        _text.Should().Be("Сьогодні за планом: " + NameOf(0, 0));
        _placed.Should().HaveCount(WorkoutReminderMoments.MaxAhead);
        _placed![0].Should().Be(Today.AddHours(18));
        _notifications.Verify(n => n.CancelWorkoutReminders(), Times.Never);
    }

    [Fact]
    public async Task TheChosenTime_IsTheTimeOfEveryReminder()
    {
        await TheReminderIs(true, new TimeSpan(19, 30, 0));
        await _workouts.StartPlanAsync("month", MonWedFri, Today);

        await Service().RefreshAsync();

        _placed.Should().OnlyContain(m => m.TimeOfDay == new TimeSpan(19, 30, 0));
    }

    [Fact]
    public async Task AfterTodaysWorkout_TheRemindersNameTheNextOne_AndTodayIsSilent()
    {
        await TheReminderIs(true);
        await _workouts.StartPlanAsync("month", MonWedFri, Today);
        await Do(0, Today);

        await Service().RefreshAsync();

        _text.Should().Be("Сьогодні за планом: " + NameOf(0, 1));
        _placed![0].Should().Be(Today.AddDays(2).AddHours(18));
    }

    [Fact]
    public async Task APlanLeft_TakesItsRemindersWithIt()
    {
        await TheReminderIs(true);
        await _workouts.StartPlanAsync("month", MonWedFri, Today);
        await _workouts.StopPlanAsync(Today);

        await Service().RefreshAsync();

        _placed.Should().BeNull();
        _notifications.Verify(n => n.CancelWorkoutReminders(), Times.Once);
    }

    [Fact]
    public async Task AReminderThatCouldNotBePlaced_FailsNothing()
    {
        await TheReminderIs(true);
        await _workouts.StartPlanAsync("month", MonWedFri, Today);
        _notifications
            .Setup(n => n.ScheduleWorkoutReminders(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyList<DateTime>>()))
            .Throws(new InvalidOperationException("the phone said no"));
        var service = Service();

        var refresh = async () => await service.RefreshAsync();

        await refresh.Should().NotThrowAsync();

        // And the one after it is not held up by the one that failed.
        await refresh.Should().NotThrowAsync();
    }
}
