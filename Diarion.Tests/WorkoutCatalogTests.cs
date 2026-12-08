using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Diarion.Models.Workouts;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The catalogue the app ships (spec 22, R1) and the checks that refuse a broken one. The numbers
/// here are the spec's: 38 exercises, seven workouts, three plans, the level table of D2.
/// </summary>
public class WorkoutCatalogTests
{
    private static readonly WorkoutCatalog Catalog = WorkoutCatalog.LoadEmbedded();

    [Fact]
    public void ShippedCatalogue_LoadsAtTheCurrentSchema()
    {
        Catalog.SchemaVersion.Should().Be(WorkoutCatalogData.CurrentSchemaVersion);
    }

    [Fact]
    public void Library_HasTheThirtyEightExercisesOfTheSpec_NumberedInOrder()
    {
        var library = Catalog.Exercises.Where(e => !e.VariantOnly).ToList();

        library.Select(e => e.Number).Should().Equal(Enumerable.Range(1, 38));
        library.Select(e => e.Id).Should().OnlyHaveUniqueItems();
        Catalog.Exercises.Where(e => e.VariantOnly).Select(e => e.Id).Should().Equal("burpee-no-jump");
        Catalog.Exercises.Where(e => e.VariantOnly).Should().OnlyContain(e => e.Number == 0);
    }

    [Theory]
    [InlineData(ExerciseGroup.Cardio, 6)]
    [InlineData(ExerciseGroup.Legs, 7)]
    [InlineData(ExerciseGroup.Upper, 6)]
    [InlineData(ExerciseGroup.Core, 9)]
    [InlineData(ExerciseGroup.Warmup, 4)]
    [InlineData(ExerciseGroup.Stretch, 6)]
    public void Library_GroupsAreTheSizesOfTheSpecTable(ExerciseGroup group, int expected)
    {
        Catalog.Exercises.Count(e => !e.VariantOnly && e.Group == group).Should().Be(expected);
    }

    [Fact]
    public void ClassicCircuit_IsTheTwelveExercisesMarkedForPhaseB_AndTheOnlyTrial()
    {
        var classic = Catalog.FindWorkout("classic-circuit");

        classic.Should().NotBeNull();
        classic!.Exercises.Select(id => Catalog.Exercise(id).Number)
            .Should().BeEquivalentTo([1, 2, 4, 7, 9, 12, 14, 17, 18, 20, 21, 22]);
        Catalog.Workouts.Where(w => w.Trial).Select(w => w.Id).Should().Equal("classic-circuit");
    }

    [Fact]
    public void Workouts_AreTheSevenOfTheSpec_AndTheTwoPublicPrograms()
    {
        Catalog.Workouts.Select(w => w.Id).Should().Equal(
            "classic-circuit", "easy-start", "full-body-quiet", "core", "legs-glutes", "upper-body", "cardio",
            "intervals-20-10", "core-stability");
    }

    [Fact]
    public void Featured_AreTheWorkoutsTheScreenOffers_InItsOrder()
    {
        Catalog.FeaturedWorkouts.Select(w => w.Id).Should().Equal("classic-circuit", "intervals-20-10", "core-stability");
    }

    [Fact]
    public void TheIntervals_AreEightDifferentBoutsOfTwentyAndTen()
    {
        var intervals = Catalog.FindWorkout("intervals-20-10")!;

        intervals.Exercises.Should().Equal(
            "jumping-jacks", "jump-squat", "high-knees", "forward-lunges",
            "mountain-climbers", "push-up", "plank", "crunches");
        intervals.HasOwnDurations.Should().BeTrue();
        intervals.WorkSeconds.Should().Be(20);
        intervals.RestSeconds.Should().Be(10);
        intervals.Quiet.Should().BeFalse();
    }

    [Fact]
    public void CoreStability_IsFiveQuietExercises_PacedByTheLevel()
    {
        var core = Catalog.FindWorkout("core-stability")!;

        core.Exercises.Should().Equal("crunches", "side-plank", "bird-dog", "glute-bridge", "leg-raises");
        core.Quiet.Should().BeTrue();
        core.HasOwnDurations.Should().BeFalse();
        core.Exercises.Select(Catalog.Exercise).Should().OnlyContain(
            e => e.Easier == null && e.Harder == null, "no level may swap in an exercise the figure cannot show");
    }

