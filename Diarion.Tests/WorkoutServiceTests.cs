using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Models.Workouts;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The diary's side of the workout module on an in-memory database (spec 22, R4, R5): records,
/// built workouts, runs of plans, and the overview worked out from them. Weeks run Monday to
/// Sunday and the first Monday here is 2 November 2026.
/// </summary>
public class WorkoutServiceTests : IDisposable
{
    private const int Mon = 0, Tue = 1, Wed = 2, Thu = 3, Fri = 4, Sat = 5;

    private static readonly WorkoutCatalog Catalog = WorkoutCatalog.LoadEmbedded();
    private static readonly DateTime FirstMonday = new(2026, 11, 2);
    private static readonly DayOfWeek[] MonWedFri = [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday];

    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly ProfileService _profiles;
    private readonly WorkoutService _service;

    public WorkoutServiceTests()
    {
        _profiles = new ProfileService(_db);
        _service = new WorkoutService(_db, Catalog, _profiles);
    }

    public void Dispose() => _db.Dispose();

    private static DateTime Day(int week, int weekday) => FirstMonday.AddDays((week - 1) * 7 + weekday);

    /// <summary>What the engine leaves behind for a session begun at a local time.</summary>
    private static WorkoutSessionResult Result(
        DateTime localStart,
        bool completed = true,
        bool endedEarly = false,
        int done = 12,
        int planned = 12,
        WorkoutLevel level = WorkoutLevel.Beginner,
        string workoutId = "classic-circuit")
    {
        var start = new DateTimeOffset(DateTime.SpecifyKind(localStart, DateTimeKind.Local));
        return new WorkoutSessionResult
        {
            WorkoutId = workoutId,
            Level = level,
            StartedAt = start,
            EndedAt = start.AddMinutes(8),
            Completed = completed,
            EndedEarly = endedEarly,
            PlannedSeconds = 470,
            ActiveSeconds = 455,
            ExercisesDone = done,
            ExercisesPlanned = planned
        };
    }

    /// <summary>A session at eight in the evening of a day, done to its end.</summary>
    private Task<WorkoutSessionRecord> Train(DateTime day, WorkoutSessionContext? context = null) =>
        _service.RecordSessionAsync(Result(day.Date.AddHours(20)), context);

    // ---- Sessions ------------------------------------------------------------

