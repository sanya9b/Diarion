using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// Names of exercises, workouts, plans, levels and groups (spec 22, R1): the catalogue holds ids, the
/// resources hold the words, and nothing but these tests keeps the two in step. Each language is read
/// with <c>tryParents: false</c>, like <see cref="AppResourcesCompletenessTests"/>, so a name missing
/// in Ukrainian cannot hide behind the English one.
/// </summary>
public class WorkoutTextTests : IDisposable
{
    private static readonly WorkoutCatalog Catalog = WorkoutCatalog.LoadEmbedded();

    private readonly CultureInfo? _previous = AppResources.Culture;

    public void Dispose() => AppResources.Culture = _previous;

    /// <summary>The strings of one language alone; an empty name is the neutral, English set.</summary>
    private static Dictionary<string, string> Strings(string culture)
    {
        var set = AppResources.ResourceManager.GetResourceSet(
            culture.Length == 0 ? CultureInfo.InvariantCulture : new CultureInfo(culture),
            createIfNotExists: true,
            tryParents: false);
        set.Should().NotBeNull($"the resources for '{culture}' must be compiled into the assembly");

        return set!.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => e.Value as string ?? string.Empty);
    }

    private static IEnumerable<string> ExerciseKeys =>
        Catalog.Exercises.Select(e => WorkoutText.ResourceKey(WorkoutText.ExerciseKeyPrefix, e.Id));

    /// <summary>
    /// The circuits of the catalogue and the workouts by sets, which are written in code (R19) and
    /// take their names from the same prefix: a card of either kind shows a name of this list.
    /// </summary>
    private static IEnumerable<string> WorkoutKeys =>
        Catalog.Workouts.Select(w => w.Id).Concat(SetWorkouts.All.Select(w => w.Id))
            .Select(id => WorkoutText.ResourceKey(WorkoutText.WorkoutKeyPrefix, id));

    private static IEnumerable<string> PlanKeys =>
        Catalog.Plans.Select(p => WorkoutText.ResourceKey(WorkoutText.PlanKeyPrefix, p.Id));

    [Theory]
    [InlineData("")]
    [InlineData("uk")]
    public void EverythingTheCatalogueNames_HasItsWords(string culture)
    {
        var strings = Strings(culture);

        var keys = ExerciseKeys
            .Concat(WorkoutKeys)
            .Concat(PlanKeys)
            .Concat(Enum.GetValues<WorkoutLevel>().Select(l => WorkoutText.LevelKeyPrefix + l))
            .Concat(Enum.GetValues<ExerciseGroup>().Select(g => WorkoutText.GroupKeyPrefix + g))
            .Concat(Enum.GetValues<ExerciseDifficulty>().Select(d => WorkoutText.DifficultyKeyPrefix + d))
            .Concat(Enum.GetValues<WorkoutEquipment>().Select(e => WorkoutText.EquipmentKeyPrefix + e))
            .ToList();

        keys.Should().HaveCountGreaterThan(50, "39 exercises, 9 workouts, 3 plans, 3 levels and 6 groups");
        keys.Where(key => !strings.TryGetValue(key, out var name) || string.IsNullOrWhiteSpace(name))
            .Should().BeEmpty("every id of the catalogue needs a name in this language");
    }

    [Theory]
    [InlineData("")]
    [InlineData("uk")]
    public void EveryKindOfWorkoutsStillToCome_SaysInALineWhatItWillHold(string culture)
    {
        var strings = Strings(culture);

        Catalog.Kinds.Where(k => !k.Available)
            .Select(k => WorkoutText.EquipmentAboutKeyPrefix + k.Equipment)
            .Where(key => !strings.TryGetValue(key, out var line) || string.IsNullOrWhiteSpace(line))
            .Should().BeEmpty("a card with a name alone looks unfinished");
    }

    [Theory]
    [InlineData("uk", "Без інвентарю", "Турнік і бруси", "Гантелі та штанга")]
    [InlineData("en", "No equipment", "Pull-up bar and dip bars", "Dumbbells and barbell")]
    public void EquipmentName_SaysWhatAKindOfWorkoutsNeeds(string language, string none, string bars, string weights)
    {
        AppResources.Culture = new CultureInfo(language);

        WorkoutText.EquipmentName(WorkoutEquipment.None).Should().Be(none);
        WorkoutText.EquipmentName(WorkoutEquipment.BarAndDips).Should().Be(bars);
        WorkoutText.EquipmentName(WorkoutEquipment.Weights).Should().Be(weights);
    }

    [Fact]
    public void EquipmentAbout_IsEmptyForAKindWithNoLineOfItsOwn()
    {
        AppResources.Culture = new CultureInfo("uk");

        WorkoutText.EquipmentAbout(WorkoutEquipment.None).Should().BeEmpty();
        WorkoutText.EquipmentAbout(WorkoutEquipment.Weights).Should().Be("Силові програми з вагою");
    }

    [Theory]
    [InlineData("")]
    [InlineData("uk")]
    public void EveryWorkoutTheScreenOffers_SaysInALineWhatItIs(string culture)
    {
        var strings = Strings(culture);

        Catalog.FeaturedWorkouts
            .Select(w => WorkoutText.ResourceKey(WorkoutText.AboutKeyPrefix, w.Id))
            .Where(key => !strings.TryGetValue(key, out var line) || string.IsNullOrWhiteSpace(line))
            .Should().BeEmpty("a name alone does not say what one is about to do");
    }

    [Fact]
    public void AWorkoutWithoutALine_HasAnEmptyOne_NotItsId()
    {
        WorkoutText.WorkoutAbout("no-such-workout").Should().BeEmpty();
        WorkoutText.WorkoutAbout(null).Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("uk")]
    public void NoNameIsLeftBehind_ByAnIdTheCatalogueDropped(string culture)
    {
        // "WorkoutCatalog…" keys are names of catalogue ids and of the workouts by sets, and nothing
        // else; a label of a screen takes another prefix. A name whose exercise is gone would
        // otherwise stay for ever.
        var expected = ExerciseKeys.Concat(WorkoutKeys).Concat(PlanKeys).ToHashSet();

        Strings(culture).Keys.Where(key => key.StartsWith("WorkoutCatalog", StringComparison.Ordinal))
            .Should().BeEquivalentTo(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("uk")]
    public void NoTwoExercisesOrWorkouts_ShareAName_AndAPlanNameIsOfOneGoal(string culture)
    {
        var strings = Strings(culture);

        // Within a kind only: the workout «Кор» and the group «Кор» are the same word on purpose.
        foreach (var keys in new[] { ExerciseKeys, WorkoutKeys })
        {
            keys.Select(key => strings[key]).Should().OnlyHaveUniqueItems();
        }

        // A plan with a goal goes by the goal's name whatever its length: the page of the plan
        // tells the lengths apart in a row of their own, and elsewhere the count of its workouts
        // stands beside the name. So a name belongs to one goal, every plan of a goal has it, and
        // the general plans, which are named by their length, have one each.
        var named = Catalog.Plans
            .Select(p => (p.Goal, Name: strings[WorkoutText.ResourceKey(WorkoutText.PlanKeyPrefix, p.Id)]))
            .ToList();

        named.Where(p => p.Goal == WorkoutPlanGoal.General).Select(p => p.Name).Should().OnlyHaveUniqueItems();
        named.GroupBy(p => p.Name).Should().OnlyContain(sameName => sameName.Select(p => p.Goal).Distinct().Count() == 1);
        named.Where(p => p.Goal != WorkoutPlanGoal.General).GroupBy(p => p.Goal)
            .Should().OnlyContain(ofGoal => ofGoal.Select(p => p.Name).Distinct().Count() == 1);
    }

    [Fact]
    public void Names_FollowTheLanguageOfTheApp()
    {
        AppResources.Culture = new CultureInfo("uk");
        WorkoutText.ExerciseName("squat").Should().Be("Присідання");
        WorkoutText.ExerciseName("burpee-no-jump").Should().Be("Берпі без стрибка");
        WorkoutText.WorkoutName("classic-circuit").Should().Be("Класичне коло");
        WorkoutText.PlanName("three-months").Should().Be("Три місяці");
        WorkoutText.LevelName(WorkoutLevel.Beginner).Should().Be("Початківець");
        Enum.GetValues<ExerciseDifficulty>().Select(WorkoutText.DifficultyName)
            .Should().Equal("Розминка й розтяжка", "Легкі", "Середні", "Складні");
        WorkoutText.GroupName(ExerciseGroup.Warmup).Should().Be("Розминка");

        AppResources.Culture = new CultureInfo("en");
        WorkoutText.ExerciseName("squat").Should().Be("Squats");
        WorkoutText.ExerciseName("burpee-no-jump").Should().Be("No-jump burpees");
        WorkoutText.WorkoutName("classic-circuit").Should().Be("Classic circuit");
        WorkoutText.PlanName("three-months").Should().Be("Three months");
        WorkoutText.LevelName(WorkoutLevel.Beginner).Should().Be("Beginner");
        Enum.GetValues<ExerciseDifficulty>().Select(WorkoutText.DifficultyName)
            .Should().Equal("Warm-up and stretch", "Easy", "Medium", "Hard");
        WorkoutText.GroupName(ExerciseGroup.Warmup).Should().Be("Warm-up");
    }

    [Theory]
    [InlineData("WorkoutCatalogExercise", "jumping-jacks", "WorkoutCatalogExerciseJumpingJacks")]
    [InlineData("WorkoutCatalogExercise", "squat", "WorkoutCatalogExerciseSquat")]
    [InlineData("WorkoutCatalogExercise", "childs-pose", "WorkoutCatalogExerciseChildsPose")]
    [InlineData("WorkoutCatalogWorkout", "full-body-quiet", "WorkoutCatalogWorkoutFullBodyQuiet")]
    public void ResourceKey_IsThePrefixAndTheIdInPascalCase(string prefix, string id, string expected)
    {
        WorkoutText.ResourceKey(prefix, id).Should().Be(expected);
    }

    [Fact]
    public void AnIdWithoutAName_IsShownAsItIs_AndNoIdAsNothing()
    {
        // A record restored from a newer build may name an exercise this build has never heard of.
        WorkoutText.ExerciseName("handstand-walk").Should().Be("handstand-walk");
        WorkoutText.WorkoutName("custom-0f8fad5bd9cb469fa16570867728950e").Should().Be("custom-0f8fad5bd9cb469fa16570867728950e");
        WorkoutText.PlanName("marathon").Should().Be("marathon");

        // LiteDB hands an empty string back as null.
        WorkoutText.ExerciseName(null).Should().BeEmpty();
        WorkoutText.WorkoutName(string.Empty).Should().BeEmpty();
        WorkoutText.PlanName(null).Should().BeEmpty();
    }

    [Fact]
    public void SessionName_IsTheKeptNameOfABuiltWorkout_OrTheShippedOneInTodaysLanguage()
    {
        var shipped = new WorkoutSessionRecord { WorkoutId = "easy-start" };
        var built = new WorkoutSessionRecord
        {
            WorkoutId = "custom-0f8fad5bd9cb469fa16570867728950e",
            CustomWorkoutId = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"),
            WorkoutName = "Ранкова десятка"
        };

        AppResources.Culture = new CultureInfo("uk");
        WorkoutText.SessionName(shipped).Should().Be("Легкий старт");
        WorkoutText.SessionName(built).Should().Be("Ранкова десятка");

        AppResources.Culture = new CultureInfo("en");
        WorkoutText.SessionName(shipped).Should().Be("Easy start");
        WorkoutText.SessionName(built).Should().Be("Ранкова десятка");
    }

    [Theory]
    [InlineData(1, "1 вправа")]
    [InlineData(2, "2 вправи")]
    [InlineData(4, "4 вправи")]
    [InlineData(5, "5 вправ")]
    [InlineData(11, "11 вправ")]
    [InlineData(12, "12 вправ")]
    [InlineData(14, "14 вправ")]
    [InlineData(21, "21 вправа")]
    [InlineData(22, "22 вправи")]
    [InlineData(25, "25 вправ")]
    public void ExerciseCount_PutsTheUkrainianNounInItsForm(int count, string expected)
    {
        AppResources.Culture = new CultureInfo("uk");

        WorkoutText.ExerciseCount(count).Should().Be(expected);
    }

    [Theory]
    [InlineData(1, "1 exercise")]
    [InlineData(2, "2 exercises")]
    [InlineData(11, "11 exercises")]
    [InlineData(21, "21 exercises")]
    public void ExerciseCount_InEnglish_HasTheSingularForOneOnly(int count, string expected)
    {
        AppResources.Culture = new CultureInfo("en");

        WorkoutText.ExerciseCount(count).Should().Be(expected);
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(59, "0:59")]
    [InlineData(60, "1:00")]
    [InlineData(470, "7:50")]
    [InlineData(480, "8:00")]
    [InlineData(479.2, "8:00")]
    [InlineData(600, "10:00")]
    [InlineData(-3, "0:00")]
    public void Clock_ShowsSecondsAsMinutesAndSeconds_RoundedUpLikeACountdown(double seconds, string expected)
    {
        WorkoutText.Clock(seconds).Should().Be(expected);
    }

    [Theory]
    [InlineData("uk", 30, 10, "Вправа 30 с · відпочинок 10 с")]
    [InlineData("uk", 45, 0, "Вправа 45 с")]
    [InlineData("en", 20, 20, "Exercise 20 s · rest 20 s")]
    [InlineData("en", 40, 0, "Exercise 40 s")]
    public void Pace_SaysTheSecondsOfAnExerciseAndOfARest_AndLeavesOutARestThatIsNotThere(
        string language, int work, int rest, string expected)
    {
        AppResources.Culture = new CultureInfo(language);

        WorkoutText.Pace(work, rest).Should().Be(expected);
    }

    [Theory]
    [InlineData("uk")]
    [InlineData("en")]
    public void EveryMark_HasAName_InBothLanguages(string language)
    {
        AppResources.Culture = new CultureInfo(language);

        var names = Enum.GetValues<WorkoutAchievementKind>().Select(WorkoutText.MarkName).ToList();

        names.Should().OnlyContain(name => name.Length > 0);
        names.Should().OnlyHaveUniqueItems();
        names.Should().NotContain(Enum.GetNames<WorkoutAchievementKind>(), "a kind with no words is shown as its own name");
    }

    [Fact]
    public void MarkName_SaysWhatTheMarkIsFor()
    {
        AppResources.Culture = new CultureInfo("uk");

        WorkoutText.MarkName(WorkoutAchievementKind.FirstWorkout).Should().Be("Перше тренування");
        WorkoutText.MarkName(WorkoutAchievementKind.TenSessions).Should().Be("10 тренувань");
        WorkoutText.MarkName(WorkoutAchievementKind.SevenDayStreak).Should().Be("Серія 7 днів");
        WorkoutText.MarkName(WorkoutAchievementKind.FirstCustomWorkout).Should().Be("Власне тренування");
    }

    [Theory]
    [InlineData("uk", "Усе тіло", "Кор", "Ноги", "Верх тіла", "Кардіо")]
    [InlineData("en", "Whole body", "Core", "Legs", "Upper body", "Cardio")]
    public void FocusName_IsTheGroupsOwnWord_AndTheWholeBodyHasItsOwn(
        string language, string whole, string core, string legs, string upper, string cardio)
    {
        AppResources.Culture = new CultureInfo(language);

        Enum.GetValues<WorkoutFocus>().Select(WorkoutText.FocusName).Should().Equal(whole, core, legs, upper, cardio);
    }

    [Fact]
    public void RatingName_IsTheWordOnTheButton_AndNothingForNoAnswer()
    {
        AppResources.Culture = new CultureInfo("uk");

        WorkoutText.RatingName(WorkoutRating.Easy).Should().Be("Легко");
        WorkoutText.RatingName(WorkoutRating.JustRight).Should().Be("Якраз");
        WorkoutText.RatingName(WorkoutRating.Hard).Should().Be("Важко");
        WorkoutText.RatingName(WorkoutRating.None).Should().BeEmpty();
    }

    [Fact]
    public void Measured_SaysWhatTheWatchMeasured_AndNothingForASessionNobodyMeasured()
    {
        var both = new WorkoutSessionRecord { AverageHeartRate = 121, ActiveCalories = 54.3 };

        AppResources.Culture = new CultureInfo("uk");
        WorkoutText.Measured(both).Should().Be("121 уд/хв · 54 ккал");
        WorkoutText.Measured(new WorkoutSessionRecord { AverageHeartRate = 98 }).Should().Be("98 уд/хв");
        WorkoutText.Measured(new WorkoutSessionRecord { ActiveCalories = 61.5 }).Should().Be("62 ккал");
        WorkoutText.Measured(new WorkoutSessionRecord()).Should().BeEmpty();

        AppResources.Culture = new CultureInfo("en");
        WorkoutText.Measured(both).Should().Be("121 BPM · 54 kcal");
    }
}
