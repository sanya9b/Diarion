using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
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
/// The module's own screen (spec 22, R11) in phase B: the workouts on offer, the choice of level
/// with the real length of the session, the list of its exercises that "Start" opens, the pictures
/// of that list and the exercise a press on a row shows, the way into the session from that list
/// past the health notice, and the last few sessions. The diary behind it is real and in memory;
/// the pictures are kept in a real folder that goes away with the test.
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
    private readonly string _pictureFolder = Path.Combine(Path.GetTempPath(), "diarion-tests", Guid.NewGuid().ToString("N"));
    private readonly ExercisePictureStore _pictures;
    private WorkoutLaunch? _launched;

    public WorkoutsViewModelTests()
    {
        AppResources.Culture = new CultureInfo("uk");
        _profiles = new ProfileService(_db);
        _workouts = new WorkoutService(_db, Catalog, _profiles);
        _pictures = new ExercisePictureStore(_pictureFolder, "1");
        _access.SetupGet(a => a.CanWrite).Returns(true);
        _navigation.Setup(n => n.NavigateToAsync(WorkoutRoutes.Session, It.IsAny<IDictionary<string, object>?>()))
            .Callback<string, IDictionary<string, object>?>((_, p) => _launched = (WorkoutLaunch)p![WorkoutRoutes.LaunchParameter])
            .Returns(Task.CompletedTask);
    }

    public void Dispose()
    {
        AppResources.Culture = _previousCulture;
        _db.Dispose();
        if (Directory.Exists(_pictureFolder)) Directory.Delete(_pictureFolder, recursive: true);
    }

    /// <summary>How many exercises the figure can show: what the screen wants a picture of.</summary>
    private static readonly int Shown = Catalog.Exercises.Count(e => e.Animated);

    private WorkoutsViewModel Screen(WorkoutCatalog? catalog = null) =>
        new(catalog ?? Catalog, new WorkoutTimelineBuilder(catalog ?? Catalog), _workouts, _profiles, _access.Object,
            WorkoutGuards.Open(), _navigation.Object, _dialogs.Object, _pictures, _clock) { PictureStyle = "#E9E7E1/168" };

    private async Task<WorkoutsViewModel> Loaded(WorkoutCatalog? catalog = null)
    {
        var screen = Screen(catalog);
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

    /// <summary>What the screen hands over once the figure has drawn: a picture for each exercise asked for.</summary>
    private static Dictionary<string, byte[]> Drawn(IEnumerable<string> exerciseIds) =>
        exerciseIds.ToDictionary(id => id, id => new byte[] { 0x89, 0x50, 0x4E, 0x47, (byte)id.Length });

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
    public void TheCard_OffersThreeLevels()
    {
        var screen = Screen();

        screen.Title.Should().Be("Тренування");
        screen.WorkoutName.Should().Be("Класичне коло");
        screen.Levels.Select(l => l.Name).Should().Equal("Початківець", "Середній", "Просунутий");
    }

    [Fact]
    public async Task Load_ShowsTheLevelThePersonStartsWith_ItsPace_AndTheRealLengthOfTheSession()
    {
        var screen = await Loaded();

        screen.Levels.Single(l => l.IsSelected).Level.Should().Be(WorkoutLevel.Beginner);
        screen.PaceText.Should().Be("Вправа 20 с · відпочинок 20 с");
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
    public async Task EveryLevel_IsTheSameTwelveExercises_AndAHigherOneIsTheLongerSession()
    {
        // The owner's word of 2026-12-08: while the length was a budget of minutes, a beginner,
        // whose exercises are the shortest, got the most of them and the longest session. The
        // level is the pace alone now, and there is no length to choose.
        var screen = await Loaded();
        var seen = new List<(string Length, string Exercises, string Pace)>();

        foreach (var level in screen.Levels.ToList())
        {
            await screen.SelectLevelCommand.ExecuteAsync(level);
            seen.Add((screen.LengthText, screen.ExercisesText, screen.PaceText));
        }

        seen.Select(s => s.Length).Should().Equal("7:50", "8:00", "10:00");
        seen.Select(s => s.Exercises).Should().OnlyContain(count => count == "12 вправ");
        seen.Select(s => s.Pace).Should().Equal(
            "Вправа 20 с · відпочинок 20 с", "Вправа 30 с · відпочинок 10 с", "Вправа 40 с · відпочинок 10 с");
    }

    // ---- The streak and the past sessions ------------------------------------------

    [Fact]
    public async Task Load_ShowsTheStreak_AndTheTotals()
    {
        for (var day = 6; day >= 0; day--)
        {
            await Session(day);
        }

        var screen = await Loaded();

        screen.Streak.Should().Be(7);
        screen.BestStreak.Should().Be(7);
        screen.SessionsDone.Should().Be(7);
    }

    [Fact]
    public async Task ASessionBrokenOff_IsNotCounted()
    {
        await Session(2, WorkoutOutcome.Aborted, done: 2);
        await Session(1, WorkoutOutcome.EndedEarly, done: 8);
        await Session(0, WorkoutOutcome.EndedEarly, done: 9);

        var screen = await Loaded();

        screen.SessionsDone.Should().Be(2, "a session broken off does not count");
    }

    [Fact]
    public async Task WithNothingDoneYet_TheStreakIsZero()
    {
        var screen = await Loaded();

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
        screen.Preview.Select(r => r.Note).Should().Equal(
            ["Кардіо", "Ноги", "Верх тіла", "Кор", "Кардіо", "Ноги", "Верх тіла", "Кор",
             "Кардіо", "Ноги", "Верх тіла", "Кор · на кожен бік"],
            "the parts of the body take turns, and the list says so: that is what makes the order a sequence");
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
    public async Task TheList_IsInTheLanguageOfTheApp()
    {
        AppResources.Culture = new CultureInfo("en");
        var screen = await Loaded();

        screen.StartCommand.Execute(null);

        screen.PaceText.Should().Be("Exercise 20 s · rest 20 s");
        screen.Preview[0].Note.Should().Be("Cardio");
        screen.Preview[11].Note.Should().Be("Core · each side");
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
    public async Task TheList_HasNoPicturesUntilTheScreenDrawsThem_AndAsksForEveryExerciseTheFigureCanShow()
    {
        await Remember(p => p.WorkoutLevel = WorkoutLevel.Intermediate);
        var screen = await Loaded();

        screen.Preview.Should().HaveCount(12);
        screen.Preview.Should().OnlyContain(r => !r.HasPicture && r.Picture == null);
        screen.Preview.Take(3).Select(r => r.ExerciseId).Should().Equal("jumping-jacks", "glute-bridge", "push-up");
        screen.MissingPictures.Should().HaveCount(Shown, "the cards, the library and the builder show them too")
            .And.OnlyHaveUniqueItems()
            .And.Contain("push-up", "the figure is asked by the name the catalogue gives the exercise")
            .And.Contain("knee-push-up", "another level lists it, and it is drawn once for all of them");
    }

    [Fact]
    public async Task PicturesTheScreenDraws_AreKeptAndShownInTheRowsOfTheirExercises()
    {
        await Remember(p => p.WorkoutLevel = WorkoutLevel.Intermediate);
        var screen = await Loaded();

        await screen.KeepPicturesAsync(Drawn(screen.MissingPictures));

        screen.MissingPictures.Should().BeEmpty();
        screen.Preview.Should().OnlyContain(r => r.HasPicture && File.Exists(r.Picture));
        screen.Preview.Select(r => r.Picture).Should().OnlyHaveUniqueItems();
        Path.GetFileName(screen.Preview[0].Picture).Should().Be("jumping-jacks.png");
    }

    [Fact]
    public async Task KeptPictures_AreThereTheNextTimeTheScreenOpens_AndAnotherLevelLacksNone()
    {
        var first = await Loaded();
        await first.KeepPicturesAsync(Drawn(first.MissingPictures));

        var again = await Loaded();

        again.MissingPictures.Should().BeEmpty("the list does not wait for the figure a second time");
        again.Preview.Should().OnlyContain(r => r.HasPicture);

        await again.SelectLevelCommand.ExecuteAsync(again.Levels.Single(l => l.Level == WorkoutLevel.Advanced));

        again.MissingPictures.Should().BeEmpty();
        again.Preview.Select(r => r.ExerciseId).Should().Contain(new[] { "push-up", "jump-squat" });
        again.Preview.Should().OnlyContain(r => r.HasPicture, "the harder forms were drawn with the rest");
    }

    [Fact]
    public async Task AnotherColourOfTheFigure_IsAnotherLook_AndItsPicturesAreDrawnAnew()
    {
        var first = await Loaded();
        await first.KeepPicturesAsync(Drawn(first.MissingPictures));
        var before = first.Preview[0].Picture;

        await Remember(p => p.WorkoutShirtColor = "#C26D53");
        var again = await Loaded();

        again.ShirtColor.Should().Be("#C26D53");
        again.MissingPictures.Should().HaveCount(Shown, "a picture in the old shirt is not a picture of this figure");
        again.Preview.Should().OnlyContain(r => !r.HasPicture);
        again.Programs.Should().OnlyContain(p => !p.HasPicture);

        await again.KeepPicturesAsync(Drawn(again.MissingPictures));

        again.Preview[0].Picture.Should().NotBe(before);
        File.Exists(before).Should().BeFalse("pictures of one look are kept, not of every look there ever was");
    }

    [Fact]
    public async Task AnotherSurfaceUnderThePictures_IsAnotherLookToo()
    {
        var light = await Loaded();
        await light.KeepPicturesAsync(Drawn(light.MissingPictures));

        var dark = Screen();
        dark.PictureStyle = "#22282C/168";
        await dark.LoadAsync();

        dark.MissingPictures.Should().HaveCount(Shown, "a picture drawn on cream would be a pale square on the dark theme");
    }

    [Fact]
    public async Task TheFigureOfTheList_IsThePersonsOwn()
    {
        await Remember(p =>
        {
            p.WorkoutFigure = ExerciseFigure.Male;
            p.WorkoutSkinColor = "#8D5A3B";
            p.WorkoutHairColor = "#1E1A19";
            p.WorkoutShortsColor = "#FFFFFF";
        });

        var screen = await Loaded();

        screen.Figure.Should().Be(ExerciseFigure.Male);
        screen.SkinColor.Should().Be("#8D5A3B");
        screen.HairColor.Should().Be("#1E1A19");
        screen.ShirtColor.Should().BeNull("a colour that was not chosen stays the model's own");
        screen.ShortsColor.Should().Be("#FFFFFF");
    }

    [Fact]
    public async Task APressOnARow_ShowsThatExercise_AndBackReturnsToTheList()
    {
        var screen = await Loaded();
        screen.StartCommand.Execute(null);
        screen.IsExerciseShown.Should().BeFalse();

        screen.ShowExerciseCommand.Execute(screen.Preview[4]);

        screen.IsExerciseShown.Should().BeTrue();
        screen.ShownExerciseId.Should().Be("mountain-climbers");
        screen.ShownName.Should().Be(WorkoutText.ExerciseName("mountain-climbers"));
        screen.ShownPositionText.Should().Be("5 з 12");
        screen.ShownNote.Should().Be("Кардіо");
        screen.IsPreviewOpen.Should().BeTrue("the exercise is shown in the list's place, not instead of the sheet");

        screen.ShowExerciseCommand.Execute(screen.Preview[11]);

        screen.ShownExerciseId.Should().Be("side-plank");
        screen.ShownNote.Should().Be("Кор · на кожен бік");
        screen.ShownPositionText.Should().Be("12 з 12");

        screen.HideExerciseCommand.Execute(null);

        screen.IsExerciseShown.Should().BeFalse();
        screen.IsPreviewOpen.Should().BeTrue();
        screen.ShownExerciseId.Should().Be("side-plank", "the figure keeps its exercise while it fades away");
        _launched.Should().BeNull();
    }

    [Fact]
    public async Task ClosingTheList_PutsTheExerciseAway_AndTheListOpensOnTheListAgain()
    {
        var screen = await Loaded();
        screen.StartCommand.Execute(null);
        screen.ShowExerciseCommand.Execute(screen.Preview[0]);

        screen.ClosePreviewCommand.Execute(null);

        screen.IsPreviewOpen.Should().BeFalse();
        screen.IsExerciseShown.Should().BeFalse();

        screen.StartCommand.Execute(null);

        screen.IsExerciseShown.Should().BeFalse();
    }

    [Fact]
    public async Task BeginningFromTheExerciseOnShow_GoesIntoTheSession()
    {
        TheNoticeIsAnsweredWith(true);
        var screen = await Loaded();
        screen.StartCommand.Execute(null);
        screen.ShowExerciseCommand.Execute(screen.Preview[2]);

        await screen.BeginCommand.ExecuteAsync(null);

        _launched.Should().NotBeNull();
        screen.IsExerciseShown.Should().BeFalse();
        screen.IsPreviewOpen.Should().BeFalse();
    }

    [Fact]
    public async Task ARow_IsNotShownWhileTheListIsClosed()
    {
        var screen = await Loaded();

        screen.ShowExerciseCommand.Execute(screen.Preview[0]);
        screen.ShowExerciseCommand.Execute(null);

        screen.IsExerciseShown.Should().BeFalse();
    }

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
        var screen = await Loaded(WorkoutCatalogs.WithoutBlocks);

        await Begin(screen);

        screen.IsWarmupOffered.Should().BeFalse();
        screen.IsWarmupOn.Should().BeFalse();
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

    // ---- The programs (owner, 2026-12-08) ---------------------------------------

    [Fact]
    public async Task TheScreen_OffersTheWorkoutsTheCatalogueFeatures_AndStartsOnTheFirst()
    {
        var screen = await Loaded();

        screen.Programs.Select(p => p.Name).Should().Equal(
            "Класичне коло", "Інтервали 20/10", "Сила кора", "11 хвилин", "Дев'ять на все тіло",
            "Легкий старт", "Заряд енергії", "Усе тіло без стрибків", "Кор", "Прес на підлозі", "Прес і планки",
            "Прес: складні вправи", "Ноги й сідниці", "Сідниці: легкі вправи", "Сідниці й стегна",
            "Сідниці зі стрибками", "Верх тіла", "Кардіо", "Кардіо без стрибків", "Довге кардіо-коло",
            "Інтервали 30/30", "Інтервали 40/20");
        screen.Programs.Single(p => p.IsSelected).Workout.Id.Should().Be("classic-circuit");
        screen.WorkoutAbout.Should().NotBeEmpty();
        screen.IsLevelChoiceShown.Should().BeTrue();
    }

    [Fact]
    public async Task ChoosingTheIntervals_ShowsTheirOwnPace_AndNoLevels()
    {
        var screen = await Loaded();

        await screen.SelectProgramCommand.ExecuteAsync(screen.Programs[1]);

        screen.WorkoutName.Should().Be("Інтервали 20/10");
        screen.WorkoutAbout.Should().Contain("20");
        screen.Programs.Single(p => p.IsSelected).Workout.Id.Should().Be("intervals-20-10");
        screen.IsLevelChoiceShown.Should().BeFalse("twenty seconds on and ten off are the point of it");
        screen.PaceText.Should().Be(WorkoutText.Pace(20, 10));
        screen.LengthText.Should().Be("4:00", "ten seconds to get ready and eight bouts with seven rests");
        screen.ExercisesText.Should().Be("8 вправ");
        screen.Preview.Select(r => r.Name).Should().Equal(Names(
            "jumping-jacks", "jump-squat", "high-knees", "forward-lunges",
            "mountain-climbers", "push-up", "plank", "crunches"));
        screen.Preview.Select(r => r.Name).Should().OnlyHaveUniqueItems("no exercise comes twice (the owner's word of 2026-12-08)");
        screen.Preview.Select(r => r.Note).Should().Equal(
            "Кардіо", "Ноги", "Кардіо", "Ноги", "Кардіо", "Верх тіла", "Кор", "Кор");
    }

    [Fact]
    public async Task ElevenMinutes_ShowsItsOwnPace_NoLevels_AndElevenMinutesAfterTheCountIn()
    {
        var screen = await Loaded();

        await screen.SelectProgramCommand.ExecuteAsync(screen.Programs[3]);

        screen.WorkoutName.Should().Be("11 хвилин");
        screen.WorkoutAbout.Should().Contain("ходьби на місці");
        screen.IsLevelChoiceShown.Should().BeFalse("a minute on and a minute of walking are the point of it");
        screen.PaceText.Should().Be(WorkoutText.Pace(60, 60));
        screen.LengthText.Should().Be("11:10", "ten seconds to get ready, six minutes of work and five of walking");
        screen.ExercisesText.Should().Be("6 вправ");
        screen.Preview.Select(r => r.Name).Should().Equal(Names(
            "jumping-jacks", "burpee-no-push-up", "high-knees", "split-squat-jumps", "butt-kicks", "jump-squat"));
        screen.Preview.Select(r => r.Name).Should().OnlyHaveUniqueItems(
            "the published routine has the high knees twice; here no exercise comes twice");
    }

    [Fact]
    public async Task NineForTheWholeBody_IsPacedByTheLevel_AndHoldsThreeExercisesOnEachSide()
    {
        var screen = await Loaded();

        await screen.SelectProgramCommand.ExecuteAsync(screen.Programs[4]);

        screen.WorkoutName.Should().Be("Дев'ять на все тіло");
        screen.WorkoutAbout.Should().Be(
            "Вправи для рук і грудей, сідниць, преса, спини та ніг",
            "the line says what is in the program and never where it came from");
        screen.IsLevelChoiceShown.Should().BeTrue();
        screen.LengthText.Should().Be("5:50");
        screen.ExercisesText.Should().Be("9 вправ");
        screen.Preview.Select(r => r.Name).Should().Equal(Names(
            "wide-push-up", "donkey-kicks", "crunches", "dive-bomber-push-up", "fire-hydrant", "side-crunch",
            "back-extension", "forward-lunges", "jumping-jacks"));
        screen.Preview.Where(r => r.Note.EndsWith("на кожен бік", StringComparison.Ordinal)).Select(r => r.Name)
            .Should().Equal(Names("donkey-kicks", "fire-hydrant", "side-crunch"));

        await screen.SelectLevelCommand.ExecuteAsync(screen.Levels[2]);

        screen.LengthText.Should().Be("7:30");
        screen.Preview.Should().HaveCount(9, "the level is the pace, never the number of exercises");
    }

    [Fact]
    public async Task TheLevel_DoesNotChangeTheIntervals()
    {
        await Remember(p =>
        {
            p.WorkoutId = "intervals-20-10";
            p.WorkoutLevel = WorkoutLevel.Advanced;
        });

        var screen = await Loaded();

        screen.LengthText.Should().Be("4:00");
        screen.PaceText.Should().Be(WorkoutText.Pace(20, 10));
        screen.Preview.Should().HaveCount(8);
    }

    [Fact]
    public async Task TheChosenProgram_IsRemembered()
    {
        var screen = await Loaded();

        await screen.SelectProgramCommand.ExecuteAsync(screen.Programs[1]);

        (await _profiles.GetUserProfileAsync()).WorkoutId.Should().Be("intervals-20-10");

        var again = await Loaded();
        again.WorkoutName.Should().Be("Інтервали 20/10");
        again.Programs.Single(p => p.IsSelected).Workout.Id.Should().Be("intervals-20-10");
    }

    [Fact]
    public async Task BeginningTheIntervals_GoesIntoThatWorkout()
    {
        TheNoticeIsAnsweredWith(true);
        await Remember(p => p.WorkoutId = "intervals-20-10");
        var screen = await Loaded();

        await Begin(screen);

        _launched.Should().NotBeNull();
        _launched!.Workout.Id.Should().Be("intervals-20-10");
        var timeline = new WorkoutTimelineBuilder(Catalog).Build(_launched.Workout, _launched.Level, _launched.Options);
        timeline.CircuitExercises.Should().Be(8);
        timeline.TotalSeconds.Should().Be(240, "what the card promised");
    }

    [Fact]
    public async Task CoreStability_IsPacedByTheLevel_LikeTheClassicCircuit()
    {
        var screen = await Loaded();

        await screen.SelectProgramCommand.ExecuteAsync(screen.Programs[2]);

        screen.WorkoutName.Should().Be("Сила кора");
        screen.IsLevelChoiceShown.Should().BeTrue();
        screen.LengthText.Should().Be("3:10");
        screen.Preview.Select(r => r.Name).Should().Equal(
            Names("crunches", "side-plank", "bird-dog", "glute-bridge", "leg-raises"));
        screen.Preview.Single(r => r.Note.EndsWith("на кожен бік", StringComparison.Ordinal))
            .Name.Should().Be(WorkoutText.ExerciseName("side-plank"));

        await screen.SelectLevelCommand.ExecuteAsync(screen.Levels[2]);

        screen.LengthText.Should().Be("4:10");
        screen.Preview.Should().HaveCount(5, "the level is the pace, never the number of exercises");
    }

    [Fact]
    public async Task GoingBackToTheClassicCircuit_BringsItsLevelsBack()
    {
        await Remember(p => p.WorkoutLevel = WorkoutLevel.Advanced);
        var screen = await Loaded();
        await screen.SelectProgramCommand.ExecuteAsync(screen.Programs[1]);
        screen.IsLevelChoiceShown.Should().BeFalse();

        await screen.SelectProgramCommand.ExecuteAsync(screen.Programs[0]);

        screen.WorkoutName.Should().Be("Класичне коло");
        screen.IsLevelChoiceShown.Should().BeTrue();
        screen.Levels.Single(l => l.IsSelected).Level.Should().Be(WorkoutLevel.Advanced);
        screen.LengthText.Should().Be("10:00");
    }

    [Fact]
    public async Task ARememberedWorkoutThatIsNotOnOffer_IsTheFirstOnOfferAgain()
    {
        // Every workout of the catalogue is on offer now; what can still be remembered and not
        // offered is a workout a later catalogue no longer has.
        await Remember(p => p.WorkoutId = "no-such-workout");

        var screen = await Loaded();

        screen.WorkoutName.Should().Be("Класичне коло");
        screen.Programs.Single(p => p.IsSelected).Workout.Id.Should().Be("classic-circuit");
    }

    [Fact]
    public async Task AnotherProgram_LacksNoPicture_OnceTheScreenHasDrawn()
    {
        var screen = await Loaded();
        await screen.KeepPicturesAsync(Drawn(screen.MissingPictures));

        await screen.SelectProgramCommand.ExecuteAsync(screen.Programs[1]);

        // A beginner's classic circuit has the squat and the knee push-up; the intervals bring
        // the jump squat and the push-up. They were all drawn at once.
        screen.MissingPictures.Should().BeEmpty();
        screen.Preview.Should().OnlyContain(r => r.HasPicture);
    }

    // ---- The plan (phase D) -------------------------------------------------------
    // "Now" is Monday the 7th of December 2026.

    private static readonly DateTime Today = new(2026, 12, 7);
    private static readonly DayOfWeek[] MonWedFri = [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday];

    private static string PlanWorkout(int week, int day) =>
        WorkoutText.WorkoutName(Catalog.FindPlan("month")!.Weeks[week].Days[day].Workout);

    [Fact]
    public async Task WithNoPlan_TheCardSaysWhatAPlanIs_AndLeadsToThePlansPage()
    {
        var screen = await Loaded();

        screen.IsFollowingPlan.Should().BeFalse();
        screen.IsPlanDue.Should().BeFalse();
        screen.PlanTitle.Should().Be("План тренувань");
        screen.PlanLine.Should().Be("Розклад на один-три місяці, загальний чи під мету: яка програма в який день");
        screen.HasPlanNote.Should().BeFalse();

        await screen.OpenPlanCommand.ExecuteAsync(null);
        _navigation.Verify(n => n.NavigateToAsync(WorkoutRoutes.Plan, null), Times.Once);

        // Nothing of a plan is waiting: the card's start does nothing.
        await screen.StartPlanDayCommand.ExecuteAsync(null);
        screen.IsPreviewOpen.Should().BeFalse();
    }

    [Fact]
    public async Task OnATrainingDay_TheCardNamesTodaysWorkout_AndItsSessionIsThePlans()
    {
        TheNoticeIsAnsweredWith(true);
        var plan = await _workouts.StartPlanAsync("month", MonWedFri, Today);
        var screen = await Loaded();

        screen.IsFollowingPlan.Should().BeTrue();
        screen.IsPlanDue.Should().BeTrue();
        screen.PlanTitle.Should().Be("Місяць · тренування 1 з 12");
        screen.PlanLine.Should().Be("Сьогодні за планом: " + PlanWorkout(0, 0));
        screen.HasPlanNote.Should().BeFalse("the workout in hand is not the plan's yet");

        await screen.StartPlanDayCommand.ExecuteAsync(null);

        screen.IsPreviewOpen.Should().BeTrue("the plan's start opens the same list any start does");
        screen.WorkoutName.Should().Be(PlanWorkout(0, 0));
        screen.PlanNote.Should().Be("За планом: тренування 1 з 12");

        await screen.BeginCommand.ExecuteAsync(null);

        _launched!.Workout.Id.Should().Be(plan.Plan!.Weeks[0].Days[0].Workout);
        _launched.Context!.PlanRunId.Should().Be(plan.Run.Id);
        _launched.Context.PlanDayIndex.Should().Be(0);
    }

    [Fact]
    public async Task TheSameWorkoutPickedFromTheRow_OnItsDay_IsThePlansToo()
    {
        // A workout of the plan done on its day must not be lost to the plan for the way it was begun.
        TheNoticeIsAnsweredWith(true);
        var plan = await _workouts.StartPlanAsync("month", MonWedFri, Today);
        var screen = await Loaded();
        var todays = plan.Plan!.Weeks[0].Days[0].Workout;

        await screen.SelectProgramCommand.ExecuteAsync(screen.Programs.Single(p => p.Workout.Id == todays));
        screen.PlanNote.Should().Be("За планом: тренування 1 з 12");
        await Begin(screen);

        _launched!.Context!.PlanRunId.Should().Be(plan.Run.Id);
        _launched.Context.PlanDayIndex.Should().Be(0);
    }

    [Fact]
    public async Task AnotherWorkoutOnThePlansDay_IsNotThePlans()
    {
        TheNoticeIsAnsweredWith(true);
        var plan = await _workouts.StartPlanAsync("month", MonWedFri, Today);
        var screen = await Loaded();
        var other = screen.Programs.First(p => p.Workout.Id != plan.Plan!.Weeks[0].Days[0].Workout);

        await screen.SelectProgramCommand.ExecuteAsync(other);
        screen.HasPlanNote.Should().BeFalse();
        await Begin(screen);

        _launched!.Workout.Id.Should().Be(other.Workout.Id);
        _launched.Context.Should().BeNull();
    }

    [Theory]
    [InlineData(DayOfWeek.Tuesday, DayOfWeek.Thursday, "завтра")]
    [InlineData(DayOfWeek.Wednesday, DayOfWeek.Friday, "середа")]
    public async Task OnADayOfRest_TheCardSaysWhenTheNextWorkoutFalls_AndOffersNoStart(
        DayOfWeek first, DayOfWeek second, string when)
    {
        TheNoticeIsAnsweredWith(true);
        var plan = await _workouts.StartPlanAsync("month", [first, second], Today);
        var screen = await Loaded();

        screen.IsFollowingPlan.Should().BeTrue();
        screen.IsPlanDue.Should().BeFalse();
        screen.PlanTitle.Should().Be("Місяць · тренування 1 з 8");
        screen.PlanLine.Should().Be($"Далі: {when} · {PlanWorkout(0, 0)}");

        await screen.StartPlanDayCommand.ExecuteAsync(null);
        screen.IsPreviewOpen.Should().BeFalse();

        // Done today all the same, the plan's workout is a workout like any other: the day waits for its day.
        await screen.SelectProgramCommand.ExecuteAsync(
            screen.Programs.Single(p => p.Workout.Id == plan.Plan!.Weeks[0].Days[0].Workout));
        screen.HasPlanNote.Should().BeFalse();
        await Begin(screen);
        _launched!.Context.Should().BeNull();
    }

    [Fact]
    public async Task OnceTodaysWorkoutIsDone_TheCardMovesToTheNextDayOfThePlan()
    {
        var plan = await _workouts.StartPlanAsync("month", MonWedFri, Today);
        var start = new DateTimeOffset(Now.AddMinutes(-10));
        await _workouts.RecordSessionAsync(
            new WorkoutSessionResult
            {
                WorkoutId = plan.Plan!.Weeks[0].Days[0].Workout,
                Level = WorkoutLevel.Beginner,
                StartedAt = start,
                EndedAt = start.AddSeconds(400),
                Completed = true,
                EndedEarly = false,
                PlannedSeconds = 400,
                ActiveSeconds = 400,
                ExercisesDone = 9,
                ExercisesPlanned = 9
            },
            new WorkoutSessionContext { PlanRunId = plan.Run.Id, PlanDayIndex = 0 });

        var screen = await Loaded();

        screen.IsPlanDue.Should().BeFalse();
        screen.PlanTitle.Should().Be("Місяць · тренування 2 з 12");
        screen.PlanLine.Should().Be($"Далі: середа · {PlanWorkout(0, 1)}");
    }

    [Fact]
    public async Task AMissedDayOfThePlan_WaitsOnTheCard_UntilItIsDone()
    {
        // Begun last Friday and not done then: today, Monday, the first day still waits.
        await _workouts.StartPlanAsync("month", [DayOfWeek.Wednesday, DayOfWeek.Friday], Today.AddDays(-3));

        var screen = await Loaded();

        screen.IsPlanDue.Should().BeTrue();
        screen.PlanLine.Should().Be("Сьогодні за планом: " + PlanWorkout(0, 0));
    }

    [Fact]
    public async Task InADiaryThatIsOnlyRead_ThePlansStartOpensNothing_AndTakesNothingInHand()
    {
        await _workouts.StartPlanAsync("month", MonWedFri, Today);
        _access.SetupGet(a => a.CanWrite).Returns(false);
        var screen = await Loaded();
        var inHand = screen.WorkoutName;

        await screen.StartPlanDayCommand.ExecuteAsync(null);

        screen.IsPreviewOpen.Should().BeFalse();
        screen.WorkoutName.Should().Be(inHand);
    }

    // ---- Opened for today's workout of the plan (the day's block, D8) --------------

    [Fact]
    public async Task OpenedForTodaysWorkoutOfThePlan_TheScreenComesUpWithItsList()
    {
        TheNoticeIsAnsweredWith(true);
        var plan = await _workouts.StartPlanAsync("month", MonWedFri, Today);
        var screen = Screen();
        screen.Intent = WorkoutRoutes.NewPlanDayIntent();

        await screen.LoadAsync();

        screen.IsPreviewOpen.Should().BeTrue("the press on the day's block was the press on \"Start\"");
        screen.WorkoutName.Should().Be(PlanWorkout(0, 0));
        screen.PlanNote.Should().Be("За планом: тренування 1 з 12");

        await screen.BeginCommand.ExecuteAsync(null);

        _launched!.Workout.Id.Should().Be(plan.Plan!.Weeks[0].Days[0].Workout);
        _launched.Context!.PlanRunId.Should().Be(plan.Run.Id);
    }

    [Fact]
    public async Task TheSameAsking_IsAnsweredOnce_HoweverOftenTheScreenIsReadAgain()
    {
        // The screen is read each time it appears; the person who closed the list, or came back
        // from the session it led to, is not shown it again.
        await _workouts.StartPlanAsync("month", MonWedFri, Today);
        var screen = Screen();
        screen.Intent = WorkoutRoutes.NewPlanDayIntent();
        await screen.LoadAsync();
        screen.ClosePreviewCommand.Execute(null);

        await screen.LoadAsync();

        screen.IsPreviewOpen.Should().BeFalse();
    }

    [Fact]
    public async Task ANewAsking_IsAnsweredAgain()
    {
        await _workouts.StartPlanAsync("month", MonWedFri, Today);
        var screen = Screen();
        screen.Intent = WorkoutRoutes.NewPlanDayIntent();
        await screen.LoadAsync();
        screen.ClosePreviewCommand.Execute(null);

        screen.Intent = WorkoutRoutes.NewPlanDayIntent();
        await screen.LoadAsync();

        screen.IsPreviewOpen.Should().BeTrue();
    }

    [Fact]
    public async Task AnAskingAnsweredBefore_IsNotAnsweredAgain_WhenItComesBackAfterALaterOne()
    {
        // What the widget's link does to a screen opened from the day's block: a second asking is
        // handed over, and then the navigation brings the first one back on a return to the screen.
        var first = WorkoutRoutes.NewPlanDayIntent();
        var screen = Screen();
        screen.Intent = first;
        await screen.LoadAsync();
        screen.Intent = WorkoutRoutes.NewPlanDayIntent();
        await screen.LoadAsync();
        screen.IsPreviewOpen.Should().BeFalse("no plan yet: there is nothing to open");

        await _workouts.StartPlanAsync("month", MonWedFri, Today);
        screen.Intent = first;
        await screen.LoadAsync();

        screen.IsPreviewOpen.Should().BeFalse("a plan just begun does not open its workout's list by itself");
        screen.IsFollowingPlan.Should().BeTrue();
    }

    [Fact]
    public async Task OpenedForThePlansWorkout_WithNoneWaiting_TheScreenIsItsUsualSelf()
    {
        // A day of rest: the plan was begun today, Monday, on Wednesdays and Fridays.
        await _workouts.StartPlanAsync("month", [DayOfWeek.Wednesday, DayOfWeek.Friday], Today);
        var screen = Screen();
        screen.Intent = WorkoutRoutes.NewPlanDayIntent();

        await screen.LoadAsync();

        screen.IsPreviewOpen.Should().BeFalse();
        screen.IsFollowingPlan.Should().BeTrue();
    }

    [Fact]
    public async Task OpenedForSomethingTheScreenDoesNotKnow_ItIsItsUsualSelf()
    {
        await _workouts.StartPlanAsync("month", MonWedFri, Today);
        var screen = Screen();
        screen.Intent = "something-else:1";

        await screen.LoadAsync();

        screen.IsPreviewOpen.Should().BeFalse();
    }

    [Fact]
    public async Task InADiaryThatIsOnlyRead_TheAskingOpensNoList()
    {
        await _workouts.StartPlanAsync("month", MonWedFri, Today);
        _access.SetupGet(a => a.CanWrite).Returns(false);
        var screen = Screen();
        screen.Intent = WorkoutRoutes.NewPlanDayIntent();

        await screen.LoadAsync();

        screen.IsPreviewOpen.Should().BeFalse();
    }

    [Theory]
    [InlineData("plan-day", true)]
    [InlineData("plan-day:0f3a", true)]
    [InlineData("plan-daily:0f3a", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void AnAskingForThePlansDay_IsKnownByItsName(string? intent, bool known) =>
        WorkoutRoutes.IsPlanDayIntent(intent).Should().Be(known);

    [Fact]
    public void EachAskingForThePlansDay_IsUnlikeTheOneBefore()
    {
        var first = WorkoutRoutes.NewPlanDayIntent();
        var second = WorkoutRoutes.NewPlanDayIntent();

        WorkoutRoutes.IsPlanDayIntent(first).Should().BeTrue();
        second.Should().NotBe(first);
    }

    // ---- The widget names the workout in hand (R13) --------------------------------

    // ---- The first leaf: the day's workout (the owner's word of 2026-12-09) ----------

    [Fact]
    public async Task TheScreen_OpensOnTheDay_WithTheWorkoutInHand()
    {
        var screen = await Loaded();
        var level = (await _profiles.GetUserProfileAsync()).WorkoutLevel;

        screen.Tab.Should().Be(WorkoutsTab.Today);
        screen.TodayState.Should().Be(WorkoutTodayState.InHand);
        screen.IsTodayDone.Should().BeFalse();
        screen.TodayCaption.Should().Be("Обране тренування");
        screen.TodayName.Should().Be("Класичне коло");
        screen.TodayAbout.Should().Be(screen.WorkoutAbout).And.NotBeEmpty();
        screen.TodayLengthText.Should().Be(screen.LengthText);
        screen.TodayExercisesText.Should().Be("12 вправ");
        screen.TodayPaceText.Should().Be(WorkoutText.LevelName(level) + " · " + screen.PaceText);
    }

    [Fact]
    public async Task TheFigure_GoesThroughTheWorkoutItself_Once_AndRestsOnItsFirstExercise()
    {
        await Remember(p => p.IsWorkoutWarmupEnabled = true);
        var screen = await Loaded();

        screen.TodayRows.Should().HaveCount(12, "the warm-up is the same moves before every workout and is not shown");
        screen.TodayRows.Select(r => r.ExerciseId).Should().Equal(
            screen.Preview.Skip(screen.Preview.Count - 12).Select(r => r.ExerciseId),
            "the exercises the session will hold at the level in hand");
        screen.TodayRows.Select(r => r.Number).Should().Equal(Enumerable.Range(1, 12));

        screen.TourRow.Should().BeSameAs(screen.TodayRows[0]);
        screen.TourPositionText.Should().Be("1 з 12");

        for (var i = 1; i < 12; i++)
        {
            screen.AdvanceTour().Should().BeTrue();
            screen.TourRow.Should().BeSameAs(screen.TodayRows[i]);
        }

        screen.TourPositionText.Should().Be("12 з 12");
        screen.TourExerciseId.Should().Be(screen.TodayRows[11].ExerciseId);

        screen.AdvanceTour().Should().BeFalse("the last exercise has been shown");
        screen.TourRow.Should().BeSameAs(screen.TodayRows[0], "the figure rests where the workout begins");

        screen.AdvanceTour();
        screen.RestartTour();
        screen.TourRow.Should().BeSameAs(screen.TodayRows[0]);
    }

    [Fact]
    public async Task AnAnswerToTheOfferOfAWarmup_LeavesTheFigureWhereItIs_AndTheLengthSaysIt()
    {
        var screen = await Loaded();
        screen.AdvanceTour();
        var shown = screen.TourRow;
        var before = screen.TodayLengthText;

        await screen.ToggleWarmupCommand.ExecuteAsync(null);

        screen.TourRow.Should().BeSameAs(shown, "the workout itself is the same list of exercises");
        screen.TodayLengthText.Should().Be(screen.LengthText).And.NotBe(before);
    }

    [Fact]
    public async Task AnotherLevel_IsSaidOnTheLeaf_WithItsPace()
    {
        var screen = await Loaded();

        await screen.SelectLevelCommand.ExecuteAsync(screen.Levels.Single(l => l.Level == WorkoutLevel.Advanced));

        screen.TodayPaceText.Should().Be("Просунутий · " + screen.PaceText);
    }

    [Fact]
    public async Task AWorkoutWithAPaceOfItsOwn_SaysThePaceAlone()
    {
        var screen = await Loaded();

        await screen.SelectProgramCommand.ExecuteAsync(screen.Programs.Single(p => p.Workout.Id == "intervals-20-10"));

        screen.TodayName.Should().Be(screen.WorkoutName);
        screen.TodayPaceText.Should().Be(screen.PaceText, "no level shapes it");
    }

    [Fact]
    public async Task OnADayOfThePlan_TheLeafShowsThePlansWorkout_WhateverIsInHand()
    {
        await _workouts.StartPlanAsync("month", MonWedFri, Today);
        var screen = await Loaded();

        screen.WorkoutName.Should().Be("Класичне коло", "nothing is taken in hand by looking");
        screen.TodayState.Should().Be(WorkoutTodayState.PlanDue);
        screen.TodayCaption.Should().Be("Сьогодні за планом");
        screen.TodayName.Should().Be(PlanWorkout(0, 0));
        screen.TodayRows.Select(r => r.Name).Should().NotBeEmpty().And.NotEqual(screen.Preview.Select(r => r.Name));

        // Another workout picked in the second leaf is in hand; the leaf of the day still shows the plan's.
        var other = screen.Programs.First(p => p.Workout.Id == "cardio");
        await screen.OpenProgramCommand.ExecuteAsync(other);
        screen.ClosePreviewCommand.Execute(null);

        screen.WorkoutName.Should().Be(other.Name);
        screen.TodayName.Should().Be(PlanWorkout(0, 0));

        await screen.StartTodayCommand.ExecuteAsync(null);

        screen.IsPreviewOpen.Should().BeTrue();
        screen.WorkoutName.Should().Be(PlanWorkout(0, 0), "the leaf's button takes the plan's workout in hand");
        screen.PlanNote.Should().Be("За планом: тренування 1 з 12");
        screen.Preview.Select(r => r.ExerciseId).Should().Contain(screen.TodayRows.Select(r => r.ExerciseId));
    }

    [Fact]
    public async Task AfterAWorkoutToday_TheLeafSaysSo_AndStillOffersTheOneInHand()
    {
        await Session(0);
        var screen = await Loaded();

        screen.TodayState.Should().Be(WorkoutTodayState.Done);
        screen.IsTodayDone.Should().BeTrue();
        screen.TodayCaption.Should().Be("Сьогодні зроблено");
        screen.TodayName.Should().Be(screen.WorkoutName);

        await screen.StartTodayCommand.ExecuteAsync(null);

        screen.IsPreviewOpen.Should().BeTrue("a second workout in a day is the person's to decide");
    }

    [Fact]
    public async Task BackFromAWorkoutThatCounts_TheScreenIsOnTheLeafOfTheDay()
    {
        var screen = await Loaded();
        screen.SelectTabCommand.Execute(WorkoutsTab.Programs);

        await Session(0, WorkoutOutcome.Aborted, done: 1);
        await screen.LoadAsync();

        screen.Tab.Should().Be(WorkoutsTab.Programs, "a session broken off has nothing to show for itself");

        await Session(0);
        await screen.LoadAsync();

        screen.Tab.Should().Be(WorkoutsTab.Today, "the tick, the week and the streak are there");
        screen.TodayState.Should().Be(WorkoutTodayState.Done);
    }

    [Fact]
    public async Task ReadAgainWithNothingNew_TheScreenStaysOnItsLeaf()
    {
        await Session(0);
        var screen = await Loaded();
        screen.SelectTabCommand.Execute(WorkoutsTab.Exercises);

        await screen.LoadAsync();

        screen.Tab.Should().Be(WorkoutsTab.Exercises, "the workout was there before the screen was");
    }

    [Fact]
    public async Task ASessionBrokenOffToday_IsNotAWorkoutDone()
    {
        await Session(0, WorkoutOutcome.Aborted, done: 1);

        var screen = await Loaded();

        screen.TodayState.Should().Be(WorkoutTodayState.InHand);
    }

    [Fact]
    public async Task ThePlansRing_SaysHowManyOfItsDaysAreDone()
    {
        var plan = await _workouts.StartPlanAsync("month", MonWedFri, Today);
        (await Loaded()).PlanProgress.Should().Be(0);

        var start = new DateTimeOffset(Now.AddMinutes(-10));
        await _workouts.RecordSessionAsync(
            new WorkoutSessionResult
            {
                WorkoutId = plan.Plan!.Weeks[0].Days[0].Workout,
                Level = WorkoutLevel.Beginner,
                StartedAt = start,
                EndedAt = start.AddSeconds(400),
                Completed = true,
                EndedEarly = false,
                PlannedSeconds = 400,
                ActiveSeconds = 400,
                ExercisesDone = 9,
                ExercisesPlanned = 9
            },
            new WorkoutSessionContext { PlanRunId = plan.Run.Id, PlanDayIndex = 0 });

        var screen = await Loaded();

        screen.PlanProgress.Should().BeApproximately(1.0 / 12, 1e-9);
        screen.TodayState.Should().Be(WorkoutTodayState.Done, "the plan's workout of today is done, and the day says so");
    }

    [Fact]
    public async Task WithNoPlan_TheRingIsEmpty()
    {
        (await Loaded()).PlanProgress.Should().Be(0);
    }

    [Fact]
    public async Task ThePicturesOfTheDaysWorkout_ArriveWithTheRest()
    {
        var screen = await Loaded();
        screen.TodayRows.Should().OnlyContain(r => !r.HasPicture);

        await screen.KeepPicturesAsync(Drawn(screen.MissingPictures));

        screen.TodayRows.Should().OnlyContain(r => r.HasPicture);
    }

    private sealed class StatisticsListener
    {
        public int Asked { get; private set; }

        public StatisticsListener() =>
            WeakReferenceMessenger.Default.Register<StatisticsListener, WorkoutStatisticsRequestedMessage>(this, static (self, _) => self.Asked++);

        public void Leave() => WeakReferenceMessenger.Default.UnregisterAll(this);
    }

    [Fact]
    public async Task TheWayToTheHistory_LeadsToTheStatistics_AndAsksForTheirWorkoutsTab()
    {
        var screen = await Loaded();
        var listener = new StatisticsListener();
        try
        {
            await screen.OpenHistoryCommand.ExecuteAsync(null);

            _navigation.Verify(n => n.NavigateToAsync(WorkoutRoutes.Statistics, null), Times.Once);
            listener.Asked.Should().Be(1);
        }
        finally
        {
            listener.Leave();
        }
    }

    private sealed class WidgetListener
    {
        public int Asked { get; private set; }

        public WidgetListener() =>
            WeakReferenceMessenger.Default.Register<WidgetListener, WidgetRefreshRequestedMessage>(this, static (self, _) => self.Asked++);

        public void Leave() => WeakReferenceMessenger.Default.UnregisterAll(this);
    }

    // ---- The kinds of workouts (owner, 2026-12-16: the bar and the weights are shown as coming, "скоро") ----

    [Fact]
    public void TheProgramsLeaf_SaysWhatItsWorkoutsNeed_AndNamesTheKindsStillToCome()
    {
        var screen = Screen();

        screen.ProgramsKindName.Should().Be("Без інвентарю");
        screen.HasUpcomingKinds.Should().BeTrue();
        screen.UpcomingKinds.Select(k => k.Name).Should().Equal("Турнік і бруси", "Гантелі та штанга");
        // The bar has its exercises and its programs to a result; its workouts of this leaf are still to come.
        screen.UpcomingKinds.Select(k => k.About).Should().Equal(
            "Комплекси на турніку й брусах. Програми до результату вже у вкладці «Прогресії»", "Силові програми з вагою");
        screen.UpcomingKinds[0].Description.Should().Be(
            "Турнік і бруси. Комплекси на турніку й брусах. Програми до результату вже у вкладці «Прогресії»");

        // A kind that is still to come is words only: nothing of it stands among the workouts.
        screen.Programs.Should().OnlyContain(p => p.Workout.Equipment == WorkoutEquipment.None);
    }

    [Fact]
    public void TheKindsOfWorkouts_AreNamedInTheLanguageOfTheApp()
    {
        AppResources.Culture = new CultureInfo("en");
        var screen = Screen();

        screen.ProgramsKindName.Should().Be("No equipment");
        screen.UpcomingKinds.Select(k => k.Name).Should().Equal("Pull-up bar and dip bars", "Dumbbells and barbell");
        screen.UpcomingKinds.Select(k => k.About).Should().Equal(
            "Routines on the bar and the dip bars. The programs to a result are already in the Progressions tab",
            "Strength programs with weights");
    }

    [Fact]
    public async Task WithWorkoutsBySets_NoKindIsStillToCome_TheBarAndTheWeightsHaveTheirSections()
    {
        var bySets = new SetWorkoutsViewModel(Catalog, WorkoutGuards.Open(), _navigation.Object);
        var screen = new WorkoutsViewModel(
            Catalog, new WorkoutTimelineBuilder(Catalog), _workouts, _profiles, _access.Object, WorkoutGuards.Open(),
            _navigation.Object, _dialogs.Object, _pictures, _clock, workoutsBySets: bySets) { PictureStyle = "#E9E7E1/168" };

        screen.WorkoutsBySets.Should().BeSameAs(bySets);
        // The owner, 2026-12-20: one section "Dumbbells and barbell", open with the dumbbells; the "Soon" card is gone.
        screen.UpcomingKinds.Should().BeEmpty();
        bySets.Sections.Select(s => s.Title).Should().Equal("Турнік і бруси", "Гантелі та штанга");

        // The cards follow the profile with the screen: the level of the bar is read as the screen is.
        var profile = await _profiles.GetUserProfileAsync();
        profile.WorkoutBarLevel = WorkoutLevel.Intermediate;
        await _profiles.SaveUserProfileAsync(profile);
        await screen.LoadAsync();

        bySets.Sections[0].Cards[0].ExerciseId.Should().Be("pull-up");
        bySets.Sections[0].Cards[0].LengthText.Should().NotBeEmpty();
        bySets.Sections[1].Cards[0].ExerciseId.Should().Be("goblet-squat");
    }

    [Fact]
    public void ACatalogueWithNoKindsStillToCome_ShowsNoneOfThem()
    {
        var screen = Screen(WorkoutCatalogs.Parse(root =>
        {
            // A catalogue that names no kinds has the one that needs nothing, and nothing of any other.
            root.AsObject().Remove("kinds");
            var exercises = root["exercises"]!.AsArray();
            foreach (var exercise in exercises.Where(e => e!["equipment"] is not null).ToList())
            {
                exercises.Remove(exercise);
            }
        }));

        screen.ProgramsKindName.Should().Be("Без інвентарю");
        screen.HasUpcomingKinds.Should().BeFalse();
        screen.UpcomingKinds.Should().BeEmpty();
    }

    [Fact]
    public async Task TakingAnotherWorkoutInHand_AsksForTheWidgetToBeDrawnAnew()
    {
        var screen = await Loaded();
        var listener = new WidgetListener();
        try
        {
            await screen.SelectProgramCommand.ExecuteAsync(screen.Programs.First(p => !p.IsSelected));
            listener.Asked.Should().Be(1, "without a plan the widget names the workout in hand");

            await screen.SelectProgramCommand.ExecuteAsync(screen.Programs.First(p => p.IsSelected));
            listener.Asked.Should().Be(1, "the one already in hand changes nothing");
        }
        finally
        {
            listener.Leave();
        }
    }
}
