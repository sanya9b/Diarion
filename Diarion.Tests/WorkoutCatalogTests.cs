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
    public void Workouts_AreTheSevenOfTheSpec()
    {
        Catalog.Workouts.Select(w => w.Id).Should().Equal(
            "classic-circuit", "easy-start", "full-body-quiet", "core", "legs-glutes", "upper-body", "cardio");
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
    public void ClassicCircuit_OffersTheFullCircle_AndNoOtherWorkoutDoes()
    {
        Catalog.Workouts.Where(w => w.FullCircle).Select(w => w.Id).Should().Equal("classic-circuit");
    }

    [Fact]
    public void PlanDays_AskForADurationOnOffer_OrForTheFullCircle_NeverBoth()
    {
        var days = Catalog.Plans.SelectMany(p => p.Weeks).SelectMany(w => w.Days).ToList();

        days.Where(d => d.FullCircle).Should().NotBeEmpty()
            .And.OnlyContain(d => d.Minutes == 0 && Catalog.FindWorkout(d.Workout)!.FullCircle);
        days.Where(d => !d.FullCircle).Should().OnlyContain(d => Catalog.Timing.DurationsMinutes.Contains(d.Minutes));
        // Seven minutes of the classic circuit are ten exercises of twelve: no plan asks for that
        // (owner, 2026-12-07), such a day is the full circle.
        days.Should().NotContain(d => d.Workout == "classic-circuit" && d.Minutes == 7);
    }

    [Fact]
    public void PlanDay_BecomesTheOptionsOfItsSession()
    {
        var minutes = new WorkoutPlanDay { Workout = "core", Minutes = 10 }.ToOptions(warmup: true, stretch: false);
        var circle = new WorkoutPlanDay { Workout = "classic-circuit", FullCircle = true }.ToOptions(warmup: false, stretch: true);

        minutes.Should().Be(new WorkoutOptions { DurationMinutes = 10, Warmup = true });
        circle.Should().Be(new WorkoutOptions { FullCircle = true, Stretch = true });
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
    public void Timing_OffersTheFourDurations_AndTwoMinuteBlocks()
    {
        Catalog.Timing.DurationsMinutes.Should().Equal(5, 7, 10, 15);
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
    public void Parse_RefusesTwoTrialWorkouts()
    {
        var json = Mutate(root => Workout(root, "core")["trial"] = true);

        Refused(json).Should().Contain("trial");
    }

    [Fact]
    public void Parse_RefusesAPlanThatNamesAMissingWorkoutOrADurationNotOnOffer()
    {
        var json = Mutate(root =>
        {
            var day = root["plans"]![0]!["weeks"]![0]!["days"]![0]!;
            day["workout"] = "no-such-workout";
            day["minutes"] = 6;
        });

        Refused(json).Should().Contain("no-such-workout").And.Contain("6 minutes");
    }

    [Fact]
    public void Parse_RefusesAPlanDayThatAsksForTheFullCircleOfAWorkoutWithoutOne()
    {
        var json = Mutate(root =>
        {
            var day = root["plans"]![0]!["weeks"]![0]!["days"]![0]!.AsObject();
            day.Remove("minutes");
            day["fullCircle"] = true;
        });

        Refused(json).Should().Contain("easy-start").And.Contain("does not offer one");
    }

    [Fact]
    public void Parse_RefusesAPlanDayThatAsksForTheFullCircleAndForMinutes()
    {
        var json = Mutate(root =>
        {
            var day = root["plans"]!.AsArray().SelectMany(p => p!["weeks"]!.AsArray())
                .SelectMany(w => w!["days"]!.AsArray()).First(d => (bool?)d!["fullCircle"] == true)!;
            day["minutes"] = 7;
        });

        Refused(json).Should().Contain("at once");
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
