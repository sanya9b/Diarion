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
/// here are the spec's: 55 exercises, sixteen workouts, six plans, the level table of D2.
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
    public void Library_HasTheHundredAndTwelveExercisesOfTheSpec_NumberedInOrder()
    {
        var library = Catalog.Exercises.Where(e => !e.VariantOnly).ToList();

        // Eighty-nine that need nothing, the five of the bar and the dip bars, the nine with
        // dumbbells, the nine with a barbell.
        library.Select(e => e.Number).Should().Equal(Enumerable.Range(1, 112));
        library.Select(e => e.Id).Should().OnlyHaveUniqueItems();
        Catalog.Exercises.Where(e => e.VariantOnly).Select(e => e.Id).Should().Equal("burpee-no-jump");
        Catalog.Exercises.Where(e => e.VariantOnly).Should().OnlyContain(e => e.Number == 0);
    }

    [Theory]
    [InlineData(ExerciseGroup.Cardio, 15)]
    [InlineData(ExerciseGroup.Legs, 26)]
    [InlineData(ExerciseGroup.Upper, 25)]
    [InlineData(ExerciseGroup.Core, 25)]
    [InlineData(ExerciseGroup.Warmup, 11)]
    [InlineData(ExerciseGroup.Stretch, 10)]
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
    public void Workouts_AreTheSevenOfTheSpec_TheFourPublicPrograms_TheTenOfTheGoalPlans_AndTheEnergyBoost()
    {
        Catalog.Workouts.Select(w => w.Id).Should().Equal(
            "classic-circuit", "easy-start", "full-body-quiet", "core", "legs-glutes", "upper-body", "cardio",
            "intervals-20-10", "core-stability", "eleven-minutes", "daily-16",
            "abs-floor", "glutes-start", "glutes-thighs", "glutes-power", "cardio-quiet",
            "abs-planks", "cardio-circuit",
            "abs-hard", "intervals-30-30", "intervals-40-20",
            "energy-boost");
    }

    [Fact]
    public void Featured_AreTheWorkoutsTheScreenOffers_InItsOrder()
    {
        // A program of the goal plans stands beside the one it is akin to: the abs after the
        // core, the glutes after the legs, the quiet cardio after the cardio. The two long interval
        // programs close the cardio, and with it the list: they are the hardest there is. The
        // energy boost, the lightest there is, stands beside the easy start.
        Catalog.FeaturedWorkouts.Select(w => w.Id).Should().Equal(
            "classic-circuit", "intervals-20-10", "core-stability", "eleven-minutes", "daily-16",
            "easy-start", "energy-boost", "full-body-quiet", "core", "abs-floor", "abs-planks", "abs-hard",
            "legs-glutes", "glutes-start", "glutes-thighs", "glutes-power", "upper-body", "cardio", "cardio-quiet",
            "cardio-circuit", "intervals-30-30", "intervals-40-20");
    }

    [Fact]
    public void TheProgramsOfTheGoalPlans_AreTheirExercises_InTheirOrder()
    {
        Exercises("abs-floor").Should().Equal(
            "dead-bug", "crunches", "reverse-crunch", "side-crunch", "flutter-kicks", "russian-twists", "side-plank", "plank");
        Exercises("glutes-start").Should().Equal(
            "squat", "reverse-lunges", "glute-bridge", "side-lying-leg-raise", "donkey-kicks", "fire-hydrant", "bird-dog");
        Exercises("glutes-thighs").Should().Equal(
            "sumo-squat", "split-squat", "side-lunges", "single-leg-glute-bridge", "side-lying-leg-raise",
            "straight-leg-kickback", "fire-hydrant", "back-extension");
        Exercises("glutes-power").Should().Equal(
            "jump-squat", "side-lunges", "split-squat-jumps", "sumo-squat", "skater-jumps", "single-leg-glute-bridge",
            "straight-leg-kickback", "fire-hydrant");
        Exercises("cardio-quiet").Should().Equal(
            "march-high-knees", "squat", "standing-knee-to-elbow", "reverse-lunges", "mountain-climbers", "knee-push-up",
            "side-lunges", "burpee-no-jump", "plank-shoulder-taps", "bicycle-crunches");
        Exercises("abs-planks").Should().Equal(
            "sit-up", "leg-raises", "russian-twists", "side-plank-hip-raise", "plank-leg-raise", "bicycle-crunches",
            "plank-shoulder-taps", "mountain-climbers", "back-extension");
        Exercises("cardio-circuit").Should().Equal(
            "jog-in-place", "squat", "jumping-jacks", "push-up", "high-knees", "reverse-lunges", "skater-jumps",
            "plank-shoulder-taps", "hops", "side-lunges", "mountain-climbers", "floor-dips", "butt-kicks", "burpee");
        Exercises("abs-hard").Should().Equal(
            "sit-up", "flutter-kicks", "leg-wipers", "plank-leg-raise", "v-up", "side-plank-hip-raise", "reverse-crunch",
            "plank-shoulder-taps", "russian-twists", "mountain-climbers");
        Exercises("intervals-30-30").Should().Equal(
            "jumping-jacks", "jump-squat", "mountain-climbers", "push-up", "high-knees", "ski-jumps",
            "plank-shoulder-taps", "burpee-no-push-up", "cross-country-skier", "split-squat-jumps");
        Exercises("intervals-40-20").Should().Equal(
            "hops", "jump-squat", "push-up-rotation", "high-knees", "split-squat-jumps", "plank-shoulder-taps",
            "ski-jumps", "side-lunges", "floor-dips", "tuck-jumps", "mountain-climbers", "burpee");

        // Six of the ten are for a flat with neighbours below. Of the four with jumps one says so
        // in its name, one is the long cardio circuit and two are the interval programs.
        Catalog.Workouts.Where(w => !w.Quiet).Select(w => w.Id)
            .Should().Contain(new[] { "glutes-power", "cardio-circuit", "intervals-30-30", "intervals-40-20" })
            .And.NotContain(new[] { "abs-floor", "glutes-start", "glutes-thighs", "cardio-quiet", "abs-planks", "abs-hard" });

        // Eight are paced by the level, like most of the catalogue.
        new[] { "abs-floor", "glutes-start", "glutes-thighs", "glutes-power", "cardio-quiet", "abs-planks", "cardio-circuit", "abs-hard" }
            .Select(id => Catalog.FindWorkout(id)!).Should().OnlyContain(w => !w.HasOwnDurations && !w.Trial);

        // The two interval programs keep their own seconds whatever the level, as their names say.
        foreach (var (id, work, rest) in new[] { ("intervals-30-30", 30, 30), ("intervals-40-20", 40, 20) })
        {
            var intervals = Catalog.FindWorkout(id)!;
            intervals.WorkSeconds.Should().Be(work, id);
            intervals.RestSeconds.Should().Be(rest, id);
            intervals.Trial.Should().BeFalse(id);
        }

        // And in every program of the catalogue an exercise comes once (the owner's word of 2026-12-08).
        Catalog.Workouts.Should().OnlyContain(w => w.Exercises.Distinct().Count() == w.Exercises.Count);

        static IReadOnlyList<string> Exercises(string id) => Catalog.FindWorkout(id)!.Exercises;
    }

    [Fact]
    public void TheEnergyBoost_IsNineLightStandingExercises_OnItsOwnSeconds()
    {
        // The owner's word of 2026-12-09 to the research: a set that is not hard, to charge with
        // energy, called «Заряд енергії». Six of its exercises came with it from his collection.
        var boost = Catalog.FindWorkout("energy-boost")!;

        boost.Exercises.Should().Equal(
            "shoulder-circles", "side-bends", "forward-back-bends", "half-squat", "windmill", "march-high-knees",
            "standing-knee-to-elbow", "calf-raises", "overhead-reach-breath");
        boost.HasOwnDurations.Should().BeTrue("six minutes whatever the level: it is not a program to make harder");
        boost.WorkSeconds.Should().Be(30);
        boost.RestSeconds.Should().Be(10);
        boost.Quiet.Should().BeTrue();
        boost.Trial.Should().BeFalse();
        boost.Focus.Should().Be(WorkoutFocus.WholeBody);
        boost.Cover.Should().Be("windmill");

        // Nothing in it is harder than easy, and nothing in it jumps.
        boost.Exercises.Select(Catalog.Exercise)
            .Should().OnlyContain(e => e.Quiet && e.Difficulty <= ExerciseDifficulty.Easy);

        // Four of the nine are moves of the warm-up kind, yet none is of the warm-up or of the
        // stretch the figure leads around a workout: with those switched on nothing comes twice.
        boost.Exercises.Select(Catalog.Exercise).Count(e => e.Group == ExerciseGroup.Warmup).Should().Be(4);
        boost.Exercises.Should().NotIntersectWith(Catalog.WarmupExercises)
            .And.NotIntersectWith(Catalog.StretchExercises);
    }

    [Fact]
    public void TheSecondBatchOfTheCollection_StandsInTheLibrary_AndInNoProgramYet()
    {
        // The owner's word of 2026-12-09: more exercises from his collection. These six are the
        // ones the sources of the collection have most often among those the app did not have
        // and whose Ukrainian name the collection found in print. A person meets them in the
        // library and in the builder of an own workout.
        string[] batch =
            ["tiptoe-squat", "big-arm-circles", "woodchopper", "close-grip-push-up", "roll-up", "butterfly-stretch"];

        Catalog.LibraryExercises.Select(e => e.Id).Should().Contain(batch);
        batch.Select(Catalog.Exercise).Should().OnlyContain(e => e.Animated && e.Quiet);
        batch.Select(Catalog.Exercise).Should().OnlyContain(e => e.Easier == null && e.Harder == null);
        batch.Select(Catalog.Exercise).Select(e => e.Group).Should().Equal(
            ExerciseGroup.Legs, ExerciseGroup.Warmup, ExerciseGroup.Core, ExerciseGroup.Upper, ExerciseGroup.Core,
            ExerciseGroup.Stretch);

        // No shipped program changed for them, and neither did the warm-up or the stretch the
        // figure leads around a workout.
        Catalog.Workouts.SelectMany(w => w.Exercises).Should().NotIntersectWith(batch);
        Catalog.WarmupExercises.Concat(Catalog.StretchExercises).Should().NotIntersectWith(batch);
    }

    [Fact]
    public void TheThirdBatchOfTheCollection_StandsInTheLibrary_AndInNoProgramYet()
    {
        // The owner's word of 2026-12-09 again: more exercises from his collection. The second
        // batch took what the collection had a printed Ukrainian name for; this one takes, a
        // group at a time, the most common of what is left that does not look like an exercise
        // the app already has, and one of the hard ones, of which the library has few.
        string[] batch =
        [
            "squat-calf-raise", "push-up-leg-raise", "rower-sit-up", "plank-arm-leg-raise", "side-leg-swings",
            "lying-hamstring-stretch"
        ];

        Catalog.LibraryExercises.Select(e => e.Id).Should().Contain(batch);
        batch.Select(Catalog.Exercise).Should().OnlyContain(e => e.Animated && e.Quiet);
        batch.Select(Catalog.Exercise).Should().OnlyContain(e => e.Easier == null && e.Harder == null);
        batch.Select(Catalog.Exercise).Select(e => e.Group).Should().Equal(
            ExerciseGroup.Legs, ExerciseGroup.Upper, ExerciseGroup.Core, ExerciseGroup.Core, ExerciseGroup.Warmup,
            ExerciseGroup.Stretch);
        batch.Select(Catalog.Exercise).Select(e => e.Sides).Should().Equal(
            ExerciseSides.None, ExerciseSides.Alternating, ExerciseSides.None, ExerciseSides.Alternating,
            ExerciseSides.Each, ExerciseSides.Each);
        Catalog.Exercise("plank-arm-leg-raise").Difficulty.Should().Be(ExerciseDifficulty.Hard);

        // No shipped program changed for them, and neither did the warm-up or the stretch the
        // figure leads around a workout.
        Catalog.Workouts.SelectMany(w => w.Exercises).Should().NotIntersectWith(batch);
        Catalog.WarmupExercises.Concat(Catalog.StretchExercises).Should().NotIntersectWith(batch);
    }

    [Fact]
    public void TheFourthBatchOfTheCollection_StandsInTheLibrary_AndInNoProgramYet()
    {
        // More of the owner's collection, on the same word of 2026-12-09: again the most common
        // of what is left that does not look like an exercise the app already has, a group at a
        // time, and one hard one. The first of them jumps: it is the only one that is not quiet.
        string[] batch =
        [
            "high-jumper", "squat-toe-touch", "side-plank-leg-raise", "standing-knee-hug", "side-lying-quad-stretch",
            "lying-twist"
        ];

        Catalog.LibraryExercises.Select(e => e.Id).Should().Contain(batch);
        batch.Select(Catalog.Exercise).Should().OnlyContain(e => e.Animated);
        batch.Select(Catalog.Exercise).Where(e => !e.Quiet).Select(e => e.Id).Should().Equal("high-jumper");
        batch.Select(Catalog.Exercise).Should().OnlyContain(e => e.Easier == null && e.Harder == null);
        batch.Select(Catalog.Exercise).Select(e => e.Group).Should().Equal(
            ExerciseGroup.Cardio, ExerciseGroup.Legs, ExerciseGroup.Core, ExerciseGroup.Warmup, ExerciseGroup.Stretch,
            ExerciseGroup.Stretch);
        batch.Select(Catalog.Exercise).Select(e => e.Sides).Should().Equal(
            ExerciseSides.None, ExerciseSides.None, ExerciseSides.Each, ExerciseSides.Alternating,
            ExerciseSides.Each, ExerciseSides.Each);
        Catalog.Exercise("side-plank-leg-raise").Difficulty.Should().Be(ExerciseDifficulty.Hard);

        // No shipped program changed for them, and neither did the warm-up or the stretch the
        // figure leads around a workout.
        Catalog.Workouts.SelectMany(w => w.Exercises).Should().NotIntersectWith(batch);
        Catalog.WarmupExercises.Concat(Catalog.StretchExercises).Should().NotIntersectWith(batch);
    }

    [Fact]
    public void EveryWorkoutOfTheCatalogue_IsOnOffer_NowThatTheFigureShowsEveryExercise()
    {
        Catalog.Exercises.Should().OnlyContain(e => e.Animated);
        Catalog.FeaturedWorkouts.Select(w => w.Id).Should().BeEquivalentTo(Catalog.Workouts.Select(w => w.Id));
    }

    [Fact]
    public void ElevenMinutes_IsSixDifferentExercises_AMinuteEach_WithAMinuteBetween()
    {
        var workout = Catalog.FindWorkout("eleven-minutes")!;

        // The published routine (Archila et al., 2021) has the high knees twice; no workout here
        // lists an exercise twice, so the second time is butt kicks.
        workout.Exercises.Should().Equal(
            "jumping-jacks", "burpee-no-push-up", "high-knees", "split-squat-jumps", "butt-kicks", "jump-squat");
        workout.WorkSeconds.Should().Be(60);
        workout.RestSeconds.Should().Be(60);

        // Six minutes of work and five of walking in place: the eleven of the name.
        var seconds = workout.Exercises.Count * workout.WorkSeconds + (workout.Exercises.Count - 1) * workout.RestSeconds;
        seconds.Should().Be(11 * 60);
    }

    [Fact]
    public void NineForTheWholeBody_IsItsNineExercises_InTheirOrder()
    {
        var workout = Catalog.FindWorkout("daily-16")!;

        workout.Exercises.Should().Equal(
            "wide-push-up", "donkey-kicks", "crunches", "dive-bomber-push-up", "fire-hydrant", "side-crunch",
            "back-extension", "forward-lunges", "jumping-jacks");
        workout.HasOwnDurations.Should().BeFalse("its source gives a cadence, not seconds: the level sets the pace");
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
    [InlineData("month", 4)]
    [InlineData("two-months", 8)]
    [InlineData("three-months", 12)]
    [InlineData("burn-month", 4)]
    [InlineData("abs-month", 4)]
    [InlineData("glutes-month", 4)]
    [InlineData("burn-two-months", 8)]
    [InlineData("abs-two-months", 8)]
    [InlineData("glutes-two-months", 8)]
    [InlineData("burn-three-months", 12)]
    [InlineData("abs-three-months", 12)]
    [InlineData("glutes-three-months", 12)]
    public void Plans_AreForOneTwoAndThreeMonths_WithFiveDaysToTakeFromInEveryWeek(string id, int weeks)
    {
        var plan = Catalog.FindPlan(id);

        plan.Should().NotBeNull();
        plan!.Weeks.Should().HaveCount(weeks);
        plan.Weeks.Should().OnlyContain(w => w.Days.Count == 5);
        plan.MaxDaysPerWeek.Should().Be(5);
        Catalog.Plans.Should().HaveCount(12);
    }

    [Fact]
    public void ThePlans_AreTheGeneralOnes_AndOneTwoAndThreeMonthsForEachGoal()
    {
        // The owner's word of 2026-12-09: plans for a goal. The longer ones came with the programs
        // they need, a wave at a time; every goal now has all three lengths.
        Catalog.Plans.Select(p => (p.Id, p.Goal)).Should().Equal(
            ("month", WorkoutPlanGoal.General),
            ("two-months", WorkoutPlanGoal.General),
            ("three-months", WorkoutPlanGoal.General),
            ("burn-month", WorkoutPlanGoal.FatBurn),
            ("abs-month", WorkoutPlanGoal.Abs),
            ("glutes-month", WorkoutPlanGoal.Glutes),
            ("burn-two-months", WorkoutPlanGoal.FatBurn),
            ("abs-two-months", WorkoutPlanGoal.Abs),
            ("glutes-two-months", WorkoutPlanGoal.Glutes),
            ("burn-three-months", WorkoutPlanGoal.FatBurn),
            ("abs-three-months", WorkoutPlanGoal.Abs),
            ("glutes-three-months", WorkoutPlanGoal.Glutes));

        // The page tells the plans of a goal apart by their length, and says a length in months.
        Catalog.Plans.Select(p => (p.Goal, p.Weeks.Count)).Should().OnlyHaveUniqueItems();
        Catalog.Plans.Should().OnlyContain(p => p.Weeks.Count == 4 || p.Weeks.Count == 8 || p.Weeks.Count == 12);
    }

    [Fact]
    public void APlanWithAGoal_HoldsMoreProgramsOfItsKind_ThanTheGeneralPlanOfItsLength()
    {
        // What a goal means here, and all it means: more of one kind of program.
        var kinds = new Dictionary<WorkoutPlanGoal, WorkoutFocus>
        {
            [WorkoutPlanGoal.FatBurn] = WorkoutFocus.Cardio,
            [WorkoutPlanGoal.Abs] = WorkoutFocus.Core,
            [WorkoutPlanGoal.Glutes] = WorkoutFocus.Legs
        };

        foreach (var plan in Catalog.Plans.Where(p => p.Goal != WorkoutPlanGoal.General))
        {
            var general = Catalog.Plans.Single(p => p.Goal == WorkoutPlanGoal.General && p.Weeks.Count == plan.Weeks.Count);

            Of(plan, kinds[plan.Goal]).Should().BeGreaterThan(Of(general, kinds[plan.Goal]), plan.Id);

            // And in every week, whoever trains two days does one of them on the goal.
            plan.Weeks.Should().OnlyContain(
                w => w.Days.Take(2).Any(d => Catalog.FindWorkout(d.Workout)!.Focus == kinds[plan.Goal]), plan.Id);
        }

        static int Of(WorkoutPlanDefinition plan, WorkoutFocus kind) =>
            plan.Weeks.SelectMany(w => w.Days).Count(d => Catalog.FindWorkout(d.Workout)!.Focus == kind);
    }

    [Fact]
    public void APlanThatDoesNotSayItsGoal_IsTheGeneralOne_AndAGoalTheAppDoesNotKnowIsRefused()
    {
        var plans = JsonNode.Parse(WorkoutCatalog.ReadEmbeddedJson())!["plans"]!.AsArray();
        plans.Where(p => p!["goal"] is null).Select(p => (string?)p!["id"]).Should().Equal("month", "two-months", "three-months");

        Refused(Mutate(root => Plan(root, "abs-month")["goal"] = "Arms")).Should().Contain("not readable");

        static JsonNode Plan(JsonNode root, string id) => root["plans"]!.AsArray().Single(p => (string?)p!["id"] == id)!;
    }

    [Fact]
    public void Parse_RefusesTwoPlansOfOneGoalAndOneLength()
    {
        // With its goal taken away the abs month is a second general month.
        var json = Mutate(root => root["plans"]!.AsArray().Single(p => (string?)p!["id"] == "abs-month")!.AsObject().Remove("goal"));

        Refused(json).Should().Contain("second General plan of 4 weeks");
    }

    [Fact]
    public void ThePlans_AreOneProgression_CutAtOneTwoAndThreeMonths()
    {
        // The longer plan begins as the shorter one does and goes on from where it ends.
        var longest = Weeks("three-months");

        Weeks("month").Should().Equal(longest.Take(4));
        Weeks("two-months").Should().Equal(longest.Take(8));

        // So do the plans of a goal: its two months begin as its month, its three as its two.
        foreach (var goal in new[] { "burn", "abs", "glutes" })
        {
            Weeks($"{goal}-month").Should().Equal(Weeks($"{goal}-two-months").Take(4), goal);
            Weeks($"{goal}-two-months").Should().Equal(Weeks($"{goal}-three-months").Take(8), goal);
        }

        static List<string> Weeks(string id) =>
            Catalog.FindPlan(id)!.Weeks.Select(w => string.Join(' ', w.Days.Select(d => d.Workout))).ToList();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void InEveryPlan_NoWeekIsEasierThanTheOneBefore_AndTheLastIsHarderThanTheFirst(int daysPerWeek)
    {
        // "Later weeks hold harder programs": how hard a program is, is how hard its exercises are.
        foreach (var plan in Catalog.Plans)
        {
            var weeks = Enumerable.Range(0, plan.Weeks.Count)
                .Select(week => plan.DaysOf(week, daysPerWeek).Average(day => Hardness(day.Workout)))
                .ToList();

            weeks.Zip(weeks.Skip(1)).Should().OnlyContain(pair => pair.Second >= pair.First - 1e-9, plan.Id);
            weeks[^1].Should().BeGreaterThan(weeks[0], plan.Id);
        }

        static double Hardness(string workout) =>
            Catalog.FindWorkout(workout)!.Exercises.Average(id => (int)Catalog.Exercise(id).Difficulty);
    }

    [Fact]
    public void TheFirstTwoProgramsOfAWeek_AreNeverOnePartOfTheBodyAlone_AndNoWeekNamesAProgramTwice()
    {
        // Whoever trains two days a week does the first two programs of each week. The general
        // plan opens every week with a program that goes through the body. A plan with a goal may
        // open it with a program of the goal; then the other of the two goes through the body, so
        // that a week is never the abs alone.
        foreach (var plan in Catalog.Plans)
        {
            foreach (var week in plan.Weeks)
            {
                var parts = week.Days.Take(2).Select(d => Parts(d.Workout)).ToList();

                (plan.Goal == WorkoutPlanGoal.General ? parts[0] : parts.Max())
                    .Should().BeGreaterThanOrEqualTo(3, plan.Id);
                week.Days.Select(d => d.Workout).Should().OnlyHaveUniqueItems();
            }
        }

        static int Parts(string workout) =>
            Catalog.FindWorkout(workout)!.Exercises.Select(id => Catalog.Exercise(id).Group).Distinct().Count();
    }

    [Fact]
    public void APlan_GivesTheFirstDaysOfAWeek_FromTwoToAsManyAsItLists()
    {
        var plan = Catalog.FindPlan("month")!;

        plan.DaysOf(0, 3).Should().Equal(plan.Weeks[0].Days.Take(3));
        plan.DaysOf(3, 5).Should().Equal(plan.Weeks[3].Days);
        plan.DaysPerWeek(1).Should().Be(WorkoutPlanDefinition.MinDaysPerWeek);
        plan.DaysPerWeek(9).Should().Be(5);
        WorkoutPlanDefinition.DefaultDaysPerWeek.Should().Be(3);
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
    public void Timing_HasTenSecondsToGetReady_AWarmUpOfTwentySecondMoves_AndATwoMinuteStretch()
    {
        Catalog.Timing.PrepareSeconds.Should().Be(10);
        Catalog.Timing.BlockSeconds.Should().Be(120);
        Catalog.Timing.BlockMoves.Should().Be(4);
        Catalog.Timing.WarmupMoveSeconds.Should().Be(20, "the owner, 2026-12-20: a warm-up move is twenty seconds everywhere");
        Catalog.Timing.WarmupMoveSeconds.Should().Be(
            ProgressionProgram.WarmupMoveSeconds, "one measure before a circuit and before a day of a program");
        Catalog.Timing.WarmupSeconds.Should().Be(80);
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
    public void ExercisesHeldOnEachSide_AreTheFifteenOfTheSpec()
    {
        Catalog.Exercises.Where(e => e.Sides == ExerciseSides.Each).Select(e => e.Id)
            .Should().BeEquivalentTo(
            [
                "side-plank", "hip-flexor-stretch", "donkey-kicks", "fire-hydrant", "side-crunch",
                "side-lying-leg-raise", "single-leg-glute-bridge", "split-squat", "straight-leg-kickback",
                "side-plank-hip-raise", "side-leg-swings", "lying-hamstring-stretch",
                "side-plank-leg-raise", "side-lying-quad-stretch", "lying-twist"
            ]);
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

    // ---- Difficulty, and what the figure can show (owner, 2026-12-08) ------

    [Fact]
    public void EveryExercise_HasADifficulty_AndCategoryZeroIsTheMovesThatLoadNothing()
    {
        ((int)ExerciseDifficulty.Warmup).Should().Be(0, "the owner's category 0 is the warm-up moves");
        Catalog.Exercises.Should().OnlyContain(e => Enum.IsDefined(e.Difficulty));
        Catalog.Exercises.Where(e => e.Group is ExerciseGroup.Warmup or ExerciseGroup.Stretch)
            .Should().OnlyContain(e => e.Difficulty == ExerciseDifficulty.Warmup);
        Catalog.Exercises.Where(e => e.Group is not (ExerciseGroup.Warmup or ExerciseGroup.Stretch))
            .Should().OnlyContain(e => e.Difficulty != ExerciseDifficulty.Warmup);
        Catalog.Exercises.Select(e => e.Difficulty).Distinct().Should().HaveCount(4, "each category has something in it");
    }

    /// <summary>
    /// The levels as the published libraries have them (ACE, NASM, Darebee and an open exercise
    /// set; the spec says which decided what, and where they disagree). Written out, so that a
    /// level changed in the file is a level changed on purpose.
    /// <para>
    /// The exercises of the goal plans (numbers 47 to 60, the last two rows of each list) are
    /// another matter, and the name of this test does not hold for them: their levels are the
    /// estimates of the research the plans came from, checked against no published library. The
    /// spec says so too. So are the six of the energy boost (numbers 66 to 71, the row
    /// last but one of the warm-up list and of the easy one), the six of the second batch from
    /// the collection (numbers 72 to 77), the six of the third batch (numbers 78 to 83, the row
    /// before the last of every list) and the six of the fourth (numbers 84 to 89, the last row
    /// of every list).
    /// </para>
    /// </summary>
    [Fact]
    public void TheDifficultyOfEveryExercise_IsTheOneTheSpecGivesASourceFor()
    {
        (ExerciseDifficulty Difficulty, string[] Exercises)[] expected =
        [
            (ExerciseDifficulty.Warmup,
            [
                "march-arm-swings", "arm-circles", "torso-twists", "hip-circles", "childs-pose", "cat-cow", "cobra",
                "seated-forward-fold", "hip-flexor-stretch", "downward-dog",
                "shoulder-circles", "side-bends", "forward-back-bends", "overhead-reach-breath",
                "big-arm-circles", "butterfly-stretch",
                "side-leg-swings", "lying-hamstring-stretch",
                "standing-knee-hug", "side-lying-quad-stretch", "lying-twist"
            ]),
            (ExerciseDifficulty.Easy,
            [
                "jumping-jacks", "butt-kicks", "skater-jumps", "squat", "reverse-lunges", "glute-bridge", "calf-raises",
                "knee-push-up", "superman", "plank", "side-plank", "crunches", "bicycle-crunches", "dead-bug", "bird-dog",
                "donkey-kicks", "fire-hydrant", "side-crunch", "back-extension",
                "side-lying-leg-raise", "split-squat", "sumo-squat", "march-high-knees", "standing-knee-to-elbow",
                "jog-in-place", "hops", "cross-country-skier",
                "half-squat", "windmill",
                "woodchopper",
                "squat-calf-raise",
                "high-jumper",
                "dead-hang",
                "dumbbell-curl",
                "barbell-curl"
            ]),
            (ExerciseDifficulty.Medium,
            [
                "high-knees", "mountain-climbers", "burpee-no-jump", "jump-squat", "forward-lunges", "side-lunges",
                "push-up", "pike-push-up", "floor-dips", "leg-raises", "russian-twists", "plank-shoulder-taps",
                "wide-push-up",
                "reverse-crunch", "flutter-kicks", "single-leg-glute-bridge", "straight-leg-kickback",
                "sit-up", "side-plank-hip-raise", "plank-leg-raise", "ski-jumps",
                "tiptoe-squat", "close-grip-push-up", "roll-up",
                "push-up-leg-raise", "rower-sit-up",
                "squat-toe-touch",
                "inverted-row", "hanging-knee-raise",
                "goblet-squat", "dumbbell-row", "dumbbell-floor-press", "dumbbell-shoulder-press",
                "dumbbell-deadlift", "dumbbell-triceps-extension", "dumbbell-lunge", "dumbbell-russian-twist",
                "barbell-squat", "barbell-row", "barbell-floor-press", "barbell-overhead-press",
                "barbell-deadlift", "barbell-triceps-extension", "barbell-lunge", "barbell-glute-bridge"
            ]),
            (ExerciseDifficulty.Hard,
            [
                "burpee", "push-up-rotation", "burpee-no-push-up", "split-squat-jumps", "dive-bomber-push-up",
                "leg-wipers", "v-up", "tuck-jumps",
                "plank-arm-leg-raise",
                "side-plank-leg-raise",
                "pull-up", "bar-dip"
            ])
        ];

        foreach (var (difficulty, exercises) in expected)
        {
            Catalog.Exercises.Where(e => e.Difficulty == difficulty).Select(e => e.Id)
                .Should().BeEquivalentTo(exercises, difficulty.ToString());
        }
    }

    [Fact]
    public void TheEasierFormOfAnExercise_IsNeverTheMoreDifficultOfTheTwo()
    {
        foreach (var exercise in Catalog.Exercises.Where(e => e.Easier is not null))
        {
            ((int)Catalog.Exercise(exercise.Easier!).Difficulty).Should().BeLessThanOrEqualTo((int)exercise.Difficulty, exercise.Id);
        }
    }

    [Fact]
    public void TheLibrary_IsWhatTheFigureCanShow_WithoutTheFormsThatAreOnlyVariants()
    {
        Catalog.LibraryExercises.Should().OnlyContain(e => e.Animated && !e.VariantOnly);
        Catalog.LibraryExercises.Select(e => e.Id)
            .Should().Equal(Catalog.Exercises.Where(e => e.Animated && !e.VariantOnly).Select(e => e.Id));
        Catalog.LibraryExercises.Select(e => e.Id).Should().Contain(new[] { "squat", "push-up", "plank", "knee-push-up" });
    }

    [Fact]
    public void AWarmupIsThere_OnlyWhenTheFigureCanShowEveryMoveOfIt()
    {
        WorkoutCatalogs.WithWarmup.HasWarmup.Should().BeTrue();
        WorkoutCatalogs.WithWarmup.HasStretch.Should().BeFalse();
        WorkoutCatalogs.WithoutBlocks.HasWarmup.Should().BeFalse();

        var oneShort = WorkoutCatalog.Parse(WorkoutCatalogs.Mutate(root =>
        {
            foreach (var id in new[] { "march-arm-swings", "arm-circles", "torso-twists" })
            {
                WorkoutCatalogs.Exercise(root, id)["animated"] = true;
            }

            WorkoutCatalogs.Exercise(root, "hip-circles").Remove("animated");
        }));
        oneShort.HasWarmup.Should().BeFalse("three moves out of four are not a warm-up the figure can lead");
        oneShort.LibraryExercises.Select(e => e.Id).Should().Contain("arm-circles").And.NotContain("hip-circles");
    }

    [Fact]
    public void EveryWorkoutOnOffer_HasACover_OfItsOwn_ThatNoLevelSwaps()
    {
        foreach (var workout in Catalog.FeaturedWorkouts)
        {
            workout.Cover.Should().NotBeNull(workout.Id);
            workout.Exercises.Should().Contain(workout.Cover!, workout.Id);
            var cover = Catalog.Exercise(workout.Cover!);
            cover.Animated.Should().BeTrue(workout.Id);
            (cover.Easier, cover.Harder).Should().Be((null, null), workout.Id);
        }

        Catalog.FeaturedWorkouts.Select(w => w.Cover).Should().OnlyHaveUniqueItems("three cards with one picture are one card");
    }

    [Fact]
    public void EveryWorkoutOnOffer_CanBeShownByTheFigure_WhateverTheLevel()
    {
        var shown = Catalog.FeaturedWorkouts
            .SelectMany(w => w.Exercises)
            .Select(Catalog.Exercise)
            .SelectMany(e => new[] { e.Id, e.Easier, e.Harder })
            .Where(id => id is not null)
            .Select(id => Catalog.Exercise(id!));

        shown.Should().OnlyContain(e => e.Animated);
    }

    // ---- A broken file is refused whole ------------------------------------

    [Fact]
    public void Parse_RefusesAnExerciseThatDoesNotSayItsDifficulty()
    {
        Refused(Mutate(root => Exercise(root, "squat").Remove("difficulty"))).Should().Contain("not readable");
    }

    [Fact]
    public void Parse_RefusesAWarmupMoveMarkedAsAnExercise_AndAnExerciseMarkedAsAWarmup()
    {
        Refused(Mutate(root => Exercise(root, "arm-circles")["difficulty"] = "Easy"))
            .Should().Contain("arm-circles").And.Contain("difficulty");
        Refused(Mutate(root => Exercise(root, "plank")["difficulty"] = "Warmup"))
            .Should().Contain("plank").And.Contain("difficulty");
    }

    [Fact]
    public void Parse_RefusesAnEasierFormMarkedAsTheMoreDifficult()
    {
        var json = Mutate(root => Exercise(root, "knee-push-up")["difficulty"] = "Hard");

        Refused(json).Should().Contain("push-up").And.Contain("more difficult");
    }

    [Fact]
    public void Parse_RefusesAWorkoutOnOffer_WithAnExerciseTheFigureCannotShow()
    {
        Refused(Mutate(root => Exercise(root, "plank").Remove("animated")))
            .Should().Contain("classic-circuit").And.Contain("plank").And.Contain("no movement");

        // The form a level may put in its place counts too.
        Refused(Mutate(root => Exercise(root, "knee-push-up").Remove("animated")))
            .Should().Contain("classic-circuit").And.Contain("knee-push-up");
    }

    [Fact]
    public void Parse_RefusesACoverThatIsNotOfTheWorkout_OrThatALevelMaySwap()
    {
        Refused(Mutate(root => Workout(root, "core-stability")["cover"] = "jumping-jacks"))
            .Should().Contain("core-stability").And.Contain("cover");
        Refused(Mutate(root => Workout(root, "classic-circuit")["cover"] = "push-up"))
            .Should().Contain("classic-circuit").And.Contain("swap");
    }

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
    public void Parse_RefusesAPlanWeekWithTheSameWorkoutTwice()
    {
        var json = Mutate(root =>
        {
            var days = root["plans"]![0]!["weeks"]![0]!["days"]!;
            days[1]!["workout"] = days[0]!["workout"]!.GetValue<string>();
        });

        Refused(json).Should().Contain("twice");
    }

    [Fact]
    public void Parse_RefusesAPlanWithFewerDaysAWeekThanThePersonIsOfferedFirst()
    {
        var json = Mutate(root =>
        {
            foreach (var week in root["plans"]![0]!["weeks"]!.AsArray())
            {
                var days = week!["days"]!.AsArray();
                while (days.Count > 2) days.RemoveAt(days.Count - 1);
            }
        });

        Refused(json).Should().Contain("fewer than 3");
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

    // ---- What a workout is about (the owner's word of 2026-12-09: the programs are looked through by it) ----

    [Fact]
    public void EveryShippedWorkout_SaysWhatItIsAbout_InTheFileItself()
    {
        var root = JsonNode.Parse(WorkoutCatalog.ReadEmbeddedJson())!;

        // A workout that does not say reads as one of the whole body, and a program for the legs
        // would then stand under the wrong word without any check failing.
        root["workouts"]!.AsArray().Where(w => w!["focus"] is null).Select(w => (string?)w!["id"])
            .Should().BeEmpty();
    }

    [Fact]
    public void AWorkoutAboutOnePartOfTheBody_HasMoreOfItsExercisesThanOfAnyOther()
    {
        var groups = new Dictionary<WorkoutFocus, ExerciseGroup>
        {
            [WorkoutFocus.Core] = ExerciseGroup.Core,
            [WorkoutFocus.Legs] = ExerciseGroup.Legs,
            [WorkoutFocus.Upper] = ExerciseGroup.Upper,
            [WorkoutFocus.Cardio] = ExerciseGroup.Cardio
        };

        foreach (var workout in Catalog.FeaturedWorkouts)
        {
            var counts = workout.Exercises.GroupBy(id => Catalog.Exercise(id).Group).ToDictionary(g => g.Key, g => g.Count());
            if (workout.Focus == WorkoutFocus.WholeBody)
            {
                counts.Should().HaveCountGreaterThanOrEqualTo(3, $"'{workout.Id}' is said to go through the whole body");
                continue;
            }

            var own = counts.GetValueOrDefault(groups[workout.Focus]);
            counts.Where(pair => pair.Key != groups[workout.Focus]).Select(pair => pair.Value)
                .Should().OnlyContain(count => count < own, $"'{workout.Id}' is said to be about {workout.Focus}");
        }
    }

    [Fact]
    public void AWorkoutThatDoesNotSay_IsOfTheWholeBody()
    {
        var catalog = WorkoutCatalog.Parse(Mutate(root => Workout(root, "core").Remove("focus")));

        catalog.FindWorkout("core")!.Focus.Should().Be(WorkoutFocus.WholeBody);
        Catalog.FindWorkout("core")!.Focus.Should().Be(WorkoutFocus.Core);
    }

    [Fact]
    public void AFocusTheAppDoesNotKnow_IsRefused()
    {
        Refused(Mutate(root => Workout(root, "core")["focus"] = "Arms")).Should().Contain("not readable");
    }

    // ---- The kinds of workouts by what they need (owner, 2026-12-16: laid down then, two of them shown as coming;
    // ---- the bar begun on 2026-12-20 and the weights, with dumbbells, the same day) ----

    [Fact]
    public void ShippedCatalogue_HasEveryKindBegun_TheBarAndTheWeightsWithTheirExercises()
    {
        Catalog.Kinds.Select(k => (k.Equipment, k.Available)).Should().Equal(
            (WorkoutEquipment.None, true),
            (WorkoutEquipment.BarAndDips, true),
            (WorkoutEquipment.Weights, true));

        // A kind begins with its exercises (the programs to a result and the workouts by sets are
        // made of them); a workout of this catalogue is a circuit, and a circuit still needs nothing.
        Catalog.Workouts.Should().OnlyContain(w => w.Equipment == WorkoutEquipment.None);
        Catalog.Exercises.Where(e => e.Equipment != WorkoutEquipment.None).Select(e => (e.Id, e.Equipment)).Should().Equal(
            ("pull-up", WorkoutEquipment.BarAndDips),
            ("inverted-row", WorkoutEquipment.BarAndDips),
            ("bar-dip", WorkoutEquipment.BarAndDips),
            ("dead-hang", WorkoutEquipment.BarAndDips),
            ("hanging-knee-raise", WorkoutEquipment.BarAndDips),
            ("goblet-squat", WorkoutEquipment.Weights),
            ("dumbbell-row", WorkoutEquipment.Weights),
            ("dumbbell-floor-press", WorkoutEquipment.Weights),
            ("dumbbell-shoulder-press", WorkoutEquipment.Weights),
            ("dumbbell-deadlift", WorkoutEquipment.Weights),
            ("dumbbell-curl", WorkoutEquipment.Weights),
            ("dumbbell-triceps-extension", WorkoutEquipment.Weights),
            ("dumbbell-lunge", WorkoutEquipment.Weights),
            ("dumbbell-russian-twist", WorkoutEquipment.Weights),
            ("barbell-squat", WorkoutEquipment.Weights),
            ("barbell-row", WorkoutEquipment.Weights),
            ("barbell-floor-press", WorkoutEquipment.Weights),
            ("barbell-overhead-press", WorkoutEquipment.Weights),
            ("barbell-deadlift", WorkoutEquipment.Weights),
            ("barbell-curl", WorkoutEquipment.Weights),
            ("barbell-triceps-extension", WorkoutEquipment.Weights),
            ("barbell-lunge", WorkoutEquipment.Weights),
            ("barbell-glute-bridge", WorkoutEquipment.Weights));

        // Nothing sends a person from the floor to a bar or a weight they may not have, or back;
        // and none of them is done one side after the other: a set is one count, both sides in it.
        Catalog.Exercises.Where(e => e.Equipment != WorkoutEquipment.None)
            .Should().OnlyContain(e => e.Easier == null && e.Harder == null && e.Sides != ExerciseSides.Each);
        Catalog.Exercises.Select(e => e.Easier).Concat(Catalog.Exercises.Select(e => e.Harder))
            .Where(id => id != null)
            .Should().OnlyContain(id => Catalog.Exercise(id!).Equipment == WorkoutEquipment.None);
        Catalog.WarmupExercises.Concat(Catalog.StretchExercises)
            .Should().OnlyContain(id => Catalog.Exercise(id).Equipment == WorkoutEquipment.None);
    }

    /// <summary>
    /// The owner, 2026-12-20: "complexes with a barbell". An exercise says itself that its weight
    /// is a barbell: the screen of sets then asks for the weight of the whole bar and steps it by
    /// a pair of plates.
    /// </summary>
    [Fact]
    public void TheExercisesWithABarbell_SayItThemselves_AndOnlyAnExerciseWithWeightsMay()
    {
        Catalog.Exercises.Where(e => e.Barbell).Select(e => e.Id).Should().Equal(
            "barbell-squat", "barbell-row", "barbell-floor-press", "barbell-overhead-press", "barbell-deadlift",
            "barbell-curl", "barbell-triceps-extension", "barbell-lunge", "barbell-glute-bridge");
        Catalog.Exercises.Where(e => e.Barbell).Should().OnlyContain(e => e.Equipment == WorkoutEquipment.Weights);
        Catalog.Exercise("goblet-squat").Barbell.Should().BeFalse("an exercise that does not say is done with dumbbells");

        Refused(Mutate(root => Exercise(root, "plank")["barbell"] = true))
            .Should().Contain("'plank' is done with a barbell");
    }

    [Fact]
    public void ACatalogueThatListsNoKinds_HasTheOneThatNeedsNothing()
    {
        var catalog = WorkoutCatalog.Parse(Mutate(root =>
        {
            root.AsObject().Remove("kinds");
            DropWhatNeedsEquipment(root);
        }));

        catalog.Kinds.Should().ContainSingle()
            .Which.Should().Be(new WorkoutEquipmentKind { Equipment = WorkoutEquipment.None, Available = true });

        // And it may hold nothing that needs more: the exercises of the bar go with their kind.
        Refused(Mutate(root => root.AsObject().Remove("kinds")))
            .Should().Contain("exercise 'pull-up'").And.Contain("not available");
    }

    private static void DropWhatNeedsEquipment(JsonNode root)
    {
        var exercises = root["exercises"]!.AsArray();
        foreach (var exercise in exercises.Where(e => e!["equipment"] is not null).ToList())
        {
            exercises.Remove(exercise);
        }
    }

    [Fact]
    public void Parse_RefusesAKindListedTwice_OrKindsWithoutTheOneThatNeedsNothing()
    {
        Refused(Mutate(root => root["kinds"]!.AsArray().Add(new JsonObject { ["equipment"] = "Weights" })))
            .Should().Contain("Weights").And.Contain("twice");
        Refused(Mutate(root => root["kinds"]![0]!["available"] = false))
            .Should().Contain("None").And.Contain("available");
        Refused(Mutate(root => root["kinds"]![1]!["equipment"] = "Kettlebell")).Should().Contain("not readable");
    }

    [Fact]
    public void Parse_RefusesAWorkoutOrAnExerciseOfAKindThatIsStillToCome()
    {
        // The weights taken back to "still to come", with the exercises that came with them.
        static void CloseWeights(JsonNode root)
        {
            root["kinds"]![2]!["available"] = false;
            var exercises = root["exercises"]!.AsArray();
            foreach (var exercise in exercises.Where(e => (string?)e!["equipment"] == "Weights").ToList())
            {
                exercises.Remove(exercise);
            }
        }

        WorkoutCatalog.Parse(Mutate(CloseWeights)).Kinds.Where(k => !k.Available).Select(k => k.Equipment)
            .Should().Equal(WorkoutEquipment.Weights);

        Refused(Mutate(root =>
        {
            CloseWeights(root);
            Workout(root, "core")["equipment"] = "Weights";
        })).Should().Contain("workout 'core'").And.Contain("not available");
        Refused(Mutate(root =>
        {
            CloseWeights(root);
            Exercise(root, "plank")["equipment"] = "Weights";
        })).Should().Contain("exercise 'plank'").And.Contain("not available");
        Refused(Mutate(root => root["kinds"]![2]!["available"] = false))
            .Should().Contain("exercise 'goblet-squat'").And.Contain("not available");
        Refused(Mutate(root => root["kinds"]![1]!["available"] = false))
            .Should().Contain("exercise 'pull-up'").And.Contain("not available");
    }

    [Fact]
    public void AWorkout_AsksForNothingBeyondItsKind()
    {
        // A workout of the weights may still hold moves that need nothing...
        var catalog = WorkoutCatalog.Parse(Mutate(root => Workout(root, "core")["equipment"] = "Weights"));
        catalog.FindWorkout("core")!.Equipment.Should().Be(WorkoutEquipment.Weights);
        catalog.Kinds.Where(k => k.Available).Select(k => k.Equipment)
            .Should().Equal(WorkoutEquipment.None, WorkoutEquipment.BarAndDips, WorkoutEquipment.Weights);

        // ...and a workout that needs nothing may not hold a move with a weight.
        Refused(Mutate(root => Exercise(root, "plank")["equipment"] = "Weights"))
            .Should().Contain("lists 'plank'").And.Contain("needs Weights");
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