    [Fact]
    public void NoWorkout_ListsAnExerciseTwice()
    {
        // The owner's word of 2026-12-08: a repeated exercise does not read as a sequence. A
        // workout the person builds may still repeat one; the ones the app ships do not.
        foreach (var workout in Catalog.Workouts)
        {
            workout.Exercises.Should().OnlyHaveUniqueItems($"'{workout.Id}' is done once through");
        }
    }

    [Fact]
    public void TheClassicCircuit_TakesTheFourPartsOfTheBodyInTurn_ThreeTimes()
    {
        // What makes its order a sequence, and what the list on the screen says row by row.
        var groups = Catalog.FindWorkout("classic-circuit")!.Exercises.Select(id => Catalog.Exercise(id).Group).ToList();

        groups.Should().Equal(Enumerable.Repeat(
            new[] { ExerciseGroup.Cardio, ExerciseGroup.Legs, ExerciseGroup.Upper, ExerciseGroup.Core }, 3).SelectMany(g => g));
    }

    [Theory]
    [InlineData("start", 4, 3)]
    [InlineData("full-body", 6, 4)]
    [InlineData("strong-core", 4, 3)]
    public void Plans_HaveTheWeeksAndDaysOfTheSpec(string id, int weeks, int daysPerWeek)
    {
        var plan = Catalog.FindPlan(id);

        plan.Should().NotBeNull();
        plan!.Weeks.Should().HaveCount(weeks);
        plan.Weeks.Should().OnlyContain(w => w.Days.Count == daysPerWeek);
    }

    [Fact]
    public void PlanDays_NameAWorkoutAndNothingElse()
    {
        // No minutes and no "full circle": a day is its workout once through, like any other session.
        var days = JsonNode.Parse(WorkoutCatalog.ReadEmbeddedJson())!["plans"]!.AsArray()
            .SelectMany(p => p!["weeks"]!.AsArray()).SelectMany(w => w!["days"]!.AsArray()).ToList();

        days.Should().NotBeEmpty().And.OnlyContain(d => d!.AsObject().Count == 1 && d["workout"] != null);
    }

    [Theory]
    [InlineData(WorkoutLevel.Beginner, 20, 20)]
    [InlineData(WorkoutLevel.Intermediate, 30, 10)]
    [InlineData(WorkoutLevel.Advanced, 40, 10)]
    public void Levels_AreTheTableOfD2(WorkoutLevel level, int work, int rest)
    {
        var timing = Catalog.TimingFor(level);

        timing.WorkSeconds.Should().Be(work);
        timing.RestSeconds.Should().Be(rest);
    }

    [Fact]
    public void Timing_HasTenSecondsToGetReady_AndTwoMinuteBlocks()
    {
        Catalog.Timing.PrepareSeconds.Should().Be(10);
        Catalog.Timing.BlockSeconds.Should().Be(120);
        Catalog.WarmupExercises.Should().OnlyContain(id => Catalog.Exercise(id).Group == ExerciseGroup.Warmup);
        Catalog.StretchExercises.Should().OnlyContain(id => Catalog.Exercise(id).Group == ExerciseGroup.Stretch);
    }

    [Theory]
    [InlineData("squat", "jump-squat")]
    [InlineData("knee-push-up", "push-up")]
    [InlineData("burpee-no-jump", "burpee")]
    public void Variants_PointAtEachOther(string easier, string harder)
    {
        Catalog.Exercise(easier).Harder.Should().Be(harder);
        Catalog.Exercise(harder).Easier.Should().Be(easier);
    }

    [Fact]
    public void ExercisesHeldOnEachSide_AreTheTwoOfTheSpec()
    {
        Catalog.Exercises.Where(e => e.Sides == ExerciseSides.Each).Select(e => e.Id)
            .Should().BeEquivalentTo(["side-plank", "hip-flexor-stretch"]);
    }

    [Fact]
    public void Exercise_ThrowsForAnUnknownId_AndFindReturnsNull()
    {
        var act = () => Catalog.Exercise("no-such-exercise");

        act.Should().Throw<KeyNotFoundException>();
        Catalog.FindExercise("no-such-exercise").Should().BeNull();
        Catalog.FindWorkout("no-such-workout").Should().BeNull();
        Catalog.FindPlan("no-such-plan").Should().BeNull();
    }

