using System;
using Diarion.Models;
using Diarion.Services;
using Diarion.ViewModels;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

public class DiaryEntryViewModelTests
{
    [Fact]
    public void FoodTrackerProperties_ShouldUpdateModelCorrectly()
    {
        // Arrange
        var model = new DiaryEntry();
        var viewModel = new DiaryEntryViewModel(model);

        // Act & Assert Breakfast
        viewModel.IsBreakfastDone = true;
        viewModel.BreakfastFood = "Eggs";
        viewModel.IsBreakfastDone.Should().BeTrue();
        model.IsBreakfastDone.Should().BeTrue();
        model.BreakfastFood.Should().Be("Eggs");

        // Act & Assert Lunch
        viewModel.IsLunchDone = true;
        viewModel.LunchFood = "Salad";
        viewModel.IsLunchDone.Should().BeTrue();
        model.IsLunchDone.Should().BeTrue();
        model.LunchFood.Should().Be("Salad");

        // Act & Assert Dinner
        viewModel.IsDinnerDone = true;
        viewModel.DinnerFood = "Chicken";
        viewModel.IsDinnerDone.Should().BeTrue();
        model.IsDinnerDone.Should().BeTrue();
        model.DinnerFood.Should().Be("Chicken");
    }

    // ---- the night Apple Health measured, in the sleep block's own fields (spec 23, D17) ----

    private static readonly TimeSpan MeasuredStart = new(23, 15, 0);
    private static readonly TimeSpan MeasuredEnd = new(6, 50, 0);

    [Fact]
    public void AMeasuredNight_FillsTheFieldsAndTheLength_AndIsNotWrittenIntoTheEntry()
    {
        var model = new DiaryEntry();
        var viewModel = new DiaryEntryViewModel(model);

        viewModel.ShowMeasuredSleep(MeasuredStart, MeasuredEnd, 7.2);

        viewModel.ShownSleepStart.Should().Be(MeasuredStart);
        viewModel.ShownSleepEnd.Should().Be(MeasuredEnd);
        viewModel.HasShownSleepStart.Should().BeTrue();
        viewModel.IsShownSleepEndEmpty.Should().BeFalse();
        viewModel.SleepStartTime.Should().Be(MeasuredStart, "the picker opens at what the field shows");
        viewModel.SleepEndTime.Should().Be(MeasuredEnd);
        viewModel.SleepDurationText.Should().StartWith("07 ").And.Contain(" 35 ", "from 23:15 to 06:50, the way a typed night is counted");

        viewModel.SleepStart.Should().BeNull();
        viewModel.SleepEnd.Should().BeNull();
        viewModel.HasSleepStart.Should().BeFalse("nothing is typed");
        viewModel.SyncToModel();
        model.SleepStart.Should().BeNull();
        model.SleepEnd.Should().BeNull();
    }

    [Fact]
    public void ATypedTime_TakesThePlaceOfTheMeasuredOne_EachFieldByItself()
    {
        var model = new DiaryEntry();
        var viewModel = new DiaryEntryViewModel(model);
        viewModel.ShowMeasuredSleep(MeasuredStart, MeasuredEnd, 7.2);

        viewModel.SleepStartTime = new TimeSpan(23, 50, 0);

        viewModel.ShownSleepStart.Should().Be(new TimeSpan(23, 50, 0));
        model.SleepStart.Should().Be(new TimeSpan(23, 50, 0), "what is picked in the field is typed");
        viewModel.ShownSleepEnd.Should().Be(MeasuredEnd, "the other field still shows what Health measured");
        model.SleepEnd.Should().BeNull();
        viewModel.SleepDurationText.Should().StartWith("07 ").And.Contain(" 00 ");
    }

    [Fact]
    public void ThePickerHandingBackTheTimeItShows_TypesNothing()
    {
        // A two-way binding gives back the value it was just given; on Windows the picker does too.
        // In a sandbox run that turned the measured night into a typed one and saved the day.
        var model = new DiaryEntry();
        var viewModel = new DiaryEntryViewModel(model);
        viewModel.ShowMeasuredSleep(MeasuredStart, MeasuredEnd, 7.2);

        viewModel.SleepStartTime = MeasuredStart;
        viewModel.SleepEndTime = MeasuredEnd;

        viewModel.SleepStart.Should().BeNull();
        viewModel.SleepEnd.Should().BeNull();
        model.SleepStart.Should().BeNull();
        model.SleepEnd.Should().BeNull();
    }

