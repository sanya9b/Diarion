using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Messages;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Store;
using Diarion.Services.Workouts;
using Diarion.ViewModels.Workouts;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The screen after a session (spec 22, D5, AC6): how it went, the offer about the level, the mood
/// of the day. A real diary in memory stands behind it, so what the screen writes is read back.
/// </summary>
public class WorkoutSummaryViewModelTests : IDisposable
{
    private static readonly WorkoutCatalog Catalog = WorkoutCatalog.LoadEmbedded();
    private static readonly DateTime Now = new(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc);

    private readonly CultureInfo? _previousCulture = AppResources.Culture;
    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly ProfileService _profiles;
    private readonly WorkoutService _workouts;
    private readonly DiaryService _diary;
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly Mock<IMoodIconSetService> _moodIconSets = new();
    private readonly Mock<INavigationService> _navigation = new();

    public WorkoutSummaryViewModelTests()
    {
        AppResources.Culture = new CultureInfo("uk");
        _profiles = new ProfileService(_db);
        _workouts = new WorkoutService(_db, Catalog, _profiles);
        _diary = new DiaryService(_db, new TodoService(_db), _profiles);
        _moodIconSets.SetupGet(m => m.Current).Returns(MoodIconSet.Emoji);
    }

    public void Dispose()
    {
        AppResources.Culture = _previousCulture;
        _db.Dispose();
    }

    private DateTime Today => _clock.GetLocalNow().Date;

    /// <summary>A whole classic circuit done <paramref name="daysAgo"/> days before today, written to the diary.</summary>
    private Task<WorkoutSessionRecord> Done(int daysAgo, WorkoutLevel level, IWorkoutService? service = null)
    {
        var start = new DateTimeOffset(Now.AddDays(-daysAgo).AddMinutes(-10));
        return (service ?? _workouts).RecordSessionAsync(new WorkoutSessionResult
        {
            WorkoutId = "classic-circuit",
            Level = level,
            StartedAt = start,
            EndedAt = start.AddSeconds(480),
            Completed = true,
            EndedEarly = false,
            PlannedSeconds = 480,
            ActiveSeconds = 480,
            ExercisesDone = 12,
            ExercisesPlanned = 12
        });
    }

    private async Task SetLevel(WorkoutLevel level)
    {
        var profile = await _profiles.GetUserProfileAsync();
        profile.WorkoutLevel = level;
        await _profiles.SaveUserProfileAsync(profile);
    }

    private WorkoutSummaryViewModel Screen(
        WorkoutSessionRecord session, IWorkoutService? workouts = null, IDiaryService? diary = null) =>
        new(workouts ?? _workouts, _profiles, diary ?? _diary, _moodIconSets.Object, _navigation.Object, _clock) { Session = session };

    /// <summary>When a session began on the clock of the tests: the page of the diary and the hour the faces write to.</summary>
    private DateTime Began(WorkoutSessionRecord session) =>
        TimeZoneInfo.ConvertTime(new DateTimeOffset(session.StartedAt), _clock.LocalTimeZone).DateTime;

    // ---- What was done, and how it went ------------------------------------------

    [Fact]
    public async Task TheScreenOpens_WithWhatWasDone_AndNoAnswerYet()
    {
        var screen = Screen(await Done(0, WorkoutLevel.Beginner));

        screen.Title.Should().Be("Класичне коло");
        screen.DurationText.Should().Be("8:00");
        screen.ExercisesText.Should().Be("12 з 12");
        screen.IsRated.Should().BeFalse();
        screen.HasLevelOffer.Should().BeFalse();
    }

    [Fact]
    public async Task OneTap_WritesHowItWent_AndAnotherTapChangesTheAnswer()
    {
        var session = await Done(0, WorkoutLevel.Beginner);
        var screen = Screen(session);

        await screen.RateCommand.ExecuteAsync(WorkoutRating.JustRight);

        screen.IsJustRight.Should().BeTrue();
        (await _workouts.GetSessionsAsync()).Single().Rating.Should().Be(WorkoutRating.JustRight);

        await screen.RateCommand.ExecuteAsync(WorkoutRating.Hard);

        screen.IsHard.Should().BeTrue();
        screen.IsJustRight.Should().BeFalse();
        (await _workouts.GetSessionsAsync()).Single().Rating.Should().Be(WorkoutRating.Hard);
    }