    // ---- A broken file is refused whole ------------------------------------

    [Fact]
    public void Parse_RefusesAWorkoutThatNamesAMissingExercise()
    {
        var json = Mutate(root => root["workouts"]![0]!["exercises"]!.AsArray().Add("no-such-exercise"));

        Refused(json).Should().Contain("no-such-exercise");
    }

    [Fact]
    public void Parse_RefusesAVariantThatDoesNotPointBack()
    {
        var json = Mutate(root => Exercise(root, "jump-squat").Remove("easier"));

        Refused(json).Should().Contain("squat").And.Contain("name it back");
    }

    [Fact]
    public void Parse_RefusesAQuietWorkoutWithAJump()
    {
        var json = Mutate(root => Workout(root, "easy-start")["exercises"]!.AsArray().Add("jumping-jacks"));

        Refused(json).Should().Contain("easy-start").And.Contain("jumping-jacks");
    }

    [Fact]
    public void Parse_RefusesAWorkoutWithAnExerciseAndItsOwnVariant()
    {
        var json = Mutate(root => Workout(root, "upper-body")["exercises"]!.AsArray().Add("knee-push-up"));

        Refused(json).Should().Contain("upper-body").And.Contain("variant");
    }

    [Fact]
    public void Parse_RefusesAFeaturedListThatNamesAMissingWorkout_OrOneTwice()
    {
        Refused(Mutate(root => root["featured"]!.AsArray().Add("no-such-workout")))
            .Should().Contain("featured").And.Contain("no-such-workout");
        Refused(Mutate(root => root["featured"]!.AsArray().Add("classic-circuit")))
            .Should().Contain("featured").And.Contain("twice");
    }

    [Fact]
    public void ACatalogueThatFeaturesNothing_OffersItsTrialWorkout()
    {
        var json = Mutate(root => root.AsObject().Remove("featured"));

        WorkoutCatalog.Parse(json).FeaturedWorkouts.Select(w => w.Id).Should().Equal("classic-circuit");
    }

    [Fact]
    public void Parse_RefusesOwnDurationsThatAreHalfThere_OrNotPositive()
    {
        Refused(Mutate(root => Workout(root, "intervals-20-10").Remove("restSeconds")))
            .Should().Contain("intervals-20-10").And.Contain("only one");
        Refused(Mutate(root => Workout(root, "intervals-20-10")["workSeconds"] = 0))
            .Should().Contain("intervals-20-10").And.Contain("positive");
    }

    [Fact]
    public void Parse_RefusesTwoTrialWorkouts()
    {
        var json = Mutate(root => Workout(root, "core")["trial"] = true);

        Refused(json).Should().Contain("trial");
    }

    [Fact]
    public void Parse_RefusesAPlanThatNamesAMissingWorkout()
    {
        var json = Mutate(root => root["plans"]![0]!["weeks"]![0]!["days"]![0]!["workout"] = "no-such-workout");

        Refused(json).Should().Contain("no-such-workout");
    }

    [Fact]
    public void Parse_RefusesAnotherSchema_WithoutGuessingAtTheRest()
    {
        var json = Mutate(root => root["schemaVersion"] = WorkoutCatalogData.CurrentSchemaVersion + 1);

        Refused(json).Should().Contain("schema");
    }

    [Fact]
    public void Parse_RefusesTextThatIsNotACatalogue()
    {
        Refused("{ \"schemaVersion\": 1 }").Should().Contain("not readable");
        Refused("not json at all").Should().Contain("not readable");
    }

    private static string Mutate(Action<JsonNode> change)
    {
        var root = JsonNode.Parse(WorkoutCatalog.ReadEmbeddedJson())!;
        change(root);
        return root.ToJsonString();
    }

    private static JsonObject Exercise(JsonNode root, string id) =>
        root["exercises"]!.AsArray().Select(e => e!.AsObject()).Single(e => (string?)e["id"] == id);

    private static JsonObject Workout(JsonNode root, string id) =>
        root["workouts"]!.AsArray().Select(w => w!.AsObject()).Single(w => (string?)w["id"] == id);

    private static string Refused(string json)
    {
        var act = () => WorkoutCatalog.Parse(json);
        return act.Should().Throw<InvalidDataException>().Which.Message;
    }
}