    [Fact]
    public void ThePickerHandingBackMidnight_ToAnEmptyField_TypesNothing()
    {
        var model = new DiaryEntry();
        var viewModel = new DiaryEntryViewModel(model);

        viewModel.SleepStartTime = TimeSpan.Zero;
        viewModel.SleepEndTime = TimeSpan.Zero;

        viewModel.HasSleepStart.Should().BeFalse();
        viewModel.HasSleepEnd.Should().BeFalse();
        model.SleepStart.Should().BeNull();
    }

    [Fact]
    public void ATypedNight_IsNotChangedByAMeasuredOne()
    {
        var viewModel = new DiaryEntryViewModel(new DiaryEntry
        {
            SleepStart = new TimeSpan(22, 0, 0),
            SleepEnd = new TimeSpan(6, 0, 0),
        });

        viewModel.ShowMeasuredSleep(MeasuredStart, MeasuredEnd, 7.2);

        viewModel.ShownSleepStart.Should().Be(new TimeSpan(22, 0, 0));
        viewModel.ShownSleepEnd.Should().Be(new TimeSpan(6, 0, 0));
        viewModel.SleepDurationText.Should().StartWith("08 ");
    }

    [Fact]
    public void AMeasuredNightKeptWithoutItsTimes_ShowsItsHours_AndEmptyFields()
    {
        var viewModel = new DiaryEntryViewModel(new DiaryEntry());

        viewModel.ShowMeasuredSleep(null, null, 7.42);

        viewModel.SleepDurationText.Should().StartWith("07 ").And.Contain(" 25 ");
        viewModel.IsShownSleepStartEmpty.Should().BeTrue();
        viewModel.IsShownSleepEndEmpty.Should().BeTrue();
        viewModel.SleepStartTime.Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public void TakingTheMeasuredNightAway_EmptiesTheFieldsAgain()
    {
        var viewModel = new DiaryEntryViewModel(new DiaryEntry());
        viewModel.ShowMeasuredSleep(MeasuredStart, MeasuredEnd, 7.2);

        viewModel.ShowMeasuredSleep(null, null, null);

        viewModel.HasShownSleepStart.Should().BeFalse();
        viewModel.HasShownSleepEnd.Should().BeFalse();
        viewModel.SleepDurationText.Should().BeEmpty();
    }

    [Fact]
    public void AMeasuredNight_AnnouncesOnlyWhatIsNotTheEntrysOwn()
    {
        var viewModel = new DiaryEntryViewModel(new DiaryEntry());
        var raised = new System.Collections.Generic.List<string?>();
        viewModel.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        viewModel.ShowMeasuredSleep(MeasuredStart, MeasuredEnd, 7.2);

        raised.Should().BeEquivalentTo(DiaryEntryViewModel.MeasuredSleepProperties);
        raised.Should().NotContain(nameof(DiaryEntryViewModel.SleepStart)).And.NotContain(nameof(DiaryEntryViewModel.SleepEnd));

        // The same night again changes nothing and announces nothing.
        raised.Clear();
        viewModel.ShowMeasuredSleep(MeasuredStart, MeasuredEnd, 7.2);
        raised.Should().BeEmpty();
    }

    // ---- the stars the measured night's score gives (spec 23, D19) ----

    [Fact]
    public void TheStarsOfAMeasuredNight_AreShownWhereThePersonSetNone_AndAreNotWrittenIntoTheEntry()
    {
        var model = new DiaryEntry();
        var viewModel = new DiaryEntryViewModel(model);

        viewModel.ShowMeasuredSleep(MeasuredStart, MeasuredEnd, 7.2, 4);

        viewModel.ShownSleepQuality.Should().Be(4);
        viewModel.SleepQuality.Should().Be(0, "nobody set a star");
        viewModel.SyncToModel();
        model.SleepQuality.Should().Be(0);
    }

    [Fact]
    public void StarsThePersonSets_ComeFirst_AndTakenAwayLeaveTheMeasuredOnes()
    {
        var model = new DiaryEntry();
        var viewModel = new DiaryEntryViewModel(model);
        viewModel.ShowMeasuredSleep(MeasuredStart, MeasuredEnd, 7.2, 4);

        viewModel.ShownSleepQuality = 2;

        viewModel.SleepQuality.Should().Be(2);
        viewModel.ShownSleepQuality.Should().Be(2);
        model.SleepQuality.Should().Be(2);

        var raised = new System.Collections.Generic.List<string?>();
        viewModel.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        viewModel.ShownSleepQuality = 0;

        viewModel.SleepQuality.Should().Be(0);
        viewModel.ShownSleepQuality.Should().Be(4, "the measured stars show again");
        raised.Should().Contain(nameof(DiaryEntryViewModel.ShownSleepQuality), "the stars on screen are told what stands now");
    }

    [Fact]
    public void TheStarsTheFieldAlreadyShows_HandedBack_AreNotTakenAsSet()
    {
        // A two-way binding hands the value it was just given straight back, as with the times.
        var model = new DiaryEntry();
        var viewModel = new DiaryEntryViewModel(model);
        viewModel.ShowMeasuredSleep(MeasuredStart, MeasuredEnd, 7.2, 4);

        viewModel.ShownSleepQuality = 4;

        viewModel.SleepQuality.Should().Be(0);
        model.SleepQuality.Should().Be(0);
    }

    [Fact]
    public void WithoutAMeasuredNight_TheStarsAreThePersonsOwn()
    {
        var viewModel = new DiaryEntryViewModel(new DiaryEntry { SleepQuality = 3 });

        viewModel.ShownSleepQuality.Should().Be(3);

        viewModel.ShownSleepQuality = 0;

        viewModel.SleepQuality.Should().Be(0);
        viewModel.ShownSleepQuality.Should().Be(0);
    }

    [Fact]
    public void SleepTrackerProperties_ShouldUpdateModelCorrectly()
    {
        // Arrange
        var model = new DiaryEntry();
        var viewModel = new DiaryEntryViewModel(model);

        var start = new TimeSpan(22, 0, 0);
        var end = new TimeSpan(6, 0, 0);

        // Act
        viewModel.SleepStart = start;
        viewModel.SleepEnd = end;
        viewModel.SleepQuality = 4;

        // Assert
        viewModel.HasSleepStart.Should().BeTrue();
        model.SleepStart.Should().Be(start);
        model.SleepEnd.Should().Be(end);
        model.SleepQuality.Should().Be(4);
    }

    [Fact]
    public void SelectEmotion_SetsEmotionAndPersistsToModelOnSync()
    {
        var model = new DiaryEntry();
        var viewModel = new DiaryEntryViewModel(model);

        viewModel.SelectEmotionCommand.Execute(Emotion.Sad);

        viewModel.Emotion.Should().Be(Emotion.Sad);
        viewModel.SyncToModel();
        model.Emotion.Should().Be(Emotion.Sad);
    }

    [Fact]
    public void PromptFields_RoundTripThroughTheModel()
    {
        var model = new DiaryEntry { PromptResourceKey = "PromptCbt03", PromptAnswer = "stored answer" };

        var viewModel = new DiaryEntryViewModel(model);
        viewModel.PromptResourceKey.Should().Be("PromptCbt03");
        viewModel.PromptAnswer.Should().Be("stored answer");

        viewModel.PromptResourceKey = "PromptOpen07";
        viewModel.PromptAnswer = "edited";
        viewModel.SyncToModel();

        model.PromptResourceKey.Should().Be("PromptOpen07");
        model.PromptAnswer.Should().Be("edited");
    }

    // --- Hourly mood ---

    [Fact]
    public void HourlyMood_MaterialisesEveryWakingHour_AndSeedsFromTheModel()
    {
        var model = new DiaryEntry
        {
            HourlyMood = { new HourMood { Hour = 14, Mood = Emotion.Sad } }
        };

        var viewModel = new DiaryEntryViewModel(model);

        viewModel.HourlyMood.Should().HaveCount(DiaryEntryViewModel.LastHour - DiaryEntryViewModel.FirstHour + 1);
        viewModel.HourlyMood.First().Hour.Should().Be(DiaryEntryViewModel.FirstHour);
        viewModel.HourlyMood.Last().Hour.Should().Be(DiaryEntryViewModel.LastHour);
        viewModel.HourlyMood.Single(h => h.Hour == 14).Mood.Should().Be(Emotion.Sad);
        viewModel.HourlyMood.Single(h => h.Hour == 9).Mood.Should().Be(Emotion.None);
    }

    [Fact]
    public void SelectEmotion_WithNoHourSelected_SetsTheDayScalar()
    {
        var viewModel = new DiaryEntryViewModel(new DiaryEntry());

        viewModel.SelectEmotionCommand.Execute(Emotion.Happy);

        viewModel.Emotion.Should().Be(Emotion.Happy);
        viewModel.HourlyMood.Should().OnlyContain(h => h.Mood == Emotion.None);
    }

    [Fact]
    public void SelectEmotion_WithAnHourSelected_WritesThatHourAndLeavesTheScalar()
    {
        var viewModel = new DiaryEntryViewModel(new DiaryEntry { Emotion = Emotion.Calm });

        viewModel.SelectHourCommand.Execute(viewModel.HourlyMood.Single(h => h.Hour == 14));
        viewModel.SelectEmotionCommand.Execute(Emotion.Sad);

        viewModel.HourlyMood.Single(h => h.Hour == 14).Mood.Should().Be(Emotion.Sad);
        viewModel.Emotion.Should().Be(Emotion.Calm, "the day-level summary stays the user's own");
        viewModel.Model.HourlyMood.Should().ContainSingle(h => h.Hour == 14 && h.Mood == Emotion.Sad);
    }

    [Fact]
    public void ClearMood_OnAnHour_ClearsIt()
    {
        // Clearing is its own action since the mood row (spec 18); faces and chips only set.
        // See MoodPickerViewModelTests for the rest of the row.
        var viewModel = new DiaryEntryViewModel(new DiaryEntry());
        viewModel.SelectHourCommand.Execute(viewModel.HourlyMood.Single(h => h.Hour == 9));

        viewModel.SelectQuadrantCommand.Execute(EmotionQuadrant.UnpleasantEnergetic);
        viewModel.ClearMoodCommand.Execute(null);

        viewModel.HourlyMood.Single(h => h.Hour == 9).Mood.Should().Be(Emotion.None);
        viewModel.Model.HourlyMood.Should().BeEmpty("cleared hours are not stored");
    }

    [Fact]
    public void SelectHour_TappingTheSameHourAgain_ReturnsToDayLevel()
    {
        var viewModel = new DiaryEntryViewModel(new DiaryEntry());
        var slot = viewModel.HourlyMood.Single(h => h.Hour == 11);

        viewModel.SelectHourCommand.Execute(slot);
        viewModel.IsHourSelected.Should().BeTrue();

        viewModel.SelectHourCommand.Execute(slot);

        viewModel.IsHourSelected.Should().BeFalse();
        viewModel.HourlyMood.Should().OnlyContain(h => !h.IsSelected);
    }

    [Fact]
    public void CurrentMood_FollowsTheSelectedHour_ThenReturnsToTheDay()
    {
        var viewModel = new DiaryEntryViewModel(new DiaryEntry { Emotion = Emotion.Happy });
        var slot = viewModel.HourlyMood.Single(h => h.Hour == 20);

        viewModel.CurrentMood.Should().Be(Emotion.Happy);

        viewModel.SelectHourCommand.Execute(slot);
        viewModel.CurrentMood.Should().Be(Emotion.None, "that hour has nothing logged yet");

        viewModel.SelectEmotionCommand.Execute(Emotion.Anxious);
        viewModel.CurrentMood.Should().Be(Emotion.Anxious);

        viewModel.SelectHourCommand.Execute(slot);
        viewModel.CurrentMood.Should().Be(Emotion.Happy);
    }

    [Fact]
    public void HealthNotes_RoundTripThroughTheModel()
    {
        var model = new DiaryEntry { HealthNotes = "sore throat" };
        var viewModel = new DiaryEntryViewModel(model);

        viewModel.HealthNotes.Should().Be("sore throat");

        viewModel.HealthNotes = "better by evening";
        model.HealthNotes.Should().Be("better by evening");

        viewModel.SyncToModel();
        model.HealthNotes.Should().Be("better by evening");
    }

    [Fact]
    public void HasCycleDay_FollowsTheNumberTheDayScreenWrote()
    {
        // The health block's cycle row hangs off this: no number, no row.
        var viewModel = new DiaryEntryViewModel(new DiaryEntry());
        viewModel.HasCycleDay.Should().BeFalse();

        var raised = new List<string?>();
        viewModel.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        viewModel.CycleDay = "14";

        viewModel.HasCycleDay.Should().BeTrue();
        raised.Should().Contain(nameof(DiaryEntryViewModel.HasCycleDay));

        viewModel.CycleDay = string.Empty;
        viewModel.HasCycleDay.Should().BeFalse();
    }

    [Fact]
    public void SyncToModel_CopiesHourlyMood()
    {
        // The original defect: hourly mood was modelled and read, but SyncToModel never copied it,
        // so nothing the user could do would ever persist a value.
        var model = new DiaryEntry();
        var viewModel = new DiaryEntryViewModel(model);
        viewModel.HourlyMood.Single(h => h.Hour == 8).Mood = Emotion.Calm;

        viewModel.SyncToModel();

        model.HourlyMood.Should().ContainSingle(h => h.Hour == 8 && h.Mood == Emotion.Calm);
    }

    /// <summary>
    /// A stand-in for the seeded collection: ten prompts per category, all long-standing. Held as one
    /// instance per test — prompts are referenced by id, so a rebuilt library would resolve to nothing.
    /// Both languages carry the same text so assertions do not depend on the ambient culture.
    /// </summary>
    private readonly PromptLibrary _library = BuildLibrary();

    private static PromptLibrary BuildLibrary()
    {
        var prompts = new List<GuidedPrompt>();
        foreach (var (category, keys) in PromptCatalog.SeedKeys)
        {
            foreach (var key in keys)
            {
                prompts.Add(new GuidedPrompt
                {
                    ResourceKey = key,
                    Category = category,
                    TextEn = $"question {key}",
                    TextUk = $"question {key}",
                    CreatedAt = DateTime.MinValue
                });
            }
        }

        return new PromptLibrary(prompts);
    }

    private PromptCategory? CategoryOf(DiaryEntryViewModel vm) =>
        _library.Find(vm.PromptResourceKey)?.Category;

    [Fact]
    public void HourlyMood_DrivesThePromptCategory()
    {
        // PromptSelector has always preferred the hourly scale; until now that branch was unreachable.
        var viewModel = new DiaryEntryViewModel(new DiaryEntry { Date = new DateTime(2026, 7, 15), Emotion = Emotion.Happy }, _library);
        CategoryOf(viewModel).Should().NotBe(PromptCategory.CbtReframe);

        viewModel.SelectHourCommand.Execute(viewModel.HourlyMood.Single(h => h.Hour == 10));
        viewModel.SelectEmotionCommand.Execute(Emotion.Anxious);

        CategoryOf(viewModel).Should().Be(PromptCategory.CbtReframe);
    }

    [Fact]
    public void NewEntry_GetsAPromptImmediately()
    {
        var viewModel = new DiaryEntryViewModel(new DiaryEntry { Date = new DateTime(2026, 7, 15) }, _library);

        viewModel.PromptResourceKey.Should().NotBeNullOrEmpty();
        viewModel.PromptText.Should().NotBeNullOrWhiteSpace();
        viewModel.HasPrompt.Should().BeTrue();
    }

    [Fact]
    public void WithoutALibrary_ThereIsNoPromptToShow()
    {
        // Constructible from a bare entry, e.g. in tests and any screen that has no prompt service.
        var viewModel = new DiaryEntryViewModel(new DiaryEntry { Date = new DateTime(2026, 7, 15) });

        viewModel.PromptResourceKey.Should().BeEmpty();
        viewModel.HasPrompt.Should().BeFalse();
    }

    [Fact]
    public void LegacyResourceKeyOnAnEntry_StillResolves()
    {
        // Entries written before prompts moved into the database reference a built-in by resource key.
        var model = new DiaryEntry
        {
            Date = new DateTime(2026, 7, 15),
            Emotion = Emotion.Sad,
            PromptResourceKey = "PromptCbt03",
            PromptAnswer = "already answered"
        };

        var viewModel = new DiaryEntryViewModel(model, _library);

        viewModel.PromptResourceKey.Should().Be("PromptCbt03");
        viewModel.PromptText.Should().Be("question PromptCbt03");
    }

    [Fact]
    public void RecordingALowMood_SwitchesThePromptToReframing()
    {
        var viewModel = new DiaryEntryViewModel(new DiaryEntry { Date = new DateTime(2026, 7, 15) }, _library);
        CategoryOf(viewModel).Should().Be(PromptCategory.OpenReflection);

        // Mood is normally recorded after the day screen has already opened.
        viewModel.Emotion = Emotion.Anxious;

        CategoryOf(viewModel).Should().Be(PromptCategory.CbtReframe);
    }

    [Fact]
    public void RecordingSadness_SwitchesThePromptToRest()
    {
        // Spec 18, phase 5: unpleasant and calm is a day for recovery, not for arguing with a thought.
        var viewModel = new DiaryEntryViewModel(new DiaryEntry { Date = new DateTime(2026, 7, 15) }, _library);
        CategoryOf(viewModel).Should().Be(PromptCategory.OpenReflection);

        viewModel.Emotion = Emotion.Sad;

        CategoryOf(viewModel).Should().Be(PromptCategory.Restoration);
    }

    [Fact]
    public void OnceAnswered_ThePromptStopsChanging()
    {
        var viewModel = new DiaryEntryViewModel(new DiaryEntry { Date = new DateTime(2026, 7, 15) }, _library);
        viewModel.PromptAnswer = "half-written thought";
        var answering = viewModel.PromptResourceKey;

        viewModel.Emotion = Emotion.Sad;

        viewModel.PromptResourceKey.Should().Be(answering,
            "the question must not change under someone who is already answering it");
    }

    [Fact]
    public void StoredPromptSurvivesReload_WhenItStillSuitsTheMood()
    {
        var library = _library;
        var model = new DiaryEntry { Date = new DateTime(2026, 7, 15), Emotion = Emotion.Sad };
        var first = new DiaryEntryViewModel(model, library);
        first.ShufflePromptCommand.Execute(null);
        var shuffled = first.PromptResourceKey;
        first.SyncToModel();

        var reloaded = new DiaryEntryViewModel(model, library);

        reloaded.PromptResourceKey.Should().Be(shuffled);
    }

    [Fact]
    public void ShufflePrompt_MovesWithinTheSameCategory()
    {
        var viewModel = new DiaryEntryViewModel(new DiaryEntry { Date = new DateTime(2026, 7, 15), Emotion = Emotion.Sad }, _library);
        var before = viewModel.PromptResourceKey;

        viewModel.ShufflePromptCommand.Execute(null);

        viewModel.PromptResourceKey.Should().NotBe(before);
        CategoryOf(viewModel).Should().Be(PromptCategory.Restoration);
    }

    [Theory]
    [InlineData(Emotion.Happy, 2)]
    [InlineData(Emotion.Calm, 1)]
    [InlineData(Emotion.Anxious, -1)]
    [InlineData(Emotion.Sad, -2)]
    [InlineData(Emotion.Angry, -2)]
    [InlineData(Emotion.None, 0)]
    public void ToValence_MapsEmotionToScore(Emotion emotion, int expected)
    {
        emotion.ToValence().Should().Be(expected);
    }
}
