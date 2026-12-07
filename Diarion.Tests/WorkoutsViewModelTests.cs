using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Messages;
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
/// The module's own screen (spec 22, R11) in phase B: one workout, the choice of level and length
/// with the real length of the session, the list of its exercises that "Start" opens, the way into
/// the session from that list past the health notice, and the last few sessions. The diary behind
/// it is real and in memory.
/// </summary>
public class WorkoutsViewModelTests : IDisposable
{
    private static readonly WorkoutCatalog Catalog = WorkoutCatalog.LoadEmbedded();
    private static readonly DateTime Now = new(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc);

    private readonly CultureInfo? _previousCulture = AppResources.Culture;
    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly ProfileService _profiles;
    private readonly WorkoutService _workouts;
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly Mock<IAccessGuard> _access = new();
    private readonly Mock<INavigationService> _navigation = new();
    private readonly Mock<IDialogService> _dialogs = new();
    private WorkoutLaunch? _launched;

    public WorkoutsViewModelTests()
    {
        AppResources.Culture = new CultureInfo("uk");
        _profiles = new ProfileService(_db);
        _workouts = new WorkoutService(_db, Catalog, _profiles);
        _access.SetupGet(a => a.CanWrite).Returns(true);
        _navigation.Setup(n => n.NavigateToAsync(WorkoutRoutes.Session, It.IsAny<IDictionary<string, object>?>()))
            .Callback<string, IDictionary<string, object>?>((_, p) => _launched = (WorkoutLaunch)p![WorkoutRoutes.LaunchParameter])
            .Returns(Task.CompletedTask);
    }

    public void Dispose()
    {
        AppResources.Culture = _previousCulture;
        _db.Dispose();
    }

    private WorkoutsViewModel Screen() =>
        new(Catalog, new WorkoutTimelineBuilder(Catalog), _workouts, _profiles, _access.Object, _navigation.Object,
            _dialogs.Object, _clock);

    private async Task<WorkoutsViewModel> Loaded()
    {
        var screen = Screen();
        await screen.LoadAsync();
        return screen;
    }

    /// <summary>The way a person starts: the button on the card opens the list, the button on the list begins.</summary>
    private static async Task Begin(WorkoutsViewModel screen)
    {
        screen.StartCommand.Execute(null);
        await screen.BeginCommand.ExecuteAsync(null);
    }

    private static string[] Names(params string[] exerciseIds) => exerciseIds.Select(WorkoutText.ExerciseName).ToArray();

    private void TheNoticeIsAnsweredWith(bool agreed) =>
        _dialogs.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(agreed);