    // ---- The offer about the level (AC6) -------------------------------------------

    [Fact]
    public async Task TwoEasyInARow_OfferTheNextLevel_AndAcceptingMovesThePersonThere()
    {
        var yesterday = await Done(1, WorkoutLevel.Beginner);
        await _workouts.SetRatingAsync(yesterday.Id, WorkoutRating.Easy);
        var screen = Screen(await Done(0, WorkoutLevel.Beginner));

        await screen.RateCommand.ExecuteAsync(WorkoutRating.Easy);

        screen.HasLevelOffer.Should().BeTrue();
        screen.LevelOfferText.Should().Be("Два останні тренування були легкими. Перейти на рівень «Середній»?");

        await screen.AcceptLevelOfferCommand.ExecuteAsync(null);

        screen.HasLevelOffer.Should().BeFalse();
        (await _profiles.GetUserProfileAsync()).WorkoutLevel.Should().Be(WorkoutLevel.Intermediate);
    }

    [Fact]
    public async Task TwoHardInARow_OfferTheLevelBelow_AndDecliningLeavesTheLevelAsItIs()
    {
        await SetLevel(WorkoutLevel.Intermediate);
        var yesterday = await Done(1, WorkoutLevel.Intermediate);
        await _workouts.SetRatingAsync(yesterday.Id, WorkoutRating.Hard);
        var screen = Screen(await Done(0, WorkoutLevel.Intermediate));

        await screen.RateCommand.ExecuteAsync(WorkoutRating.Hard);

        screen.HasLevelOffer.Should().BeTrue();
        screen.LevelOfferText.Should().Be("Два останні тренування були важкими. Перейти на рівень «Початківець»?");

        screen.DeclineLevelOfferCommand.Execute(null);

        screen.HasLevelOffer.Should().BeFalse();
        (await _profiles.GetUserProfileAsync()).WorkoutLevel.Should().Be(WorkoutLevel.Intermediate);
    }

    [Fact]
    public async Task OneEasy_OrEasyAfterJustRight_OffersNothing()
    {
        var yesterday = await Done(1, WorkoutLevel.Beginner);
        await _workouts.SetRatingAsync(yesterday.Id, WorkoutRating.JustRight);
        var screen = Screen(await Done(0, WorkoutLevel.Beginner));

        await screen.RateCommand.ExecuteAsync(WorkoutRating.Easy);

        screen.HasLevelOffer.Should().BeFalse();
    }

    [Theory]
    [InlineData(WorkoutLevel.Advanced, WorkoutRating.Easy)]
    [InlineData(WorkoutLevel.Beginner, WorkoutRating.Hard)]
    public async Task WhereThereIsNowhereToGo_NothingIsOffered(WorkoutLevel level, WorkoutRating rating)
    {
        await SetLevel(level);
        var yesterday = await Done(1, level);
        await _workouts.SetRatingAsync(yesterday.Id, rating);
        var screen = Screen(await Done(0, level));

        await screen.RateCommand.ExecuteAsync(rating);

        screen.HasLevelOffer.Should().BeFalse();
    }

    [Fact]
    public async Task ChangingTheAnswer_TakesTheOfferBack()
    {
        var yesterday = await Done(1, WorkoutLevel.Beginner);
        await _workouts.SetRatingAsync(yesterday.Id, WorkoutRating.Easy);
        var screen = Screen(await Done(0, WorkoutLevel.Beginner));
        await screen.RateCommand.ExecuteAsync(WorkoutRating.Easy);
        screen.HasLevelOffer.Should().BeTrue();

        await screen.RateCommand.ExecuteAsync(WorkoutRating.JustRight);

        screen.HasLevelOffer.Should().BeFalse();
        await screen.AcceptLevelOfferCommand.ExecuteAsync(null);
        (await _profiles.GetUserProfileAsync()).WorkoutLevel.Should().Be(WorkoutLevel.Beginner);
    }

