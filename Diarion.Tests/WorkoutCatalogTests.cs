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
    public void Library_HasTheFortySixExercisesOfTheSpec_NumberedInOrder()
    {
        var library = Catalog.Exercises.Where(e => !e.VariantOnly).ToList();

        library.Select(e => e.Number).Should().Equal(Enumerable.Range(1, 46));
        library.Select(e => e.Id).Should().OnlyHaveUniqueItems();
        Catalog.Exercises.Where(e => e.VariantOnly).Select(e => e.Id).Should().Equal("burpee-no-jump");
        Catalog.Exercises.Where(e => e.VariantOnly).Should().OnlyContain(e => e.Number == 0);
    }

    [Theory]
    [InlineData(ExerciseGroup.Cardio, 7)]
    [InlineData(ExerciseGroup.Legs, 10)]
    [InlineData(ExerciseGroup.Upper, 9)]
    [InlineData(ExerciseGroup.Core, 10)]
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
    public void Workouts_AreTheSevenOfTheSpec_AndTheFourPublicPrograms()
    {
        Catalog.Workouts.Select(w => w.Id).Should().Equal(
            "classic-circuit", "easy-start", "full-body-quiet", "core", "legs-glutes", "upper-body", "cardio",
            "intervals-20-10", "core-stability", "eleven-minutes", "daily-16");
    }

    [Fact]
    public void Featured_AreTheWorkoutsTheScreenOffers_InItsOrder()
    {
        Catalog.FeaturedWorkouts.Select(w => w.Id).Should().Equal(
            "classic-circuit", "intervals-20-10", "core-stability", "eleven-minutes", "daily-16",
            "easy-start", "full-body-quiet", "core", "legs-glutes", "upper-body", "cardio");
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
    public void Plans_AreForOneTwoAndThreeMonths_WithFiveDaysToTakeFromInEveryWeek(string id, int weeks)
    {
        var plan = Catalog.FindPlan(id);

        plan.Should().NotBeNull();
        plan!.Weeks.Should().HaveCount(weeks);
        plan.Weeks.Should().OnlyContain(w => w.Days.Count == 5);
        plan.MaxDaysPerWeek.Should().Be(5);
        Catalog.Plans.Should().HaveCount(3);
    }

    [Fact]
    public void ThePlans_AreOneProgression_CutAtOneTwoAndThreeMonths()
    {
        // The longer plan begins as the shorter one does and goes on from where it ends.
        var longest = Weeks("three-months");

        Weeks("month").Should().Equal(longest.Take(4));
        Weeks("two-months").Should().Equal(longest.Take(8));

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
    public void EveryWeekOfAPlan_OpensWithAProgramForTheWholeBody_AndNamesNoProgramTwice()
    {
        // Whoever trains two days a week does the first two programs of each week: the first of
        // them must not be a week of legs alone.
        foreach (var week in Catalog.Plans.SelectMany(p => p.Weeks))
        {
            var first = Catalog.FindWorkout(week.Days[0].Workout)!;
            first.Exercises.Select(id => Catalog.Exercise(id).Group).Distinct().Should().HaveCountGreaterThanOrEqualTo(3);
            week.Days.Select(d => d.Workout).Should().OnlyHaveUniqueItems();
        }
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
    public void ExercisesHeldOnEachSide_AreTheFiveOfTheSpec()
    {
        Catalog.Exercises.Where(e => e.Sides == ExerciseSides.Each).Select(e => e.Id)
            .Should().BeEquivalentTo(["side-plank", "hip-flexor-stretch", "donkey-kicks", "fire-hydrant", "side-crunch"]);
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
    /// </summary>
    [Fact]
    public void TheDifficultyOfEveryExercise_IsTheOneTheSpecGivesASourceFor()
    {
        (ExerciseDifficulty Difficulty, string[] Exercises)[] expected =
        [
            (ExerciseDifficulty.Warmup,
            [
                "march-arm-swings", "arm-circles", "torso-twists", "hip-circles", "childs-pose", "cat-cow", "cobra",
                "seated-forward-fold", "hip-flexor-stretch", "downward-dog"
            ]),
            (ExerciseDifficulty.Easy,
            [
                "jumping-jacks", "butt-kicks", "skater-jumps", "squat", "reverse-lunges", "glute-bridge", "calf-raises",
                "knee-push-up", "superman", "plank", "side-plank", "crunches", "bicycle-crunches", "dead-bug", "bird-dog",
                "donkey-kicks", "fire-hydrant", "side-crunch", "back-extension"
            ]),
            (ExerciseDifficulty.Medium,
            [
                "high-knees", "mountain-climbers", "burpee-no-jump", "jump-squat", "forward-lunges", "side-lunges",
                "push-up", "pike-push-up", "floor-dips", "leg-raises", "russian-twists", "plank-shoulder-taps",
                "wide-push-up"
            ]),
            (ExerciseDifficulty.Hard,
                ["burpee", "push-up-rotation", "burpee-no-push-up", "split-squat-jumps", "dive-bomber-push-up"])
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
