using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Workouts;
using FluentAssertions;
using LiteDB;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// What the workout module keeps in the diary (spec 22, R4): three collections and a handful of
/// profile fields, all additive. These tests hold the promises that matter once real diaries carry
/// the data: a profile written before the module reads with the right defaults, and the new
/// collections travel with the backup and the export.
/// </summary>
public class WorkoutDataTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "diarion_workout_data_" + Guid.NewGuid().ToString("N"));

    public WorkoutDataTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best-effort */ }
    }

    private sealed class FixedKey : IEncryptionKeyProvider
    {
        public string GetOrCreateKey() => "workout-data-test-key";
    }

    private static WorkoutSessionRecord Session(DateTime day, string workoutId = "classic-circuit") => new()
    {
        Date = day,
        StartedAt = day.AddHours(19).ToUniversalTime(),
        EndedAt = day.AddHours(19).AddMinutes(8).ToUniversalTime(),
        WorkoutId = workoutId,
        ExercisesPlanned = 12,
        ExercisesDone = 12
    };

    // ---- The session record --------------------------------------------------

    [Theory]
    [InlineData(WorkoutOutcome.Completed, 12, 12, true)]
    [InlineData(WorkoutOutcome.Completed, 6, 12, true)]
    [InlineData(WorkoutOutcome.Completed, 5, 12, false)] // run to its end with most of it skipped
    [InlineData(WorkoutOutcome.EndedEarly, 6, 11, true)]
    [InlineData(WorkoutOutcome.EndedEarly, 5, 11, false)]
    [InlineData(WorkoutOutcome.EndedEarly, 1, 12, false)]
    [InlineData(WorkoutOutcome.Aborted, 12, 12, false)] // AC5: one broken off never counts
    [InlineData(WorkoutOutcome.Completed, 0, 0, false)]
    public void ASessionCounts_WhenItWasNotBrokenOff_AndAtLeastHalfOfItWasDone(
        WorkoutOutcome outcome, int done, int planned, bool counts)
    {
        new WorkoutSessionRecord { Outcome = outcome, ExercisesDone = done, ExercisesPlanned = planned }
            .Counts.Should().Be(counts);
    }

    [Fact]
    public void TheDayOfASession_IsACalendarDay()
    {
        var record = new WorkoutSessionRecord { Date = new DateTime(2026, 12, 7, 23, 58, 0, DateTimeKind.Utc) };

        record.Date.Should().Be(new DateTime(2026, 12, 7));
        record.Date.Kind.Should().Be(DateTimeKind.Unspecified);
    }

    [Fact]
    public void ARunOfAPlan_KeepsCalendarDays()
    {
        var run = new WorkoutPlanProgress
        {
            StartDate = new DateTime(2026, 12, 7, 14, 30, 0, DateTimeKind.Local),
            StoppedOn = new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Local)
        };

        run.StartDate.Should().Be(new DateTime(2026, 12, 7));
        run.StoppedOn.Should().Be(new DateTime(2026, 12, 20));
        run.StartDate.Kind.Should().Be(DateTimeKind.Unspecified);
    }

    // ---- Runs of plans -------------------------------------------------------

    [Fact]
    public void DayAt_ReadsThePlanWithItsWeeksLaidEndToEnd()
    {
        var plan = WorkoutCatalog.LoadEmbedded().FindPlan("two-months")!;

        // Four days a week: the first four of every week's five.
        WorkoutPlanStatus.DayAt(plan, 0, 4).Should().Be(plan.Weeks[0].Days[0]);
        WorkoutPlanStatus.DayAt(plan, 5, 4).Should().Be(plan.Weeks[1].Days[1]);
        WorkoutPlanStatus.DayAt(plan, 31, 4).Should().Be(plan.Weeks[7].Days[3]);
        WorkoutPlanStatus.DayAt(plan, 32, 4).Should().BeNull();
        WorkoutPlanStatus.DayAt(plan, -1, 4).Should().BeNull();
    }

    [Fact]
    public void ARunWhosePlanTheCatalogueNoLongerHas_IsNotBeingFollowed()
    {
        var run = new WorkoutPlanProgress { PlanId = "a-plan-of-a-later-build", StartDate = new DateTime(2026, 12, 7) };

        var status = WorkoutPlanStatus.From(run, plan: null, [Session(new DateTime(2026, 12, 7))]);

        status.IsActive.Should().BeFalse();
        status.IsCompleted.Should().BeFalse();
        status.TotalDays.Should().Be(0);
        status.NextDay.Should().BeNull();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void DefaultTrainingDays_AreAsManyDistinctWeekdaysAsAsked(int daysPerWeek)
    {
        var days = WorkoutPlanProgress.DefaultTrainingDays(daysPerWeek);

        days.Should().HaveCount(daysPerWeek).And.OnlyHaveUniqueItems();
        days[0].Should().Be(DayOfWeek.Monday);
    }

    [Fact]
    public void DefaultTrainingDays_OfEveryPlan_AreAcceptedByIt()
    {
        foreach (var plan in WorkoutCatalog.LoadEmbedded().Plans)
        {
            WorkoutPlanProgress.DefaultTrainingDays(plan.Weeks[0].Days.Count).Should().HaveCount(plan.Weeks[0].Days.Count);
        }
    }

    // ---- The profile ---------------------------------------------------------

    [Fact]
    public void ANewProfile_StartsWithTheWorkoutDefaults()
    {
        var profile = new UserProfile();

        profile.WorkoutLevel.Should().Be(WorkoutLevel.Beginner);
        profile.WorkoutBarLevel.Should().Be(WorkoutLevel.Beginner, "its forms need no pull-up yet");
        profile.WorkoutId.Should().BeNull("the screen shows its first workout until one is chosen");
        profile.IsWorkoutWarmupEnabled.Should().BeFalse();
        profile.IsWorkoutStretchEnabled.Should().BeFalse();
        profile.IsWorkoutVoiceEnabled.Should().BeTrue();
        profile.IsWorkoutSoundsEnabled.Should().BeTrue();
        profile.IsWorkoutReminderEnabled.Should().BeFalse();
        profile.WorkoutReminderTime.Should().Be(new TimeSpan(18, 0, 0));
        profile.IsWorkoutBlockVisible.Should().BeTrue("the day's block is there until it is switched off");
        profile.WorkoutDisclaimerAcceptedAt.Should().BeNull();
        profile.WorkoutFigure.Should().BeNull();
        new[] { profile.WorkoutSkinColor, profile.WorkoutHairColor, profile.WorkoutShirtColor, profile.WorkoutShortsColor }
            .Should().OnlyContain(colour => colour == null, "a colour not chosen is the model's own");
    }

    [Fact]
    public async Task AProfileWrittenBeforeTheModule_ReadsWithTheSameDefaults()
    {
        // The document as an older build left it: none of the workout fields exist.
        using var db = new DatabaseContext(useInMemory: true);
        db.GetCollection<BsonDocument>(DatabaseConstants.ProfileCollection).Insert(new BsonDocument
        {
            ["_id"] = Guid.NewGuid(),
            ["Name"] = "Оля",
            ["Gender"] = "Male",
            ["CycleLength"] = 28,
            ["PeriodLength"] = 5,
            ["StreakGraceDays"] = 1
        });

        var profile = await new ProfileService(db).GetUserProfileAsync();

        profile.Name.Should().Be("Оля");
        profile.Should().BeEquivalentTo(new UserProfile(), options => options
            .Including(p => p.WorkoutLevel)
            .Including(p => p.WorkoutBarLevel)
            .Including(p => p.IsWorkoutWarmupEnabled)
            .Including(p => p.IsWorkoutStretchEnabled)
            .Including(p => p.IsWorkoutVoiceEnabled)
            .Including(p => p.IsWorkoutSoundsEnabled)
            .Including(p => p.IsWorkoutReminderEnabled)
            .Including(p => p.WorkoutReminderTime)
            .Including(p => p.IsWorkoutBlockVisible)
            .Including(p => p.WorkoutDisclaimerAcceptedAt)
            .Including(p => p.WorkoutFigure)
            .Including(p => p.WorkoutSkinColor)
            .Including(p => p.WorkoutHairColor)
            .Including(p => p.WorkoutShirtColor)
            .Including(p => p.WorkoutShortsColor));
        profile.GetWorkoutFigure().Should().Be(ExerciseFigure.Male, "nothing was chosen, so the gender answers");
    }

    [Theory]
    [InlineData(GenderType.Male, ExerciseFigure.Male)]
    [InlineData(GenderType.Female, ExerciseFigure.Female)]
    [InlineData(GenderType.Other, ExerciseFigure.Female)]
    [InlineData(GenderType.NotSpecified, ExerciseFigure.Female)]
    public void TheFigure_FollowsTheGender_UntilOneIsChosen(GenderType gender, ExerciseFigure expected)
    {
        var profile = new UserProfile { Gender = gender };

        profile.GetWorkoutFigure().Should().Be(expected);

        profile.WorkoutFigure = ExerciseFigure.Male;
        profile.GetWorkoutFigure().Should().Be(ExerciseFigure.Male);
        profile.WorkoutFigure = ExerciseFigure.Female;
        profile.GetWorkoutFigure().Should().Be(ExerciseFigure.Female);
    }

    [Fact]
    public void TheOptionsOfASession_ComeFromTheProfile()
    {
        var profile = new UserProfile();

        profile.GetWorkoutOptions().Should().Be(new WorkoutOptions());

        profile.IsWorkoutWarmupEnabled = true;
        profile.IsWorkoutStretchEnabled = true;
        profile.GetWorkoutOptions().Should().Be(new WorkoutOptions { Warmup = true, Stretch = true });
    }

    [Fact]
    public async Task AProfileThatStillHoldsTheLengthChoice_ReadsAndIsSavedWithoutIt()
    {
        // The test builds 33 to 36 kept a length of the session in the profile: minutes, "the full
        // circle" and, never shipped, rounds. The owner took the choice away on 2026-12-08 and the
        // fields went with it; a diary those builds wrote must read as if they had never been.
        using var db = new DatabaseContext(useInMemory: true);
        var raw = db.GetCollection<BsonDocument>(DatabaseConstants.ProfileCollection);
        raw.Insert(new BsonDocument
        {
            ["_id"] = Guid.NewGuid(),
            ["Name"] = "Оля",
            ["WorkoutLevel"] = "Advanced",
            ["WorkoutDurationMinutes"] = 15,
            ["IsWorkoutFullCircle"] = false,
            ["WorkoutRounds"] = 2,
            ["IsWorkoutVoiceEnabled"] = false
        });
        var profiles = new ProfileService(db);

        var profile = await profiles.GetUserProfileAsync();

        profile.WorkoutLevel.Should().Be(WorkoutLevel.Advanced);
        profile.IsWorkoutVoiceEnabled.Should().BeFalse();

        await profiles.SaveUserProfileAsync(profile);

        var kept = raw.FindAll().Single();
        kept["WorkoutLevel"].AsString.Should().Be("Advanced");
        kept.Keys.Should().NotContain(["WorkoutDurationMinutes", "IsWorkoutFullCircle", "WorkoutRounds"]);
    }

    [Fact]
    public async Task TheWorkoutSettings_SurviveTheDatabase()
    {
        using var db = new DatabaseContext(useInMemory: true);
        var profiles = new ProfileService(db);
        var profile = await profiles.GetUserProfileAsync();
        var agreed = new DateTime(2026, 12, 7, 10, 15, 0, DateTimeKind.Utc);

        profile.WorkoutLevel = WorkoutLevel.Advanced;
        profile.WorkoutId = "intervals-20-10";
        profile.IsWorkoutWarmupEnabled = true;
        profile.IsWorkoutVoiceEnabled = false;
        profile.IsWorkoutReminderEnabled = true;
        profile.WorkoutReminderTime = new TimeSpan(7, 30, 0);
        profile.IsWorkoutBlockVisible = false;
        profile.WorkoutDisclaimerAcceptedAt = agreed;
        profile.WorkoutFigure = ExerciseFigure.Male;
        profile.WorkoutSkinColor = FigureAppearance.SkinTones[0];
        profile.WorkoutShirtColor = FigureAppearance.ClothingColors[3];
        await profiles.SaveUserProfileAsync(profile);

        var read = await new ProfileService(db).GetUserProfileAsync();

        read.WorkoutLevel.Should().Be(WorkoutLevel.Advanced);
        read.WorkoutId.Should().Be("intervals-20-10");
        read.IsWorkoutWarmupEnabled.Should().BeTrue();
        read.IsWorkoutVoiceEnabled.Should().BeFalse();
        read.IsWorkoutSoundsEnabled.Should().BeTrue();
        read.IsWorkoutReminderEnabled.Should().BeTrue();
        read.WorkoutReminderTime.Should().Be(new TimeSpan(7, 30, 0));
        read.IsWorkoutBlockVisible.Should().BeFalse();
        read.WorkoutDisclaimerAcceptedAt!.Value.ToUniversalTime().Should().Be(agreed);
        read.WorkoutFigure.Should().Be(ExerciseFigure.Male);
        read.WorkoutSkinColor.Should().Be(FigureAppearance.SkinTones[0]);
        read.WorkoutHairColor.Should().BeNull();
        read.WorkoutShirtColor.Should().Be(FigureAppearance.ClothingColors[3]);
    }

    // ---- The collections travel with the diary -------------------------------

    [Fact]
    public void TheSchema_ListsTheThreeCollections()
    {
        DatabaseSchema.Collections.Should().Contain(new[]
        {
            new DatabaseSchema.Collection("workout_sessions", typeof(WorkoutSessionRecord)),
            new DatabaseSchema.Collection("custom_workouts", typeof(CustomWorkout)),
            new DatabaseSchema.Collection("workout_plan_progress", typeof(WorkoutPlanProgress))
        });
    }

    [Fact]
    public async Task TheJsonExport_CarriesSessionsBuiltWorkoutsAndRunsOfPlans()
    {
        using var db = new DatabaseContext(useInMemory: true);
        var service = new WorkoutService(db, WorkoutCatalog.LoadEmbedded(), new ProfileService(db));
        await service.SaveSessionAsync(Session(new DateTime(2026, 12, 7), workoutId: "legs-glutes"));
        await service.SaveCustomWorkoutAsync(new CustomWorkout { Name = "Ранкове коло", Exercises = ["squat"] });
        await service.StartPlanAsync("three-months", WorkoutPlanProgress.DefaultTrainingDays(3), new DateTime(2026, 12, 7));

        var json = await new ExportService(db, new Mock<IFileSystemService>().Object, new Mock<IShareService>().Object)
            .BuildAsync(ExportFormat.Json);

        json.Should().Contain("\"workout_sessions\"").And.Contain("legs-glutes");
        json.Should().Contain("\"custom_workouts\"").And.Contain("Ранкове коло");
        json.Should().Contain("\"workout_plan_progress\"").And.Contain("three-months");
    }

    [Fact]
    public async Task TheBackupCopy_CarriesThem_AndTheyReadBackFromIt()
    {
        var copy = Path.Combine(_dir, "copy.db");
        var day = new DateTime(2026, 12, 7);
        Guid runId;
        using (var db = new DatabaseContext(Path.Combine(_dir, "diary.db"), keyProvider: new FixedKey()))
        {
            var service = new WorkoutService(db, WorkoutCatalog.LoadEmbedded(), new ProfileService(db));
            var run = await service.StartPlanAsync("month", WorkoutPlanProgress.DefaultTrainingDays(3), day);
            runId = run.Run.Id;
            var session = Session(day, "easy-start");
            session.PlanRunId = runId;
            session.PlanDayIndex = 0;
            session.Rating = WorkoutRating.JustRight;
            await service.SaveSessionAsync(session);
            await service.SaveCustomWorkoutAsync(new CustomWorkout { Name = "Коло", Exercises = ["squat", "plank"] });

            // The same call the backup and the scheduled copy make. (The copy for iCloud leaves out
            // what Apple Health gave: CloudCopyTests.)
            db.ExportTo(copy, "backup-key");
        }

        // The copy holds the three collections...
        var candidate = Path.Combine(_dir, "candidate.db");
        using (var exported = new LiteDatabase(new ConnectionString { Filename = copy, Password = "backup-key" }))
        {
            exported.GetCollectionNames().Should().Contain(new[]
            {
                DatabaseConstants.WorkoutSessionsCollection,
                DatabaseConstants.CustomWorkoutsCollection,
                DatabaseConstants.WorkoutPlanProgressCollection
            });

            // ...and is re-keyed for the device, as a restore does before it swaps the file in.
            using var rekeyed = new LiteDatabase(new ConnectionString { Filename = candidate, Password = new FixedKey().GetOrCreateKey() });
            EncryptedLiteDatabaseFactory.CopyAllCollections(exported, rekeyed);
        }

        // Restored: the copy takes the place of a diary that has none of it.
        using var restored = new DatabaseContext(Path.Combine(_dir, "restored.db"), keyProvider: new FixedKey());
        restored.ReplaceDatabaseFile(candidate);

        var after = new WorkoutService(restored, WorkoutCatalog.LoadEmbedded(), new ProfileService(restored));
        var read = (await after.GetSessionsAsync()).Should().ContainSingle().Subject;
        read.Date.Should().Be(day);
        read.WorkoutId.Should().Be("easy-start");
        read.Rating.Should().Be(WorkoutRating.JustRight);
        (await after.GetCustomWorkoutsAsync()).Should().ContainSingle().Which.Exercises.Should().Equal("squat", "plank");
        var plan = (await after.GetActivePlanAsync())!;
        plan.Run.Id.Should().Be(runId);
        plan.DaysDone.Should().Equal(0);
        (await after.GetSessionsAsync(day, day)).Should().ContainSingle("the day index was rebuilt on the restored file");
    }
}