    [Fact]
    public async Task InAReadOnlyDiary_TheAnswerIsNotTaken_AndThePaywallIsAskedFor()
    {
        var session = await Done(0, WorkoutLevel.Beginner);
        var refusing = new WorkoutService(_db, Catalog, _profiles, new RefusingGuard());
        var screen = Screen(session, refusing);
        using var paywall = new PaywallRequests();

        await screen.RateCommand.ExecuteAsync(WorkoutRating.Easy);

        screen.IsRated.Should().BeFalse();
        paywall.Reasons.Should().Equal(PaywallReason.WriteBlocked);
        (await _workouts.GetSessionsAsync()).Single().Rating.Should().Be(WorkoutRating.None);
    }

    // ---- The mood of the hour of the workout ----------------------------------------

    [Fact]
    public async Task AFace_WritesTheMoodIntoTheHourOfTheWorkout_AndLeavesTheMoodOfTheDayAlone()
    {
        var session = await Done(0, WorkoutLevel.Beginner);
        var began = Began(session);
        var entry = await _diary.GetEntryForDateAsync(began.Date);
        entry.Emotion = EmotionQuadrant.PleasantCalm.Representative();
        entry.Gratitude = "ранкова кава";
        await _diary.SaveEntryAsync(entry);
        var screen = Screen(session);
        await screen.LoadAsync();

        screen.Day!.CurrentQuadrant.Should().Be(EmotionQuadrant.None, "the faces show the hour of the workout, and nothing is written there yet");

        await screen.SelectMoodCommand.ExecuteAsync(EmotionQuadrant.PleasantEnergetic);

        screen.Day.CurrentQuadrant.Should().Be(EmotionQuadrant.PleasantEnergetic);
        screen.Day.IsRefinementOpen.Should().BeFalse("the precise states belong to the home screen");
        var saved = await _diary.GetEntryForDateAsync(began.Date);
        saved.HourlyMood.Should().BeEquivalentTo(
            new[] { new HourMood { Hour = began.Hour, Mood = EmotionQuadrant.PleasantEnergetic.Representative() } });
        saved.Emotion.Should().Be(EmotionQuadrant.PleasantCalm.Representative(), "the mood of the day is the person's own answer on the home screen");
        saved.Gratitude.Should().Be("ранкова кава", "the rest of the day's page is left as it was");
    }

    [Fact]
    public async Task TheMoodTheHourAlreadyHas_IsShown_AndTappingItAgainWritesNothing()
    {
        var session = await Done(0, WorkoutLevel.Beginner);
        var began = Began(session);
        var entry = await _diary.GetEntryForDateAsync(began.Date);
        entry.HourlyMood.Add(new HourMood { Hour = began.Hour, Mood = Emotion.Grateful });
        await _diary.SaveEntryAsync(entry);
        var screen = Screen(session);

        await screen.LoadAsync();
        await screen.SelectMoodCommand.ExecuteAsync(EmotionQuadrant.PleasantCalm);

        screen.Day!.CurrentQuadrant.Should().Be(EmotionQuadrant.PleasantCalm);
        screen.Day.IsRefinementOpen.Should().BeFalse();
        var saved = await _diary.GetEntryForDateAsync(began.Date);
        saved.HourlyMood.Should().BeEquivalentTo(
            new[] { new HourMood { Hour = began.Hour, Mood = Emotion.Grateful } },
            "the precise state the person chose on the home screen is not flattened to the face's own");
    }