    [Fact]
    public async Task RecordSessionAsync_KeepsTheSessionUnderTheDayItStartedOn()
    {
        // Two minutes to midnight: the session ends on the next day and belongs to this one.
        var start = new DateTime(2026, 12, 7, 23, 58, 0);

        var record = await _service.RecordSessionAsync(Result(start));

        record.Date.Should().Be(new DateTime(2026, 12, 7));
        (await _service.GetSessionsAsync(start, start)).Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            record.Id,
            Date = new DateTime(2026, 12, 7),
            WorkoutId = "classic-circuit",
            Level = WorkoutLevel.Beginner,
            PlannedSeconds = 470,
            ActiveSeconds = 455,
            ExercisesPlanned = 12,
            ExercisesDone = 12,
            Outcome = WorkoutOutcome.Completed,
            Rating = WorkoutRating.None,
            Source = WorkoutSource.Phone
        });
        (await _service.GetSessionsAsync(start.AddDays(1), start.AddDays(1))).Should().BeEmpty();
    }

    [Fact]
    public async Task RecordSessionAsync_KeepsTheInstantsOfStartAndEnd()
    {
        var start = new DateTime(2026, 12, 7, 18, 30, 0);

        await _service.RecordSessionAsync(Result(start));

        var read = (await _service.GetSessionsAsync()).Single();
        read.StartedAt.ToUniversalTime().Should().Be(DateTime.SpecifyKind(start, DateTimeKind.Local).ToUniversalTime());
        (read.EndedAt - read.StartedAt).Should().Be(TimeSpan.FromMinutes(8));
    }

    [Theory]
    [InlineData(true, false, WorkoutOutcome.Completed)]
    [InlineData(true, true, WorkoutOutcome.EndedEarly)]
    [InlineData(false, false, WorkoutOutcome.Aborted)]
    public async Task RecordSessionAsync_SaysHowTheSessionEnded(bool completed, bool endedEarly, WorkoutOutcome outcome)
    {
        var record = await _service.RecordSessionAsync(Result(Day(1, Mon).AddHours(9), completed, endedEarly));

        record.Outcome.Should().Be(outcome);
        (await _service.GetSessionsAsync()).Single().Outcome.Should().Be(outcome);
    }

    [Fact]
    public async Task RecordSessionAsync_OfABuiltWorkout_KeepsItsNameOfTheDay()
    {
        var custom = await _service.SaveCustomWorkoutAsync(new CustomWorkout { Name = "Ранок", Exercises = ["squat", "plank"] });

        await _service.RecordSessionAsync(
            Result(Day(1, Mon).AddHours(7), workoutId: custom.DefinitionId, done: 2, planned: 2),
            new WorkoutSessionContext { CustomWorkout = custom });
        await _service.DeleteCustomWorkoutAsync(custom.Id);

        var read = (await _service.GetSessionsAsync()).Single();
        read.IsCustom.Should().BeTrue();
        read.CustomWorkoutId.Should().Be(custom.Id);
        read.WorkoutName.Should().Be("Ранок", "the record must still read after the workout is deleted");
        read.WorkoutId.Should().StartWith(CustomWorkout.DefinitionIdPrefix);
    }

    [Fact]
    public async Task SaveSessionAsync_TheSameSessionDeliveredTwice_IsOneRecord()
    {
        // The watch gives the session its id and sends it until the phone confirms (spec 22, R15).
        var fromWatch = new WorkoutSessionRecord
        {
            Id = Guid.NewGuid(),
            Date = Day(1, Tue),
            StartedAt = Day(1, Tue).AddHours(7).ToUniversalTime(),
            EndedAt = Day(1, Tue).AddHours(7).AddMinutes(8).ToUniversalTime(),
            WorkoutId = "core",
            Level = WorkoutLevel.Advanced,
            PlannedSeconds = 420,
            ActiveSeconds = 420,
            ExercisesPlanned = 8,
            ExercisesDone = 8,
            Outcome = WorkoutOutcome.Completed,
            Rating = WorkoutRating.JustRight,
            Source = WorkoutSource.Watch,
            AverageHeartRate = 131,
            ActiveCalories = 58.5,
            PlanRunId = Guid.NewGuid(),
            PlanDayIndex = 4
        };

        await _service.SaveSessionAsync(fromWatch);
        await _service.SaveSessionAsync(fromWatch);

        var read = (await _service.GetSessionsAsync()).Should().ContainSingle().Subject;
        read.Should().BeEquivalentTo(fromWatch, options => options
            .Excluding(r => r.StartedAt).Excluding(r => r.EndedAt).Excluding(r => r.CreatedAt));
        read.StartedAt.ToUniversalTime().Should().Be(fromWatch.StartedAt);
    }

    [Fact]
    public async Task SetRatingAsync_SetsTheRating_AndSaysWhenThereIsNoSuchSession()
    {
        var record = await Train(Day(1, Mon));

        (await _service.SetRatingAsync(record.Id, WorkoutRating.Hard)).Should().BeTrue();
        (await _service.SetRatingAsync(Guid.NewGuid(), WorkoutRating.Easy)).Should().BeFalse();

        (await _service.GetSessionsAsync()).Single().Rating.Should().Be(WorkoutRating.Hard);
    }

    [Fact]
    public async Task GetSessionsAsync_ByDays_IncludesBothEnds_OldestFirst()
    {
        await Train(Day(1, Fri));
        await Train(Day(1, Mon));
        await _service.RecordSessionAsync(Result(Day(1, Wed).AddHours(21)));
        await _service.RecordSessionAsync(Result(Day(1, Wed).AddHours(7)));
        await Train(Day(2, Mon));

        var week = await _service.GetSessionsAsync(Day(1, Mon).AddHours(15), Day(1, Fri));
        var all = await _service.GetSessionsAsync();

        week.Select(s => s.Date).Should().Equal(Day(1, Mon), Day(1, Wed), Day(1, Wed), Day(1, Fri));
        week.Select(s => s.StartedAt).Should().BeInAscendingOrder();
        all.Should().HaveCount(5);
        all.Select(s => s.StartedAt).Should().BeInAscendingOrder();
    }

    [Fact]
    public async Task DeleteSessionAsync_RemovesTheRecord()
    {
        var record = await Train(Day(1, Mon));

        (await _service.DeleteSessionAsync(record.Id)).Should().BeTrue();
        (await _service.DeleteSessionAsync(record.Id)).Should().BeFalse();

        (await _service.GetSessionsAsync()).Should().BeEmpty();
    }

    // ---- Built workouts ------------------------------------------------------

    [Fact]
    public async Task SaveCustomWorkoutAsync_TidiesWhatItIsGiven()
    {
        var saved = await _service.SaveCustomWorkoutAsync(new CustomWorkout
        {
            Name = "  Моє коло  ",
            Exercises = ["squat", "no-such-exercise", "plank", "squat"],
            WorkSeconds = 1,
            RestSeconds = 999
        });

        saved.Name.Should().Be("Моє коло");
        saved.Exercises.Should().Equal("squat", "plank", "squat");
        saved.WorkSeconds.Should().Be(CustomWorkout.MinWorkSeconds);
        saved.RestSeconds.Should().Be(CustomWorkout.MaxRestSeconds);
        (await _service.GetCustomWorkoutsAsync()).Should().ContainSingle().Which.Should().BeEquivalentTo(saved,
            options => options.Excluding(w => w.CreatedAt).Excluding(w => w.UpdatedAt));
    }

    [Fact]
    public async Task SaveCustomWorkoutAsync_RefusesAWorkoutWithoutANameOrWithoutExercises()
    {
        var nameless = () => _service.SaveCustomWorkoutAsync(new CustomWorkout { Name = "   ", Exercises = ["squat"] });
        var empty = () => _service.SaveCustomWorkoutAsync(new CustomWorkout { Name = "Коло", Exercises = ["no-such-exercise"] });

        await nameless.Should().ThrowAsync<ArgumentException>();
        await empty.Should().ThrowAsync<ArgumentException>();
        (await _service.GetCustomWorkoutsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task SaveCustomWorkoutAsync_Again_ReplacesTheWorkout()
    {
        // The list is in the order the workouts were made. Two made within one millisecond, as a
        // test makes them, have no order between them, so each is given its moment here.
        var first = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var workout = await _service.SaveCustomWorkoutAsync(new CustomWorkout { Name = "Коло", Exercises = ["squat"], CreatedAt = first });
        var another = await _service.SaveCustomWorkoutAsync(new CustomWorkout { Name = "Друге", Exercises = ["plank"], CreatedAt = first.AddMinutes(1) });

        workout.Name = "Коло, довше";
        workout.Exercises.Add("crunches");
        await _service.SaveCustomWorkoutAsync(workout);

        var all = await _service.GetCustomWorkoutsAsync();
        all.Select(w => w.Id).Should().Equal(workout.Id, another.Id);
        all[0].Name.Should().Be("Коло, довше");
        all[0].Exercises.Should().Equal("squat", "crunches");
    }

    [Fact]
    public async Task ABuiltWorkout_IsLaidOutOnceThrough_OnItsOwnSeconds()
    {
        var workout = await _service.SaveCustomWorkoutAsync(new CustomWorkout
        {
            Name = "Коло",
            Exercises = ["squat", "side-plank", "crunches"],
            WorkSeconds = 45,
            RestSeconds = 15
        });

        var timeline = new WorkoutTimelineBuilder(Catalog).Build(
            workout.ToDefinition(), WorkoutLevel.Advanced, new WorkoutOptions());

        timeline.WorkoutId.Should().Be(workout.DefinitionId);
        timeline.CircuitExercises.Should().Be(3);
        timeline.TotalSeconds.Should().Be(10 + 3 * 45 + 2 * 15);
    }

    // ---- Plans ---------------------------------------------------------------

    [Fact]
    public async Task StartPlanAsync_BeginsThePlanAtItsFirstDay()
    {
        var status = await _service.StartPlanAsync("month", MonWedFri, Day(1, Mon).AddHours(10));

        status.IsActive.Should().BeTrue();
        status.TotalDays.Should().Be(12);
        status.DaysDone.Should().BeEmpty();
        status.NextDayIndex.Should().Be(0);
        status.NextDay.Should().Be(Catalog.FindPlan("month")!.Weeks[0].Days[0]);
        status.Run.StartDate.Should().Be(Day(1, Mon));
        status.Run.Schedule.IsOccurrenceOn(Day(1, Wed)).Should().BeTrue();
        status.Run.Schedule.IsOccurrenceOn(Day(1, Tue)).Should().BeFalse();
        status.Run.Schedule.IsOccurrenceOn(Day(1, Mon).AddDays(-7)).Should().BeFalse("the plan had not begun");

        (await _service.GetActivePlanAsync())!.Run.Id.Should().Be(status.Run.Id);
    }

    [Fact]
    public async Task StartPlanAsync_RefusesAnUnknownPlan_AndFewerThanTwoOrMoreThanFiveWeekdays()
    {
        var unknown = () => _service.StartPlanAsync("no-such-plan", MonWedFri, Day(1, Mon));
        var tooFew = () => _service.StartPlanAsync("month", [DayOfWeek.Monday, DayOfWeek.Monday], Day(1, Mon));
        var tooMany = () => _service.StartPlanAsync("month", WorkoutPlanProgress.DefaultTrainingDays(6), Day(1, Mon));

        await unknown.Should().ThrowAsync<ArgumentException>();
        await tooFew.Should().ThrowAsync<ArgumentException>();
        await tooMany.Should().ThrowAsync<ArgumentException>();
        (await _service.GetActivePlanAsync()).Should().BeNull();
    }

    [Theory]
    [InlineData(2, 8)]
    [InlineData(3, 12)]
    [InlineData(4, 16)]
    [InlineData(5, 20)]
    public async Task APlan_LastsItsWeeks_WhateverTheNumberOfDaysAWeek(int daysPerWeek, int total)
    {
        // The person's weekdays decide how many days of each week are done, not how long the plan is.
        var status = await _service.StartPlanAsync("month", WorkoutPlanProgress.DefaultTrainingDays(daysPerWeek), Day(1, Mon));
        var plan = Catalog.FindPlan("month")!;

        status.DaysPerWeek.Should().Be(daysPerWeek);
        status.TotalDays.Should().Be(total);
        status.NextDay.Should().Be(plan.Weeks[0].Days[0]);
        WorkoutPlanStatus.DayAt(plan, daysPerWeek, daysPerWeek).Should().Be(plan.Weeks[1].Days[0], "the second week begins");
        WorkoutPlanStatus.DayAt(plan, total - 1, daysPerWeek).Should().Be(plan.Weeks[3].Days[daysPerWeek - 1]);
        WorkoutPlanStatus.DayAt(plan, total, daysPerWeek).Should().BeNull();
    }

    [Fact]
    public async Task ADayOfThePlan_IsDueOnATrainingDay_AndStaysDueUntilItIsDone()
    {
        var plan = await _service.StartPlanAsync("month", MonWedFri, Day(1, Mon));

        plan.IsDueOn(Day(1, Mon)).Should().BeTrue("the plan began on one of its days");
        plan.NextTrainingDate(Day(1, Mon)).Should().Be(Day(1, Mon));

        await Train(Day(1, Mon), new WorkoutSessionContext { PlanRunId = plan.Run.Id, PlanDayIndex = 0 });
        var done = (await _service.GetActivePlanAsync())!;
        done.IsDueOn(Day(1, Mon)).Should().BeFalse("today's is done");
        done.NextTrainingDate(Day(1, Mon)).Should().Be(Day(1, Wed));
        done.IsDueOn(Day(1, Tue)).Should().BeFalse("a day of rest");
        done.NextTrainingDate(Day(1, Tue)).Should().Be(Day(1, Wed));
        done.IsDueOn(Day(1, Wed)).Should().BeTrue();

        // Wednesday went by: the day is not skipped, it waits.
        done.IsDueOn(Day(1, Thu)).Should().BeTrue();
        done.NextTrainingDate(Day(1, Thu)).Should().Be(Day(1, Thu));
        done.ScheduledThrough(Day(1, Sat)).Should().Be(3);
        done.ScheduledThrough(Day(9, Mon)).Should().Be(12, "never more than the plan holds");
    }

    [Fact]
    public async Task APlanBegunOnADayOfRest_WaitsForItsFirstTrainingDay()
    {
        var plan = await _service.StartPlanAsync("month", MonWedFri, Day(1, Tue));

        plan.IsDueOn(Day(1, Tue)).Should().BeFalse();
        plan.NextTrainingDate(Day(1, Tue)).Should().Be(Day(1, Wed));
        plan.IsDueOn(Day(1, Wed)).Should().BeTrue();
    }

    [Fact]
    public async Task APlanThatWasLeft_IsNeverDue()
    {
        var plan = await _service.StartPlanAsync("month", MonWedFri, Day(1, Mon));
        await _service.StopPlanAsync(Day(1, Tue));

        var left = (await _service.GetPlanRunsAsync()).Single(r => r.Run.Id == plan.Run.Id);
        left.IsDueOn(Day(1, Wed)).Should().BeFalse();
        left.NextTrainingDate(Day(1, Wed)).Should().BeNull();
    }

    [Fact]
    public async Task ASessionThatCounts_DoesItsDayOfThePlan_AndOneThatDoesNotLeavesTheDayOpen()
    {
        var plan = await _service.StartPlanAsync("month", MonWedFri, Day(1, Mon));
        var day0 = new WorkoutSessionContext { PlanRunId = plan.Run.Id, PlanDayIndex = 0 };

        await _service.RecordSessionAsync(Result(Day(1, Mon).AddHours(8), completed: false, done: 9), day0);
        await _service.RecordSessionAsync(Result(Day(1, Mon).AddHours(9), endedEarly: true, done: 3), day0);
        (await _service.GetActivePlanAsync())!.NextDayIndex.Should().Be(0, "one broken off and one barely begun");

        await _service.RecordSessionAsync(Result(Day(1, Mon).AddHours(20), endedEarly: true, done: 6), day0);

        var status = (await _service.GetActivePlanAsync())!;
        status.DaysDone.Should().Equal(0);
        status.NextDayIndex.Should().Be(1);
        status.NextDay.Should().Be(Catalog.FindPlan("month")!.Weeks[0].Days[1]);
    }

    [Fact]
    public async Task DeletingTheSession_OpensItsDayOfThePlanAgain()
    {
        var plan = await _service.StartPlanAsync("month", MonWedFri, Day(1, Mon));
        var record = await Train(Day(1, Mon), new WorkoutSessionContext { PlanRunId = plan.Run.Id, PlanDayIndex = 0 });

        await _service.DeleteSessionAsync(record.Id);

        (await _service.GetActivePlanAsync())!.NextDayIndex.Should().Be(0);
    }

    [Fact]
    public async Task ASessionOfAPlanDay_ArrivingLateFromTheWatch_DoesTheDay()
    {
        var plan = await _service.StartPlanAsync("month", MonWedFri, Day(1, Mon));
        await Train(Day(1, Wed), new WorkoutSessionContext { PlanRunId = plan.Run.Id, PlanDayIndex = 1 });

        await _service.SaveSessionAsync(new WorkoutSessionRecord
        {
            Date = Day(1, Mon),
            StartedAt = Day(1, Mon).AddHours(7).ToUniversalTime(),
            EndedAt = Day(1, Mon).AddHours(7).AddMinutes(5).ToUniversalTime(),
            WorkoutId = "easy-start",
            ExercisesPlanned = 6,
            ExercisesDone = 6,
            Source = WorkoutSource.Watch,
            PlanRunId = plan.Run.Id,
            PlanDayIndex = 0
        });

        var status = (await _service.GetActivePlanAsync())!;
        status.DaysDone.Should().Equal(0, 1);
        status.NextDayIndex.Should().Be(2);
    }

    [Fact]
    public async Task DoingEveryDay_CompletesThePlan()
    {
        var plan = await _service.StartPlanAsync("month", MonWedFri, Day(1, Mon));
        var weekdays = new[] { Mon, Wed, Fri };
        for (var i = 0; i < 12; i++)
        {
            await Train(Day(1 + i / 3, weekdays[i % 3]), new WorkoutSessionContext { PlanRunId = plan.Run.Id, PlanDayIndex = i });
        }

        (await _service.GetActivePlanAsync()).Should().BeNull("a plan done to its last day is no longer being followed");
        var run = (await _service.GetPlanRunsAsync()).Should().ContainSingle().Subject;
        run.IsCompleted.Should().BeTrue();
        run.CompletedOn.Should().Be(Day(4, Fri));
        run.NextDayIndex.Should().BeNull();
        run.NextDay.Should().BeNull();
        run.LastScheduledDay.Should().Be(Day(4, Fri));
    }

    [Fact]
    public async Task StartingAnotherPlan_LeavesTheOneBeingFollowed()
    {
        var first = await _service.StartPlanAsync("month", MonWedFri, Day(1, Mon));

        var second = await _service.StartPlanAsync("two-months", WorkoutPlanProgress.DefaultTrainingDays(4), Day(2, Thu));

        var runs = await _service.GetPlanRunsAsync();
        runs.Select(r => r.Run.Id).Should().Equal(first.Run.Id, second.Run.Id);
        runs[0].IsActive.Should().BeFalse();
        runs[0].Run.StoppedOn.Should().Be(Day(2, Thu));
        runs[0].LastScheduledDay.Should().Be(Day(2, Wed));
        (await _service.GetActivePlanAsync())!.Run.PlanId.Should().Be("two-months");
    }

    [Fact]
    public async Task StopPlanAsync_LeavesThePlan_AndDoesNothingWithoutOne()
    {
        await _service.StopPlanAsync(Day(1, Mon));
        await _service.StartPlanAsync("three-months", MonWedFri, Day(1, Mon));

        await _service.StopPlanAsync(Day(1, Sat).AddHours(11));

        (await _service.GetActivePlanAsync()).Should().BeNull();
        (await _service.GetPlanRunsAsync()).Single().Run.StoppedOn.Should().Be(Day(1, Sat));
    }

    // ---- The overview --------------------------------------------------------

    [Fact]
    public async Task GetOverviewAsync_BeforeTheFirstWorkout_HasNothingToShow()
    {
        var overview = await _service.GetOverviewAsync(Day(1, Mon));

        overview.Streak.Should().Be(StreakResult.None);
        overview.BestStreak.Should().Be(0);
        overview.SessionsDone.Should().Be(0);
        overview.Achievements.Should().HaveCount(8).And.OnlyContain(a => !a.IsEarned);
        overview.LevelAdvice.Should().Be(WorkoutLevelAdvice.None);
        overview.ActivePlan.Should().BeNull();
    }

    [Fact]
    public async Task GetOverviewAsync_CountsTheStreakByThePlansTrainingDays()
    {
        var plan = await _service.StartPlanAsync("month", MonWedFri, Day(1, Mon));
        var days = new[] { Day(1, Mon), Day(1, Wed), Day(1, Fri), Day(2, Mon) };
        for (var i = 0; i < days.Length; i++)
        {
            await Train(days[i], new WorkoutSessionContext { PlanRunId = plan.Run.Id, PlanDayIndex = i });
        }

        // Tuesday is a rest day, and so were the three days between.
        var overview = await _service.GetOverviewAsync(Day(2, Tue));

        overview.Streak.Should().Be(new StreakResult(4, 0));
        overview.BestStreak.Should().Be(4);
        overview.SessionsDone.Should().Be(4);
        overview.ActivePlan!.NextDayIndex.Should().Be(4);
        overview.Achievements.Where(a => a.IsEarned).Select(a => a.Kind).Should().Equal(WorkoutAchievementKind.FirstWorkout);
    }

    [Fact]
    public async Task GetOverviewAsync_ForgivesMissesFromTheProfilesBudget()
    {
        await _service.StartPlanAsync("month", MonWedFri, Day(1, Mon));
        await Train(Day(1, Mon));
        await Train(Day(1, Wed));
        // Friday missed.
        await Train(Day(2, Mon));

        (await _service.GetOverviewAsync(Day(2, Tue))).Streak.Should().Be(new StreakResult(3, 1),
            "the diary's default budget forgives one miss");

        var profile = await _profiles.GetUserProfileAsync();
        profile.IsForgivingStreaksEnabled = false;
        await _profiles.SaveUserProfileAsync(profile);

        var strict = await _service.GetOverviewAsync(Day(2, Tue));
        strict.Streak.Length.Should().Be(1);
        strict.BestStreak.Should().Be(2);
    }

    [Fact]
    public async Task GetOverviewAsync_SessionsThatDoNotCount_KeepNoStreakAndEarnNothing()
    {
        await _service.RecordSessionAsync(Result(Day(1, Mon).AddHours(8), completed: false, done: 11));
        await _service.RecordSessionAsync(Result(Day(1, Tue).AddHours(8), endedEarly: true, done: 2));
        // Run to its end with ten of twelve exercises skipped.
        await _service.RecordSessionAsync(Result(Day(1, Wed).AddHours(8), done: 2));

        var overview = await _service.GetOverviewAsync(Day(1, Wed));

        overview.SessionsDone.Should().Be(0);
        overview.Streak.Should().Be(StreakResult.None);
        overview.Achievements.Should().OnlyContain(a => !a.IsEarned);
        (await _service.GetSessionsAsync()).Should().HaveCount(3, "they are still part of the diary (spec 22, AC5)");
    }

    [Fact]
    public async Task GetOverviewAsync_DoesNotReadTheLevelOffAProgramOnItsOwnSeconds()
    {
        var profile = await _profiles.GetUserProfileAsync();
        profile.WorkoutLevel = WorkoutLevel.Intermediate;
        await _profiles.SaveUserProfileAsync(profile);

        foreach (var day in new[] { Day(1, Mon), Day(1, Wed) })
        {
            var record = await _service.RecordSessionAsync(
                Result(day.AddHours(19), level: WorkoutLevel.Intermediate, workoutId: "intervals-20-10"));
            await _service.SetRatingAsync(record.Id, WorkoutRating.Hard);
        }

        // Two "hard" in a row, but of the intervals: they are as hard at any level.
        (await _service.GetOverviewAsync(Day(1, Wed))).LevelAdvice.Should().Be(WorkoutLevelAdvice.None);
    }

    [Fact]
    public async Task GetOverviewAsync_OffersTheLevelFromTheRatingsAtTheProfilesLevel()
    {
        var profile = await _profiles.GetUserProfileAsync();
        profile.WorkoutLevel = WorkoutLevel.Intermediate;
        await _profiles.SaveUserProfileAsync(profile);

        foreach (var day in new[] { Day(1, Mon), Day(1, Wed) })
        {
            var record = await _service.RecordSessionAsync(Result(day.AddHours(19), level: WorkoutLevel.Intermediate));
            await _service.SetRatingAsync(record.Id, WorkoutRating.Hard);
        }

        (await _service.GetOverviewAsync(Day(1, Wed))).LevelAdvice.Should().Be(WorkoutLevelAdvice.Lower);

        // The offer taken: nothing has been rated at the new level yet.
        profile.WorkoutLevel = WorkoutLevelAdvisor.Apply(profile.WorkoutLevel, WorkoutLevelAdvice.Lower);
        await _profiles.SaveUserProfileAsync(profile);
        (await _service.GetOverviewAsync(Day(1, Wed))).LevelAdvice.Should().Be(WorkoutLevelAdvice.None);
    }

    [Fact]
    public async Task GetOverviewAsync_APlanDoneAndABuiltWorkoutDone_EarnTheirMarks()
    {
        var plan = await _service.StartPlanAsync("month", MonWedFri, Day(1, Mon));
        var weekdays = new[] { Mon, Wed, Fri };
        for (var i = 0; i < 12; i++)
        {
            await Train(Day(1 + i / 3, weekdays[i % 3]), new WorkoutSessionContext { PlanRunId = plan.Run.Id, PlanDayIndex = i });
        }

        var custom = await _service.SaveCustomWorkoutAsync(new CustomWorkout { Name = "Коло", Exercises = ["squat", "plank"] });
        await _service.RecordSessionAsync(
            Result(Day(4, Sat).AddHours(10), done: 2, planned: 2, workoutId: custom.DefinitionId),
            new WorkoutSessionContext { CustomWorkout = custom });

        var overview = await _service.GetOverviewAsync(Day(4, Sat));

        overview.SessionsDone.Should().Be(13);
        overview.Streak.Length.Should().Be(13);
        overview.ActivePlan.Should().BeNull();
        overview.Achievements.Where(a => a.IsEarned).Select(a => a.Kind).Should().BeEquivalentTo(new[]
        {
            WorkoutAchievementKind.FirstWorkout,
            WorkoutAchievementKind.TenSessions,
            WorkoutAchievementKind.SevenDayStreak,
            WorkoutAchievementKind.PlanCompleted,
            WorkoutAchievementKind.FirstCustomWorkout
        });
    }

    // ---- What a session earned ---------------------------------------------------

    [Fact]
    public async Task GetMarksEarnedByAsync_TheFirstWorkoutEarnsItsMark_AndTheNextEarnsNothing()
    {
        var first = await Train(Day(1, Mon));
        var second = await Train(Day(1, Tue));

        (await _service.GetMarksEarnedByAsync(first.Id, Day(1, Tue))).Should().BeEmpty(
            "with the second one in the diary the first is no longer the one the mark hangs on");
        (await _service.GetMarksEarnedByAsync(second.Id, Day(1, Tue))).Should().BeEmpty();

        await _service.DeleteSessionAsync(second.Id);
        (await _service.GetMarksEarnedByAsync(first.Id, Day(1, Mon))).Should().Equal(WorkoutAchievementKind.FirstWorkout);
    }

    [Fact]
    public async Task GetMarksEarnedByAsync_TheTenthWorkoutAndTheSeventhDayInARow_EarnTheirMarks()
    {
        WorkoutSessionRecord last = null!;
        for (var day = 0; day < 6; day++)
        {
            last = await Train(Day(1, Mon).AddDays(day));
        }

        (await _service.GetMarksEarnedByAsync(last.Id, Day(1, Sat))).Should().BeEmpty();

        var seventh = await Train(Day(1, Mon).AddDays(6));
        (await _service.GetMarksEarnedByAsync(seventh.Id, Day(1, Mon).AddDays(6)))
            .Should().Equal(WorkoutAchievementKind.SevenDayStreak);

        await Train(Day(2, Mon));
        await Train(Day(2, Tue));
        var tenth = await Train(Day(2, Wed));
        (await _service.GetMarksEarnedByAsync(tenth.Id, Day(2, Wed))).Should().Equal(WorkoutAchievementKind.TenSessions);
    }

    [Fact]
    public async Task GetMarksEarnedByAsync_ASessionThatDoesNotCount_OrIsNotThere_EarnsNothing()
    {
        var brokenOff = await _service.RecordSessionAsync(Result(Day(1, Mon).AddHours(8), completed: false, done: 11));

        (await _service.GetMarksEarnedByAsync(brokenOff.Id, Day(1, Mon))).Should().BeEmpty();
        (await _service.GetMarksEarnedByAsync(Guid.NewGuid(), Day(1, Mon))).Should().BeEmpty();
    }

    [Fact]
    public async Task GetMarksEarnedByAsync_ABuiltWorkoutDoneFirst_EarnsBothFirsts()
    {
        var custom = await _service.SaveCustomWorkoutAsync(new CustomWorkout { Name = "Коло", Exercises = ["squat", "plank"] });
        var session = await _service.RecordSessionAsync(
            Result(Day(1, Mon).AddHours(10), done: 2, planned: 2, workoutId: custom.DefinitionId),
            new WorkoutSessionContext { CustomWorkout = custom });

        (await _service.GetMarksEarnedByAsync(session.Id, Day(1, Mon))).Should().Equal(
            WorkoutAchievementKind.FirstWorkout, WorkoutAchievementKind.FirstCustomWorkout);
    }

    // ---- The word that the records changed (spec 22, R13) --------------------------------------

    private sealed class Listener
    {
        public int Heard { get; private set; }

        public Listener() =>
            WeakReferenceMessenger.Default.Register<Listener, WorkoutStoreChangedMessage>(this, static (self, _) => self.Heard++);

        public void Leave() => WeakReferenceMessenger.Default.UnregisterAll(this);
    }

    [Fact]
    public async Task EveryWrite_SaysTheRecordsChanged_AndAReadSaysNothing()
    {
        var listener = new Listener();
        try
        {
            var session = await Train(Day(1, Mon));
            listener.Heard.Should().Be(1, "a session kept");

            await _service.SetRatingAsync(session.Id, WorkoutRating.Hard);
            listener.Heard.Should().Be(2, "a session rated");

            await _service.SaveSessionAsync(session);
            listener.Heard.Should().Be(3, "a session from elsewhere");

            var custom = await _service.SaveCustomWorkoutAsync(new CustomWorkout { Name = "Коло", Exercises = ["squat", "plank"] });
            listener.Heard.Should().Be(4, "a workout built");

            await _service.DeleteCustomWorkoutAsync(custom.Id);
            listener.Heard.Should().Be(5, "a built workout removed");

            await _service.StartPlanAsync("month", MonWedFri, Day(1, Mon));
            listener.Heard.Should().Be(6, "a plan begun");

            await _service.StopPlanAsync(Day(1, Tue));
            listener.Heard.Should().Be(7, "a plan left");

            await _service.DeleteSessionAsync(session.Id);
            listener.Heard.Should().Be(8, "a session removed");

            await _service.GetSessionsAsync();
            await _service.GetActivePlanAsync();
            await _service.GetOverviewAsync(Day(1, Tue));
            await _service.GetCustomWorkoutsAsync();
            listener.Heard.Should().Be(8, "reading changes nothing");
        }
        finally
        {
            listener.Leave();
        }
    }

    [Fact]
    public async Task AWriteThatIsRefused_SaysNothing()
    {
        var listener = new Listener();
        try
        {
            var save = async () => await _service.SaveCustomWorkoutAsync(new CustomWorkout { Name = " ", Exercises = ["squat"] });
            await save.Should().ThrowAsync<ArgumentException>();

            listener.Heard.Should().Be(0);
        }
        finally
        {
            listener.Leave();
        }
    }
}
