using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Workouts;
using FluentAssertions;
using LiteDB;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The weights of the workouts by sets (spec 22, R19, "weight with history"): what a weight may
/// be, what is read out of the rows, and the collection <c>workout_loads</c> in the diary, added
/// beside everything that was there.
/// </summary>
public class WorkoutLoadTests : IDisposable
{
    private static readonly DateTime Monday = new(2026, 12, 7);

    private readonly CultureInfo? _previousCulture = AppResources.Culture;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "diarion_loads_" + Guid.NewGuid().ToString("N"));
    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly WorkoutLoadService _service;

    public WorkoutLoadTests()
    {
        AppResources.Culture = new CultureInfo("uk");
        Directory.CreateDirectory(_dir);
        _service = new WorkoutLoadService(_db);
    }

    public void Dispose()
    {
        AppResources.Culture = _previousCulture;
        _db.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch { /* best-effort */ }
    }

    private sealed class FixedKey : IEncryptionKeyProvider
    {
        public string GetOrCreateKey() => "loads-test-key";
    }

    /// <summary>A session's row: the exercise in three sets with these weights, at seven in the evening of the day.</summary>
    private static WorkoutLoadRecord Lifted(DateTime day, string exerciseId, params double[] weights) => new()
    {
        Id = Guid.NewGuid(),
        Date = day,
        StartedAt = day.Date.AddHours(19),
        WorkoutId = SetWorkouts.DumbbellFullBody,
        Sets = weights
            .Select((kg, index) => new WorkoutLoadSet { ExerciseId = exerciseId, Number = index + 1, Amount = 12, WeightKg = kg })
            .ToList()
    };

    // ---- What a weight may be ----------------------------------------------------

    [Theory]
    [InlineData(8, 8)]
    [InlineData(7.5, 7.5)]
    [InlineData(7.6, 7.5)]
    [InlineData(7.63, 7.75)]
    [InlineData(1.25, 1.25)]
    [InlineData(500, 300)]
    public void AWeight_IsKeptToAQuarterOfAKilogram_AndNeverAboveTheMost(double given, double kept)
    {
        WorkoutLoads.Normalize(given).Should().Be(kept);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.1)]
    [InlineData(-4.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void NothingZeroAndWhatIsNoNumber_AreNoWeight(double given)
    {
        WorkoutLoads.Normalize(given).Should().BeNull();
        WorkoutLoads.Normalize(null).Should().BeNull();
    }

    [Theory]
    [InlineData("8", 8.0)]
    [InlineData("7,5", 7.5)]
    [InlineData("7.5", 7.5)]
    [InlineData(" 12,25 ", 12.25)]
    public void WhatIsTyped_ReadsWithACommaOrADot(string typed, double kept)
    {
        WorkoutLoads.TryParse(typed, out var kg).Should().BeTrue();
        kg.Should().Be(kept);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0")]
    [InlineData(null)]
    public void AnEmptyFieldAndAZero_AreAnAnswer_NoWeight(string? typed)
    {
        WorkoutLoads.TryParse(typed, out var kg).Should().BeTrue();
        kg.Should().BeNull();
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("7,5 кг")]
    [InlineData("-3")]
    [InlineData("1e3")]
    public void WhatIsNotANumber_IsNoAnswerAtAll(string typed)
    {
        WorkoutLoads.TryParse(typed, out var kg).Should().BeFalse();
        kg.Should().BeNull();
    }

    [Fact]
    public void AStep_IsHalfAKilogram_AndBelowTheLightestThereIsNoWeight()
    {
        WorkoutLoads.Stepped(8, 1).Should().Be(8.5);
        WorkoutLoads.Stepped(8, -1).Should().Be(7.5);
        WorkoutLoads.Stepped(null, 1).Should().Be(0.5);
        WorkoutLoads.Stepped(0.5, -1).Should().BeNull();
        WorkoutLoads.Stepped(null, -1).Should().BeNull();
        WorkoutLoads.Stepped(WorkoutLoads.MaxKg, 1).Should().Be(WorkoutLoads.MaxKg);
    }

    [Fact]
    public void WhatWasLiftedInASession_IsItsExercisesInTheOrderTheyWereDone_EachWithItsSetsThatHadAWeight()
    {
        var record = new WorkoutLoadRecord
        {
            Id = Guid.NewGuid(),
            Date = Monday,
            StartedAt = Monday.AddHours(19),
            WorkoutId = SetWorkouts.BarbellFullBody,
            Sets =
            [
                new WorkoutLoadSet { ExerciseId = "barbell-squat", Number = 2, Amount = 10, WeightKg = 42.6 },
                new WorkoutLoadSet { ExerciseId = "barbell-squat", Number = 1, Amount = 10, WeightKg = 40 },
                new WorkoutLoadSet { ExerciseId = "barbell-row", Number = 1, Amount = 8, WeightKg = 30 },
                new WorkoutLoadSet { ExerciseId = "barbell-row", Number = 2, Amount = 8, WeightKg = 0 },
                new WorkoutLoadSet { ExerciseId = "barbell-curl", Number = 1, Amount = 12, WeightKg = 0 }
            ]
        };

        var lifted = WorkoutLoads.Exercises(record);

        lifted.Select(exercise => exercise.ExerciseId).Should().Equal("barbell-squat", "barbell-row");
        lifted[0].Sets.Select(set => (set.Number, set.Amount, set.WeightKg)).Should().Equal((1, 10, 40.0), (2, 10, 42.5));
        lifted[1].Sets.Should().ContainSingle().Which.WeightKg.Should().Be(30);
        WorkoutLoads.Exercises(new WorkoutLoadRecord()).Should().BeEmpty("a row without a set names no exercise");
    }

    [Fact]
    public void AStepOfABarbell_IsAPairOfTheLightestPlates()
    {
        WorkoutLoads.StepOf(barbell: true).Should().Be(2.5);
        WorkoutLoads.StepOf(barbell: false).Should().Be(WorkoutLoads.StepKg);

        WorkoutLoads.Stepped(40, 1, WorkoutLoads.BarbellStepKg).Should().Be(42.5);
        WorkoutLoads.Stepped(40, -1, WorkoutLoads.BarbellStepKg).Should().Be(37.5);
        WorkoutLoads.Stepped(2.5, -1, WorkoutLoads.BarbellStepKg).Should().BeNull();
        WorkoutLoads.Stepped(1, -1, WorkoutLoads.BarbellStepKg).Should().BeNull("below the lightest there is no weight");
    }

    // ---- What is read out of the rows ----------------------------------------------

    [Fact]
    public void TheLastWeight_IsTheLastSetOfTheLatestSession_WhateverOrderTheRowsComeIn()
    {
        var rows = new[]
        {
            Lifted(Monday.AddDays(2), "goblet-squat", 8, 8, 10),
            Lifted(Monday, "goblet-squat", 6, 6, 6),
            Lifted(Monday, "dumbbell-row", 12, 12, 12)
        };

        var last = WorkoutLoads.LastWeights(rows);

        last.Should().HaveCount(2);
        last["goblet-squat"].Should().Be(10);
        last["dumbbell-row"].Should().Be(12);
        WorkoutLoads.LastWeights([]).Should().BeEmpty();
    }

    [Fact]
    public void TheHistory_IsTheHeaviestSetOfEveryDay_OldestFirst()
    {
        var rows = new[]
        {
            Lifted(Monday.AddDays(4), "goblet-squat", 10, 10, 8),
            Lifted(Monday, "goblet-squat", 6, 8, 6),
            Lifted(Monday.AddDays(2), "dumbbell-row", 12, 12, 12),
            // Two sessions of one day are one point: the heavier.
            Lifted(Monday, "goblet-squat", 7, 7, 7)
        };

        WorkoutLoads.History(rows, "goblet-squat").Should().Equal(
            new WorkoutLoadPoint(Monday, 8),
            new WorkoutLoadPoint(Monday.AddDays(4), 10));
        WorkoutLoads.History(rows, "dumbbell-curl").Should().BeEmpty();
    }

    [Fact]
    public void TheSessionsOfAnExercise_ComeLatestFirst_EachWithTheWeightOfItsSetsInOrder()
    {
        var rows = new[]
        {
            Lifted(Monday, "goblet-squat", 6, 6, 8),
            Lifted(Monday.AddDays(3), "goblet-squat", 8, 8, 10),
            Lifted(Monday.AddDays(1), "dumbbell-row", 12, 12, 12)
        };

        var days = WorkoutLoads.Sessions(rows, "goblet-squat");

        days.Select(day => day.Date).Should().Equal(Monday.AddDays(3), Monday);
        days[0].Weights.Should().Equal(8, 8, 10);
        days[1].Weights.Should().Equal(6, 6, 8);
    }

    [Fact]
    public void TheRowOfASession_HoldsOnlyTheSetsThatWereDoneWithAWeight()
    {
        var plan = SetWorkoutPlanner.Plan(SetWorkouts.Find(SetWorkouts.DumbbellLowerCore)!, WorkoutLevel.Beginner);
        var session = SetWorkoutSessions.RecordOf(
            plan, 5, new DateTimeOffset(Monday.AddHours(19)), new DateTimeOffset(Monday.AddHours(19).AddMinutes(9)));

        // Five sets done: the goblet squats with a weight in two of three, the lunges without.
        var row = WorkoutLoads.RecordOf(session, plan.Sets, [12, 12, 12, 16, 16], [8, null, 8.5, null, null])!;

        row.Id.Should().Be(session.Id);
        row.Date.Should().Be(Monday);
        row.WorkoutId.Should().Be(SetWorkouts.DumbbellLowerCore);
        row.Sets.Select(set => (set.ExerciseId, set.Number, set.Amount, set.WeightKg)).Should().Equal(
            ("goblet-squat", 1, 12, 8.0),
            ("goblet-squat", 3, 12, 8.5));

        // A session without a single weight leaves no row.
        WorkoutLoads.RecordOf(session, plan.Sets, [12, 12], [null, null]).Should().BeNull();
    }

    [Theory]
    [InlineData("uk", "8 кг", "7,5 кг", "8 · 8 · 10,25 кг")]
    [InlineData("en", "8 kg", "7.5 kg", "8 · 8 · 10.25 kg")]
    public void TheWords_WriteTheNumberAsTheLanguageDoes_WithoutNeedlessZeros(
        string language, string whole, string half, string sets)
    {
        AppResources.Culture = new CultureInfo(language);

        WorkoutLoadText.Weight(8).Should().Be(whole);
        WorkoutLoadText.Weight(7.5).Should().Be(half);
        WorkoutLoadText.Weights([8, 8, 10.25]).Should().Be(sets);
    }

    // ---- The collection ---------------------------------------------------------

    [Fact]
    public async Task SaveAsync_KeepsOneRowPerSession_AndASecondWriteReplacesTheFirst()
    {
        var row = Lifted(Monday, "goblet-squat", 6, 6, 6);
        await _service.SaveAsync(row);

        row.Sets[2].WeightKg = 8;
        await _service.SaveAsync(row);

        var kept = (await _service.GetAllAsync()).Should().ContainSingle().Subject;
        kept.Id.Should().Be(row.Id);
        kept.Date.Should().Be(Monday);
        kept.Sets.Select(set => set.WeightKg).Should().Equal(6, 6, 8);
    }

    [Fact]
    public async Task ARowWithoutSets_IsNotWritten_AndTakesAwayTheOneThatStood()
    {
        var row = Lifted(Monday, "goblet-squat", 6);
        await _service.SaveAsync(row);

        row.Sets.Clear();
        await _service.SaveAsync(row);
        await _service.SaveAsync(new WorkoutLoadRecord { Id = Guid.NewGuid(), Date = Monday });

        (await _service.GetAllAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task GetAllAsync_GivesTheRowsOldestFirst()
    {
        await _service.SaveAsync(Lifted(Monday.AddDays(5), "goblet-squat", 10));
        await _service.SaveAsync(Lifted(Monday, "goblet-squat", 6));
        await _service.SaveAsync(Lifted(Monday.AddDays(2), "goblet-squat", 8));

        (await _service.GetAllAsync()).Select(row => row.Date)
            .Should().Equal(Monday, Monday.AddDays(2), Monday.AddDays(5));
    }

    [Fact]
    public async Task ASessionDeleted_TakesItsWeightsWithIt_AndLeavesTheOthers()
    {
        var catalog = WorkoutCatalog.LoadEmbedded();
        var workouts = new WorkoutService(_db, catalog, new ProfileService(_db));
        var plan = SetWorkoutPlanner.Plan(SetWorkouts.Find(SetWorkouts.DumbbellFullBody)!, WorkoutLevel.Beginner);
        var first = SetWorkoutSessions.RecordOf(
            plan, 3, new DateTimeOffset(Monday.AddHours(19)), new DateTimeOffset(Monday.AddHours(19).AddMinutes(5)));
        var second = SetWorkoutSessions.RecordOf(
            plan, 3, new DateTimeOffset(Monday.AddDays(2).AddHours(19)), new DateTimeOffset(Monday.AddDays(2).AddHours(19).AddMinutes(5)));
        await workouts.SaveSessionAsync(first);
        await workouts.SaveSessionAsync(second);
        await _service.SaveAsync(WorkoutLoads.RecordOf(first, plan.Sets, [12, 12, 12], [6, 6, 6])!);
        await _service.SaveAsync(WorkoutLoads.RecordOf(second, plan.Sets, [12, 12, 12], [8, 8, 8])!);

        (await workouts.DeleteSessionAsync(first.Id)).Should().BeTrue();

        (await _service.GetAllAsync()).Should().ContainSingle().Which.Id.Should().Be(second.Id);
    }

    // ---- The collection travels with the diary ------------------------------------

    [Fact]
    public void TheSchema_ListsTheCollection()
    {
        DatabaseSchema.Collections.Should().Contain(
            new DatabaseSchema.Collection("workout_loads", typeof(WorkoutLoadRecord)));
    }

    [Fact]
    public async Task TheJsonExport_CarriesTheWeights()
    {
        var row = Lifted(Monday, "dumbbell-floor-press", 12.5, 12.5, 15);
        await _service.SaveAsync(row);

        var json = await new ExportService(_db, new Mock<IFileSystemService>().Object, new Mock<IShareService>().Object)
            .BuildAsync(ExportFormat.Json);

        json.Should().Contain("\"workout_loads\"").And.Contain("dumbbell-floor-press").And.Contain(row.Id.ToString());
    }

    [Fact]
    public async Task TheBackupCopy_CarriesThem_AndTheyReadBackFromIt()
    {
        var copy = Path.Combine(_dir, "copy.db");
        var row = Lifted(Monday, "goblet-squat", 8, 8, 10);
        using (var db = new DatabaseContext(Path.Combine(_dir, "diary.db"), keyProvider: new FixedKey()))
        {
            await new WorkoutLoadService(db).SaveAsync(row);

            // The same call the backup and the scheduled copy make.
            db.ExportTo(copy, "backup-key");
        }

        var candidate = Path.Combine(_dir, "candidate.db");
        using (var exported = new LiteDatabase(new ConnectionString { Filename = copy, Password = "backup-key" }))
        {
            exported.GetCollectionNames().Should().Contain(DatabaseConstants.WorkoutLoadsCollection);

            // Re-keyed for the device, as a restore does before it swaps the file in.
            using var rekeyed = new LiteDatabase(new ConnectionString { Filename = candidate, Password = new FixedKey().GetOrCreateKey() });
            EncryptedLiteDatabaseFactory.CopyAllCollections(exported, rekeyed);
        }

        using var restored = new DatabaseContext(Path.Combine(_dir, "restored.db"), keyProvider: new FixedKey());
        restored.ReplaceDatabaseFile(candidate);

        var read = (await new WorkoutLoadService(restored).GetAllAsync()).Should().ContainSingle().Subject;
        read.Id.Should().Be(row.Id);
        read.Date.Should().Be(Monday);
        read.Sets.Select(set => (set.ExerciseId, set.Number, set.WeightKg)).Should().Equal(
            ("goblet-squat", 1, 8.0), ("goblet-squat", 2, 8.0), ("goblet-squat", 3, 10.0));
    }

    [Fact]
    public void ClearingTheDiary_TakesTheWeightsToo()
    {
        _db.GetCollection<WorkoutLoadRecord>(DatabaseConstants.WorkoutLoadsCollection)
            .Insert(Lifted(Monday, "goblet-squat", 8));

        _db.DropAllData();

        _db.GetCollection<WorkoutLoadRecord>(DatabaseConstants.WorkoutLoadsCollection).Count().Should().Be(0);
    }
}