    [Fact]
    public async Task AnotherFace_ReplacesTheMoodOfTheHour_AndKeepsTheOtherHours()
    {
        var session = await Done(0, WorkoutLevel.Beginner);
        var began = Began(session);
        var other = (began.Hour + 5) % 24;
        var entry = await _diary.GetEntryForDateAsync(began.Date);
        entry.HourlyMood.Add(new HourMood { Hour = began.Hour, Mood = EmotionQuadrant.UnpleasantCalm.Representative() });
        entry.HourlyMood.Add(new HourMood { Hour = other, Mood = Emotion.Grateful });
        await _diary.SaveEntryAsync(entry);
        var screen = Screen(session);
        await screen.LoadAsync();

        await screen.SelectMoodCommand.ExecuteAsync(EmotionQuadrant.PleasantEnergetic);

        var saved = await _diary.GetEntryForDateAsync(began.Date);
        saved.HourlyMood.Should().BeEquivalentTo(new[]
        {
            new HourMood { Hour = began.Hour, Mood = EmotionQuadrant.PleasantEnergetic.Representative() },
            new HourMood { Hour = other, Mood = Emotion.Grateful }
        });
    }

    [Fact]
    public async Task AWorkoutBegunBeforeMidnight_WritesIntoItsOwnEvening()
    {
        // 23:55 yesterday on the person's clock, ended after midnight; the screen opens today.
        var evening = Today.AddMinutes(-5);
        var start = new DateTimeOffset(evening, _clock.LocalTimeZone.GetUtcOffset(evening));
        var session = await _workouts.RecordSessionAsync(new WorkoutSessionResult
        {
            WorkoutId = "classic-circuit",
            Level = WorkoutLevel.Beginner,
            StartedAt = start,
            EndedAt = start.AddSeconds(480),
            Completed = true,
            EndedEarly = false,
            PlannedSeconds = 480,
            ActiveSeconds = 480,
            ExercisesDone = 12,
            ExercisesPlanned = 12
        });
        var screen = Screen(session);
        await screen.LoadAsync();

        await screen.SelectMoodCommand.ExecuteAsync(EmotionQuadrant.PleasantEnergetic);

        (await _diary.GetEntryForDateAsync(Today.AddDays(-1))).HourlyMood.Should().BeEquivalentTo(
            new[] { new HourMood { Hour = 23, Mood = EmotionQuadrant.PleasantEnergetic.Representative() } });
        (await _diary.GetEntryForDateAsync(Today)).HourlyMood.Should().BeEmpty();
    }

    [Fact]
    public async Task ASessionReadBackFromTheDiary_OpensTheSameHour()
    {
        var written = await Done(0, WorkoutLevel.Beginner);
        var read = (await _workouts.GetSessionsAsync()).Single();
        var screen = Screen(read);

        await screen.LoadAsync();

        // The database hands instants back in local time; the record just written holds them in UTC.
        screen.Day!.SelectedHour.Should().Be(Began(written).Hour);
        screen.Day.Date.Should().Be(Began(written).Date);
    }

    [Fact]
    public async Task InAReadOnlyDiary_TheFaceIsNotKept_AndThePaywallIsAskedFor()
    {
        var session = await Done(0, WorkoutLevel.Beginner);
        var refusing = new DiaryService(_db, new TodoService(_db), _profiles, new RefusingGuard());
        var screen = Screen(session, diary: refusing);
        await screen.LoadAsync();
        using var paywall = new PaywallRequests();

        await screen.SelectMoodCommand.ExecuteAsync(EmotionQuadrant.PleasantEnergetic);

        screen.Day!.CurrentQuadrant.Should().Be(EmotionQuadrant.None, "the faces show what the diary holds");
        screen.Day.SelectedHour.Should().Be(Began(session).Hour);
        paywall.Reasons.Should().Equal(PaywallReason.WriteBlocked);
        (await _diary.GetEntryForDateAsync(Began(session).Date)).HourlyMood.Should().BeEmpty();
    }

    [Fact]
    public async Task Done_LeavesAtAnyMoment_WithNothingAnswered()
    {
        var screen = Screen(await Done(0, WorkoutLevel.Beginner));

        await screen.DoneCommand.ExecuteAsync(null);

        _navigation.Verify(n => n.NavigateBackAsync(), Times.Once);
        (await _workouts.GetSessionsAsync()).Single().Rating.Should().Be(WorkoutRating.None);
    }

    private sealed class RefusingGuard : IAccessGuard
    {
        public bool CanWrite => false;

        public void EnsureWritable() => throw new ReadOnlyAccessException();
    }
}