    private void VerifyNotice(Times times) => _dialogs.Verify(
        d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), times);

    private async Task Remember(Action<Diarion.Models.UserProfile> change)
    {
        var profile = await _profiles.GetUserProfileAsync();
        change(profile);
        await _profiles.SaveUserProfileAsync(profile);
    }

    /// <summary>A classic circuit begun <paramref name="daysAgo"/> days before now.</summary>
    private Task<WorkoutSessionRecord> Session(int daysAgo, WorkoutOutcome outcome = WorkoutOutcome.Completed, int done = 12)
    {
        var start = new DateTimeOffset(Now.AddDays(-daysAgo).AddMinutes(-10));
        return _workouts.RecordSessionAsync(new WorkoutSessionResult
        {
            WorkoutId = "classic-circuit",
            Level = WorkoutLevel.Beginner,
            StartedAt = start,
            EndedAt = start.AddSeconds(470),
            Completed = outcome != WorkoutOutcome.Aborted,
            EndedEarly = outcome != WorkoutOutcome.Completed,
            PlannedSeconds = 470,
            ActiveSeconds = done * 470 / 12,
            ExercisesDone = done,
            ExercisesPlanned = 12
        });
    }

    // ---- The card ---------------------------------------------------------------

    [Fact]
    public void TheCard_OffersThreeLevels_AndTheFullCircleBesideFourLengths()
    {
        var screen = Screen();

        screen.Title.Should().Be("Тренування");
        screen.WorkoutName.Should().Be("Класичне коло");
        screen.Levels.Select(l => l.Name).Should().Equal("Початківець", "Середній", "Просунутий");
        screen.Durations.Select(d => d.Label).Should().Equal("Повне коло", "5 хв", "7 хв", "10 хв", "15 хв");
    }

    [Fact]
    public async Task Load_ShowsTheChoiceThePersonStartsWith_AndTheRealLengthOfTheSession()
    {
        var screen = await Loaded();

        screen.Levels.Single(l => l.IsSelected).Level.Should().Be(WorkoutLevel.Beginner);
        screen.Durations.Single(d => d.IsSelected).IsFullCircle.Should().BeTrue();
        screen.LengthText.Should().Be("7:50");
        screen.ExercisesText.Should().Be("12 вправ");
    }

    [Fact]
    public async Task ChoosingALevel_IsRemembered_AndTheLengthFollows()
    {
        var screen = await Loaded();

        await screen.SelectLevelCommand.ExecuteAsync(screen.Levels[1]);

        screen.Levels.Select(l => l.IsSelected).Should().Equal(false, true, false);
        screen.LengthText.Should().Be("8:00");
        (await _profiles.GetUserProfileAsync()).WorkoutLevel.Should().Be(WorkoutLevel.Intermediate);

        await screen.SelectLevelCommand.ExecuteAsync(screen.Levels[2]);

        screen.LengthText.Should().Be("10:00");
    }

    [Fact]
    public async Task ChoosingALength_IsRemembered_AndShowsHowManyExercisesFit()
    {
        var screen = await Loaded();
        await screen.SelectLevelCommand.ExecuteAsync(screen.Levels[1]);

        await screen.SelectDurationCommand.ExecuteAsync(screen.Durations.Single(d => d.Minutes == 7));

        screen.Durations.Single(d => d.IsSelected).Minutes.Should().Be(7);
        screen.LengthText.Should().Be("6:40");
        screen.ExercisesText.Should().Be("10 вправ");
        var profile = await _profiles.GetUserProfileAsync();
        profile.IsWorkoutFullCircle.Should().BeFalse();
        profile.WorkoutDurationMinutes.Should().Be(7);

        await screen.SelectDurationCommand.ExecuteAsync(screen.Durations.Single(d => d.Minutes == 15));

        screen.LengthText.Should().Be("14:40");
        screen.ExercisesText.Should().Be("22 вправи");

        await screen.SelectDurationCommand.ExecuteAsync(screen.Durations.Single(d => d.IsFullCircle));

        screen.LengthText.Should().Be("8:00");
        profile = await _profiles.GetUserProfileAsync();
        profile.IsWorkoutFullCircle.Should().BeTrue();
        profile.WorkoutDurationMinutes.Should().Be(15, "the full circle does not forget the minutes chosen before it");
    }

    [Fact]
    public async Task ALengthThisScreenDoesNotOffer_BecomesTheUsualSeven()
    {
        await Remember(p =>
        {
            p.IsWorkoutFullCircle = false;
            p.WorkoutDurationMinutes = 12;
        });
        TheNoticeIsAnsweredWith(true);

        var screen = await Loaded();
        await Begin(screen);

        screen.Durations.Single(d => d.IsSelected).Minutes.Should().Be(7);
        _launched!.Options.DurationMinutes.Should().Be(7, "the session is laid out by what the card shows");
    }

    // ---- The streak and the past sessions ------------------------------------------

    [Fact]
    public async Task Load_ShowsTheStreak_TheTotals_AndTheLastFiveSessionsNewestFirst()
    {
        for (var day = 6; day >= 1; day--)
        {
            var past = await Session(day);
            await _workouts.SetRatingAsync(past.Id, WorkoutRating.JustRight);
        }

        var today = await Session(0);
        await _workouts.SetRatingAsync(today.Id, WorkoutRating.Easy);

        var screen = await Loaded();

        screen.Streak.Should().Be(7);
        screen.BestStreak.Should().Be(7);
        screen.SessionsDone.Should().Be(7);
        screen.HasHistory.Should().BeTrue();
        screen.History.Should().HaveCount(WorkoutsViewModel.HistoryLength);

        var newest = screen.History[0];
        newest.Id.Should().Be(today.Id);
        newest.Name.Should().Be("Класичне коло");
        newest.DateText.Should().Be("7 грудня");
        newest.Detail.Should().Be("7:50 · 12 з 12");
        newest.Note.Should().Be("Легко");
        screen.History[1].DateText.Should().Be("6 грудня");
        screen.History[1].Note.Should().Be("Якраз");
    }

    [Fact]
    public async Task ASessionThatDidNotRunToItsEnd_SaysHowItEnded()
    {
        await Session(2, WorkoutOutcome.Aborted, done: 2);
        var early = await Session(1, WorkoutOutcome.EndedEarly, done: 8);
        var rated = await Session(0, WorkoutOutcome.EndedEarly, done: 9);
        await _workouts.SetRatingAsync(rated.Id, WorkoutRating.Hard);

        var screen = await Loaded();

        screen.History.Select(h => h.Note).Should().Equal("Важко", "Завершено достроково", "Перервано");
        screen.History[1].Id.Should().Be(early.Id);
        screen.History[2].Detail.Should().Be("1:18 · 2 з 12");
        screen.SessionsDone.Should().Be(2, "a session broken off does not count");
    }

    [Fact]
    public async Task WithNothingDoneYet_TheListIsEmpty_AndTheStreakIsZero()
    {
        var screen = await Loaded();

        screen.HasHistory.Should().BeFalse();
        screen.History.Should().BeEmpty();
        screen.Streak.Should().Be(0);
        screen.SessionsDone.Should().Be(0);
    }

    // ---- The list before the start ---------------------------------------------------

    [Fact]
    public async Task Start_OpensTheListOfWhatTheSessionHolds_AndStartsNothingYet()
    {
        var screen = await Loaded();
        screen.IsPreviewOpen.Should().BeFalse();

        screen.StartCommand.Execute(null);

        screen.IsPreviewOpen.Should().BeTrue();
        screen.Preview.Select(r => r.Number).Should().Equal(Enumerable.Range(1, 12));
        screen.Preview.Select(r => r.Name).Should().Equal(Names(
            "jumping-jacks", "glute-bridge", "knee-push-up", "crunches", "mountain-climbers", "squat",
            "floor-dips", "plank", "high-knees", "forward-lunges", "push-up-rotation", "side-plank"),
            "a beginner is shown the easier push-up they will really do");
        screen.Preview.Select(r => r.Name).Should().OnlyHaveUniqueItems().And.NotContain(string.Empty);
        screen.Preview.Where(r => r.HasNote).Select(r => (r.Number, r.Note)).Should().Equal((12, "на кожен бік"));
        screen.Preview.Should().OnlyContain(r => !r.StartsLap, "one lap needs no lap marks");
        screen.PaceText.Should().Be("Вправа 20 с · відпочинок 20 с");

        _launched.Should().BeNull();
        VerifyNotice(Times.Never());
    }

    [Fact]
    public async Task TheList_FollowsTheLevel()
    {
        var screen = await Loaded();

        await screen.SelectLevelCommand.ExecuteAsync(screen.Levels[1]);

        screen.Preview[2].Name.Should().Be(WorkoutText.ExerciseName("push-up"));
        screen.Preview[5].Name.Should().Be(WorkoutText.ExerciseName("squat"));
        screen.PaceText.Should().Be("Вправа 30 с · відпочинок 10 с");

        await screen.SelectLevelCommand.ExecuteAsync(screen.Levels[2]);

        screen.Preview[5].Name.Should().Be(WorkoutText.ExerciseName("jump-squat"));
        screen.PaceText.Should().Be("Вправа 40 с · відпочинок 10 с");
    }

    [Fact]
    public async Task TheList_FollowsTheLength_AndMarksTheLapsOfALongSession()
    {
        var screen = await Loaded();
        await screen.SelectLevelCommand.ExecuteAsync(screen.Levels[1]);

        await screen.SelectDurationCommand.ExecuteAsync(screen.Durations.Single(d => d.Minutes == 5));

        screen.Preview.Select(r => r.Name).Should().Equal(Names(
            "jumping-jacks", "glute-bridge", "push-up", "crunches", "mountain-climbers", "squat", "floor-dips"));
        screen.Preview.Should().OnlyContain(r => !r.StartsLap);

        await screen.SelectDurationCommand.ExecuteAsync(screen.Durations.Single(d => d.Minutes == 15));

        screen.Preview.Should().HaveCount(22);
        screen.Preview.Where(r => r.StartsLap).Select(r => (r.Number, r.LapText)).Should().Equal((1, "Коло 1"), (13, "Коло 2"));
        screen.Preview[12].Name.Should().Be(screen.Preview[0].Name, "the second lap begins where the first did");
        screen.Preview[21].Name.Should().Be(WorkoutText.ExerciseName("forward-lunges"));
    }

    [Fact]
    public async Task TheList_IsInTheLanguageOfTheApp()
    {
        AppResources.Culture = new CultureInfo("en");
        var screen = await Loaded();

        screen.StartCommand.Execute(null);

        screen.PaceText.Should().Be("Exercise 20 s · rest 20 s");
        screen.Preview[11].Note.Should().Be("each side");
        screen.Preview[0].Name.Should().Be(WorkoutText.ExerciseName("jumping-jacks"));
    }

    [Fact]
    public async Task ClosingTheList_StartsNothing()
    {
        var screen = await Loaded();
        screen.StartCommand.Execute(null);

        screen.ClosePreviewCommand.Execute(null);

        screen.IsPreviewOpen.Should().BeFalse();
        _launched.Should().BeNull();
        VerifyNotice(Times.Never());
    }

    // ---- Into the session -----------------------------------------------------------

    [Fact]
    public async Task TheFirstStart_ShowsTheHealthNoticeOnce_AndGoesIntoTheSessionAsChosen()
    {
        TheNoticeIsAnsweredWith(true);
        var screen = await Loaded();
        await screen.SelectLevelCommand.ExecuteAsync(screen.Levels[1]);

        await Begin(screen);

        screen.IsPreviewOpen.Should().BeFalse("the list makes way for the session");
        _dialogs.Verify(d => d.ShowConfirmationAsync(
            "Перш ніж почати",
            It.Is<string>(text => text.Contains("не є медичною порадою") && text.Contains("лікарем") && text.Contains("біль")),
            "Зрозуміло", "Назад"), Times.Once);
        (await _profiles.GetUserProfileAsync()).WorkoutDisclaimerAcceptedAt.Should().NotBeNull();

        _launched.Should().NotBeNull();
        _launched!.Workout.Id.Should().Be("classic-circuit");
        _launched.Level.Should().Be(WorkoutLevel.Intermediate);
        _launched.Options.FullCircle.Should().BeTrue();
        _launched.Context.Should().BeNull();
        _launched.Name.Should().Be("Класичне коло");

        await Begin(screen);

        VerifyNotice(Times.Once());
        _navigation.Verify(n => n.NavigateToAsync(WorkoutRoutes.Session, It.IsAny<IDictionary<string, object>?>()), Times.Exactly(2));
    }

    [Fact]
    public async Task WithTheNoticeDeclined_NothingStarts_AndItIsShownAgainNextTime()
    {
        TheNoticeIsAnsweredWith(false);
        var screen = await Loaded();

        await Begin(screen);

        screen.IsPreviewOpen.Should().BeFalse("declining leaves the person on the card, not on the list");

        await Begin(screen);

        _launched.Should().BeNull();
        VerifyNotice(Times.Exactly(2));
        (await _profiles.GetUserProfileAsync()).WorkoutDisclaimerAcceptedAt.Should().BeNull();
    }

    [Fact]
    public async Task AReadOnlyDiary_StartsNothing_AndAsksForThePaywall()
    {
        _access.SetupGet(a => a.CanWrite).Returns(false);
        var screen = await Loaded();
        using var paywall = new PaywallRequests();

        screen.StartCommand.Execute(null);

        paywall.Reasons.Should().Equal(PaywallReason.WriteBlocked);
        screen.IsPreviewOpen.Should().BeFalse("a list one can do nothing with is not shown");

        await screen.BeginCommand.ExecuteAsync(null);

        paywall.Reasons.Should().Equal(PaywallReason.WriteBlocked, PaywallReason.WriteBlocked);
        _launched.Should().BeNull();
        VerifyNotice(Times.Never());
    }

    [Fact]
    public async Task ARememberedWarmupAndStretch_AreLeftOut_UntilTheirMotionsExist()
    {
        await Remember(p =>
        {
            p.IsWorkoutWarmupEnabled = true;
            p.IsWorkoutStretchEnabled = true;
            p.WorkoutLevel = WorkoutLevel.Intermediate;
        });
        TheNoticeIsAnsweredWith(true);
        var screen = await Loaded();

        await Begin(screen);

        screen.LengthText.Should().Be("8:00");
        screen.Preview.Should().HaveCount(12, "the list holds the circuit alone as well");
        _launched!.Options.Warmup.Should().BeFalse();
        _launched.Options.Stretch.Should().BeFalse();
    }

    [Fact]
    public async Task TheGear_OpensTheSettingsOfTheModule()
    {
        var screen = await Loaded();

        await screen.OpenSettingsCommand.ExecuteAsync(null);

        _navigation.Verify(n => n.NavigateToAsync(WorkoutRoutes.Settings, null), Times.Once);
    }
}
