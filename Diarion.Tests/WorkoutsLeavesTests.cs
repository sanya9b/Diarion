using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
/// The module's screen in three leaves (the owner's word of 2026-12-08): the workouts with the
/// person's own among them and the warm-up offered before the start, the library of exercises by
/// difficulty, and the history by month. The diary behind it is real and in memory; the catalogue
/// is the shipped one with the warm-up made showable or not, so the tests do not depend on which
/// motions the figure has this week.
/// </summary>
public class WorkoutsLeavesTests : IDisposable
{
    // A Monday, which is where the week begins in Ukrainian.
    private static readonly DateTime Now = new(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc);

    private readonly CultureInfo? _previousCulture = AppResources.Culture;
    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly ProfileService _profiles;
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly Mock<IAccessGuard> _access = new();
    private readonly Mock<INavigationService> _navigation = new();
    private readonly Mock<IDialogService> _dialogs = new();
    private readonly string _pictureFolder = Path.Combine(Path.GetTempPath(), "diarion-tests", Guid.NewGuid().ToString("N"));
    private readonly ExercisePictureStore _pictures;
    private readonly WorkoutService _workouts;
    private WorkoutLaunch? _launched;
    private IDictionary<string, object>? _builderParameters;
    private int _builderOpened;

    public WorkoutsLeavesTests()
    {
        AppResources.Culture = new CultureInfo("uk");
        _profiles = new ProfileService(_db);
        _workouts = new WorkoutService(_db, WorkoutCatalogs.WithWarmup, _profiles);
        _pictures = new ExercisePictureStore(_pictureFolder, "1");
        _access.SetupGet(a => a.CanWrite).Returns(true);
        _dialogs.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(true);
        _navigation.Setup(n => n.NavigateToAsync(WorkoutRoutes.Session, It.IsAny<IDictionary<string, object>?>()))
            .Callback<string, IDictionary<string, object>?>((_, p) => _launched = (WorkoutLaunch)p![WorkoutRoutes.LaunchParameter])
            .Returns(Task.CompletedTask);
        _navigation.Setup(n => n.NavigateToAsync(WorkoutRoutes.Builder, It.IsAny<IDictionary<string, object>?>()))
            .Callback<string, IDictionary<string, object>?>((_, p) =>
            {
                _builderOpened++;
                _builderParameters = p;
            })
            .Returns(Task.CompletedTask);
    }

    public void Dispose()
    {
        AppResources.Culture = _previousCulture;
        _db.Dispose();
        if (Directory.Exists(_pictureFolder)) Directory.Delete(_pictureFolder, recursive: true);
    }

    private async Task<WorkoutsViewModel> Loaded(WorkoutCatalog? catalog = null)
    {
        catalog ??= WorkoutCatalogs.WithWarmup;
        var screen = new WorkoutsViewModel(
            catalog, new WorkoutTimelineBuilder(catalog), _workouts, _profiles, _access.Object, _navigation.Object,
            _dialogs.Object, _pictures, _clock) { PictureStyle = "#E9E7E1/168" };
        await screen.LoadAsync();
        return screen;
    }

    private Task<CustomWorkout> Built(string name = "Ранкове", int work = 40, int rest = 15, params string[] exercises) =>
        _workouts.SaveCustomWorkoutAsync(new CustomWorkout
        {
            Name = name,
            Exercises = (exercises.Length > 0 ? exercises : ["squat", "plank", "push-up"]).ToList(),
            WorkSeconds = work,
            RestSeconds = rest
        });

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

    private static Dictionary<string, byte[]> Drawn(IEnumerable<string> exerciseIds) =>
        exerciseIds.ToDictionary(id => id, id => new byte[] { 0x89, 0x50, 0x4E, 0x47, (byte)id.Length });

    // ---- The leaves -----------------------------------------------------------------

    [Fact]
    public async Task TheScreen_OpensOnTheWorkouts_AndOneLeafIsShownAtATime()
    {
        var screen = await Loaded();

        screen.Tab.Should().Be(WorkoutsTab.Programs);
        (screen.IsProgramsTab, screen.IsExercisesTab, screen.IsHistoryTab).Should().Be((true, false, false));

        screen.SelectTabCommand.Execute(WorkoutsTab.Exercises);
        (screen.IsProgramsTab, screen.IsExercisesTab, screen.IsHistoryTab).Should().Be((false, true, false));

        screen.SelectTabCommand.Execute(WorkoutsTab.History);
        (screen.IsProgramsTab, screen.IsExercisesTab, screen.IsHistoryTab).Should().Be((false, false, true));
    }

    // ---- The week ---------------------------------------------------------------------

    [Fact]
    public async Task TheWeek_IsSevenDaysFromMonday_WithTheDaysThatHadAWorkout()
    {
        await Session(0);
        await Session(3);                                   // last Friday: not this week
        var screen = await Loaded();

        screen.Week.Should().HaveCount(7);
        screen.Week[0].Label.Should().Be(new CultureInfo("uk").DateTimeFormat.GetShortestDayName(DayOfWeek.Monday));
        screen.Week.Select(d => d.IsToday).Should().Equal(true, false, false, false, false, false, false);
        screen.Week.Select(d => d.IsDone).Should().Equal(true, false, false, false, false, false, false);
        screen.Week.Skip(1).Should().OnlyContain(d => d.IsAhead);
        screen.Week[0].IsAhead.Should().BeFalse();
    }

    [Fact]
    public async Task ADayOfTheWeek_IsNotDone_ByASessionThatDoesNotCount()
    {
        await Session(0, WorkoutOutcome.Aborted, done: 3);

        var screen = await Loaded();

        screen.Week.Should().OnlyContain(d => !d.IsDone);
    }

    // ---- The library ----------------------------------------------------------------------

    [Fact]
    public async Task TheLibrary_ListsWhatTheFigureCanShow_ByDifficulty_WarmupFirst()
    {
        var screen = await Loaded();
        var catalog = WorkoutCatalogs.WithWarmup;

        screen.Library.Select(s => s.Difficulty).Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
        screen.Library[0].Difficulty.Should().Be(ExerciseDifficulty.Warmup);
        screen.Library[0].Title.Should().Be("Розминка й розтяжка");
        screen.Library[0].Level.Should().Be(0, "the owner's category 0 is the warm-up moves");
        screen.Library[0].Rows.Select(r => r.ExerciseId).Should().Equal(catalog.WarmupExercises);
        screen.Library[0].Rows.Should().OnlyContain(r => r.Note == "Розминка", "the category holds the stretch too, so a row says which it is");
        screen.Library[0].CountText.Should().Be("4 вправи");

        var listed = screen.Library.SelectMany(s => s.Rows).Select(r => r.ExerciseId).ToList();
        listed.Should().BeEquivalentTo(catalog.LibraryExercises.Select(e => e.Id));
        listed.Should().NotContain("burpee-no-jump", "a form that is only somebody's variant is not listed on its own");
        listed.Should().OnlyContain(id => catalog.Exercise(id).Animated);
        screen.Library.Should().OnlyContain(s => s.Rows.All(r => r.Difficulty == s.Difficulty));
    }

    [Fact]
    public async Task WithTheMotionsOfTheStretch_CategoryZeroHoldsBoth_AndEachRowSaysWhichItIs()
    {
        var screen = await Loaded(WorkoutCatalogs.WithBlocks);

        var rows = screen.Library[0].Rows;

        rows.Should().HaveCount(10, "four moves of the warm-up and six stretches");
        rows.Take(4).Should().OnlyContain(r => r.Note == "Розминка");
        rows.Skip(4).Select(r => r.Note).Should().Equal(
            "Розтяжка", "Розтяжка", "Розтяжка", "Розтяжка", "Розтяжка · на кожен бік", "Розтяжка");
        screen.Library[0].CountText.Should().Be("10 вправ");
    }

    [Fact]
    public async Task ARowOfTheLibrary_SaysThePartOfTheBody_AndItsCategory()
    {
        var screen = await Loaded();

        var plank = screen.Library.SelectMany(s => s.Rows).Single(r => r.ExerciseId == "side-plank");

        plank.Name.Should().Be(WorkoutText.ExerciseName("side-plank"));
        plank.Note.Should().Be("Кор · на кожен бік");
        plank.DifficultyName.Should().Be(WorkoutText.DifficultyName(plank.Difficulty));
    }

    [Fact]
    public async Task WithoutTheMotionsOfTheWarmup_TheLibraryHasNoSuchCategory()
    {
        var screen = await Loaded(WorkoutCatalogs.WithoutBlocks);

        screen.Library.Select(s => s.Difficulty).Should().NotContain(ExerciseDifficulty.Warmup);
        screen.Library[0].Title.Should().Be("Легкі");
    }

    [Fact]
    public async Task ThePicturesTheScreenDraws_GoIntoTheLibraryAndOntoTheCards()
    {
        var screen = await Loaded();
        screen.Library.SelectMany(s => s.Rows).Should().OnlyContain(r => !r.HasPicture);
        screen.Programs.Should().OnlyContain(p => !p.HasPicture);

        await screen.KeepPicturesAsync(Drawn(screen.MissingPictures));

        screen.Library.SelectMany(s => s.Rows).Should().OnlyContain(r => r.HasPicture && File.Exists(r.Picture));
        screen.Programs.Should().OnlyContain(p => p.HasPicture);
        Path.GetFileName(screen.Programs[0].Picture).Should().Be("jumping-jacks.png", "the card shows the workout's cover");
        Path.GetFileName(screen.Programs[2].Picture).Should().Be("side-plank.png");
    }

    [Fact]
    public async Task APressOnAnExerciseOfTheLibrary_ShowsTheFigureDoingIt_AndNothingElse()
    {
        var screen = await Loaded();
        screen.SelectTabCommand.Execute(WorkoutsTab.Exercises);
        var row = screen.Library[1].Rows[0];

        screen.ShowLibraryExerciseCommand.Execute(row);

        screen.IsPreviewOpen.Should().BeTrue();
        screen.IsSessionPreview.Should().BeFalse("there is no session to start from the library");
        screen.IsExerciseShown.Should().BeTrue();
        screen.ShownExerciseId.Should().Be(row.ExerciseId);
        screen.ShownName.Should().Be(row.Name);
        screen.ShownPositionText.Should().Be(row.DifficultyName);

        screen.HideExerciseCommand.Execute(null);

        screen.IsPreviewOpen.Should().BeFalse("the way back from an exercise of the library is off the sheet");
        screen.ShownExerciseId.Should().Be(row.ExerciseId, "the figure fades away as it is");
        _launched.Should().BeNull();
    }

    [Fact]
    public async Task TheListBeforeTheStart_IsAListAgain_AfterTheLibraryUsedTheSheet()
    {
        var screen = await Loaded();
        screen.ShowLibraryExerciseCommand.Execute(screen.Library[1].Rows[0]);
        screen.ClosePreviewCommand.Execute(null);

        screen.StartCommand.Execute(null);

        screen.IsPreviewOpen.Should().BeTrue();
        screen.IsSessionPreview.Should().BeTrue();
        screen.IsExerciseShown.Should().BeFalse();

        screen.ShowLibraryExerciseCommand.Execute(screen.Library[1].Rows[1]);
        screen.IsSessionPreview.Should().BeTrue("the sheet is taken: the library waits");
    }

    // ---- The warm-up, offered before the start ---------------------------------------------

    [Fact]
    public async Task TheWarmup_IsOffered_AndIsOffUntilThePersonTakesIt()
    {
        var screen = await Loaded();

        screen.IsWarmupOffered.Should().BeTrue();
        screen.IsWarmupOn.Should().BeFalse();
        screen.WarmupText.Should().Be("4 вправи · 2:00");
        screen.LengthText.Should().Be("7:50");
        screen.Preview.Should().HaveCount(12);
        screen.Preview.Should().OnlyContain(r => !r.HasHeader, "a session of one part needs no headings");
    }

    [Fact]
    public async Task TakingTheWarmup_PutsItsMovesFirstInTheList_UnderTheirHeading_AndIsRemembered()
    {
        var screen = await Loaded();
        var pace = screen.PaceText;

        await screen.ToggleWarmupCommand.ExecuteAsync(null);

        screen.IsWarmupOn.Should().BeTrue();
        screen.LengthText.Should().Be("10:10", "ten seconds to get ready, two minutes of warm-up, a rest, and the circuit");
        screen.ExercisesText.Should().Be("16 вправ", "the count is of what the list holds, as the session's own '1 of 16'");
        screen.PaceText.Should().Be(pace, "the pace is the workout's, not the warm-up's");
        screen.Preview.Should().HaveCount(16);
        screen.Preview.Take(4).Select(r => r.ExerciseId).Should().Equal(WorkoutCatalogs.WithWarmup.WarmupExercises);
        screen.Preview.Select(r => r.Number).Should().Equal(Enumerable.Range(1, 16));
        screen.Preview[0].Header.Should().Be("Розминка");
        screen.Preview[4].Header.Should().Be("Тренування");
        screen.Preview.Where((_, i) => i != 0 && i != 4).Should().OnlyContain(r => !r.HasHeader);
        screen.Preview[0].Note.Should().BeEmpty();
        screen.Programs.Select(p => p.LengthText).Should().OnlyContain(text => text.Length > 0);
        screen.Programs[0].LengthText.Should().Be("10:10", "a card says what the session takes as things are chosen");
        screen.Programs[0].ExercisesText.Should().Be("16 вправ");

        (await _profiles.GetUserProfileAsync()).IsWorkoutWarmupEnabled.Should().BeTrue();
        (await Loaded()).IsWarmupOn.Should().BeTrue("the answer is kept");

        await screen.ToggleWarmupCommand.ExecuteAsync(null);

        screen.IsWarmupOn.Should().BeFalse();
        screen.LengthText.Should().Be("7:50");
        screen.ExercisesText.Should().Be("12 вправ");
        screen.Programs[0].ExercisesText.Should().Be("12 вправ");
        screen.Preview.Should().HaveCount(12);
    }

    [Fact]
    public async Task ASessionBegunWithTheWarmup_IsLaidOutWithIt()
    {
        var screen = await Loaded();
        await screen.ToggleWarmupCommand.ExecuteAsync(null);

        screen.StartCommand.Execute(null);
        await screen.BeginCommand.ExecuteAsync(null);

        _launched.Should().NotBeNull();
        _launched!.Options.Warmup.Should().BeTrue();
        _launched.Options.Stretch.Should().BeFalse();
    }

    [Fact]
    public async Task WithoutItsMotions_TheWarmupIsNotOffered_AndCannotBeTaken()
    {
        var screen = await Loaded(WorkoutCatalogs.WithoutBlocks);

        await screen.ToggleWarmupCommand.ExecuteAsync(null);

        screen.IsWarmupOffered.Should().BeFalse();
        screen.IsWarmupOn.Should().BeFalse();
        (await _profiles.GetUserProfileAsync()).IsWorkoutWarmupEnabled.Should().BeFalse();
    }

    // ---- The stretch after the workout (D3) ----------------------------------------------------

    [Fact]
    public async Task WithItsMotions_TheStretchIsOffered_AndOffUntilTaken()
    {
        var screen = await Loaded(WorkoutCatalogs.WithBlocks);

        screen.IsStretchOffered.Should().BeTrue();
        screen.IsStretchOn.Should().BeFalse();
        screen.StretchText.Should().Be("4 вправи · 2:00");
        screen.LengthText.Should().Be("7:50");
        screen.Preview.Should().HaveCount(12);
    }

    [Fact]
    public async Task TakingTheStretch_PutsItsMovesLastInTheList_UnderTheirHeading_AndIsRemembered()
    {
        var catalog = WorkoutCatalogs.WithBlocks;
        var screen = await Loaded(catalog);

        await screen.ToggleStretchCommand.ExecuteAsync(null);

        screen.IsStretchOn.Should().BeTrue();
        screen.IsWarmupOn.Should().BeFalse("the two answers are given apart");
        screen.LengthText.Should().Be("10:10", "the circuit, a rest and two minutes of stretch");
        screen.ExercisesText.Should().Be("16 вправ");
        screen.Preview.Should().HaveCount(16);
        screen.Preview.Skip(12).Select(r => r.ExerciseId).Should().Equal(catalog.StretchExercises);
        screen.Preview[0].Header.Should().Be("Тренування");
        screen.Preview[12].Header.Should().Be("Розтяжка");
        screen.Preview.Where((_, i) => i != 0 && i != 12).Should().OnlyContain(r => !r.HasHeader);

        (await _profiles.GetUserProfileAsync()).IsWorkoutStretchEnabled.Should().BeTrue();
        (await Loaded(catalog)).IsStretchOn.Should().BeTrue("the answer is kept");

        await screen.ToggleStretchCommand.ExecuteAsync(null);

        screen.IsStretchOn.Should().BeFalse();
        screen.LengthText.Should().Be("7:50");
        screen.Preview.Should().HaveCount(12);
    }

    [Fact]
    public async Task WithTheWarmupAndTheStretch_TheListHasThreeParts()
    {
        var catalog = WorkoutCatalogs.WithBlocks;
        var screen = await Loaded(catalog);

        await screen.ToggleWarmupCommand.ExecuteAsync(null);
        await screen.ToggleStretchCommand.ExecuteAsync(null);

        screen.IsWarmupOn.Should().BeTrue();
        screen.IsStretchOn.Should().BeTrue();
        screen.LengthText.Should().Be("12:30");
        screen.ExercisesText.Should().Be("20 вправ");
        screen.Preview.Take(4).Select(r => r.ExerciseId).Should().Equal(catalog.WarmupExercises);
        screen.Preview.Skip(16).Select(r => r.ExerciseId).Should().Equal(catalog.StretchExercises);
        screen.Preview.Where(r => r.HasHeader).Select(r => r.Header).Should().Equal("Розминка", "Тренування", "Розтяжка");
    }

    [Fact]
    public async Task ASessionBegunWithTheStretch_IsLaidOutWithIt()
    {
        var screen = await Loaded(WorkoutCatalogs.WithBlocks);
        await screen.ToggleStretchCommand.ExecuteAsync(null);

        screen.StartCommand.Execute(null);
        await screen.BeginCommand.ExecuteAsync(null);

        _launched.Should().NotBeNull();
        _launched!.Options.Stretch.Should().BeTrue();
        _launched.Options.Warmup.Should().BeFalse();
    }

    [Fact]
    public async Task WithoutItsMotions_TheStretchIsNotOffered_AndCannotBeTaken()
    {
        // The warm-up moves here, the stretch does not.
        var screen = await Loaded();

        await screen.ToggleStretchCommand.ExecuteAsync(null);

        screen.IsStretchOffered.Should().BeFalse();
        screen.IsStretchOn.Should().BeFalse();
        (await _profiles.GetUserProfileAsync()).IsWorkoutStretchEnabled.Should().BeFalse();
    }

    // ---- The person's own workouts -----------------------------------------------------------

    [Fact]
    public async Task ABuiltWorkout_StandsAfterTheShippedOnes_WithItsOwnNameLengthAndPicture()
    {
        var built = await Built();

        var screen = await Loaded();

        screen.Programs.Select(p => p.Name).Should().Equal(
            "Класичне коло", "Інтервали 20/10", "Сила кора", "11 хвилин", "Дев'ять на все тіло",
            "Легкий старт", "Усе тіло без стрибків", "Кор", "Ноги й сідниці", "Верх тіла", "Кардіо", "Ранкове");
        var card = screen.Programs[^1];
        card.IsCustom.Should().BeTrue();
        card.Custom!.Id.Should().Be(built.Id);
        card.ExercisesText.Should().Be("3 вправи");
        card.LengthText.Should().Be("2:40", "ten seconds to get ready, three times forty, two rests of fifteen");
        card.ExerciseId.Should().Be("squat", "a built workout is shown by its first exercise");
        screen.Programs.Take(3).Should().OnlyContain(p => !p.IsCustom);
        screen.IsCustomWorkout.Should().BeFalse();
    }

    [Fact]
    public async Task ChoosingABuiltWorkout_ShowsItsOwnPace_NoLevels_AndIsRemembered()
    {
        var built = await Built();
        var screen = await Loaded();

        await screen.SelectProgramCommand.ExecuteAsync(screen.Programs[^1]);

        screen.WorkoutName.Should().Be("Ранкове");
        screen.IsCustomWorkout.Should().BeTrue();
        screen.HasWorkoutAbout.Should().BeFalse();
        screen.IsLevelChoiceShown.Should().BeFalse("a built workout is done as written");
        screen.PaceText.Should().Be(WorkoutText.Pace(40, 15));
        screen.LengthText.Should().Be("2:40");
        screen.Preview.Select(r => r.ExerciseId).Should().Equal("squat", "plank", "push-up");
        (await _profiles.GetUserProfileAsync()).WorkoutId.Should().Be(built.DefinitionId);

        var again = await Loaded();
        again.WorkoutName.Should().Be("Ранкове");
        again.Programs.Single(p => p.IsSelected).Custom!.Id.Should().Be(built.Id);
    }

    [Fact]
    public async Task ASessionOfABuiltWorkout_GoesUnderItsName_AndSaysWhichWorkoutItWas()
    {
        var built = await Built();
        var screen = await Loaded();
        await screen.SelectProgramCommand.ExecuteAsync(screen.Programs[^1]);

        screen.StartCommand.Execute(null);
        await screen.BeginCommand.ExecuteAsync(null);

        _launched.Should().NotBeNull();
        _launched!.Name.Should().Be("Ранкове");
        _launched.Workout.Id.Should().Be(built.DefinitionId);
        _launched.Workout.Exercises.Should().Equal("squat", "plank", "push-up");
        _launched.Context!.CustomWorkout!.Id.Should().Be(built.Id);
    }

    [Fact]
    public async Task ABuiltWorkoutSinceRemoved_IsTheFirstOnOfferAgain()
    {
        var built = await Built();
        var screen = await Loaded();
        await screen.SelectProgramCommand.ExecuteAsync(screen.Programs[^1]);

        await _workouts.DeleteCustomWorkoutAsync(built.Id);
        await screen.LoadAsync();

        screen.Programs.Should().HaveCount(11);
        screen.WorkoutName.Should().Be("Класичне коло");
        screen.IsCustomWorkout.Should().BeFalse();
        screen.Programs.Single(p => p.IsSelected).Workout.Id.Should().Be("classic-circuit");
    }

    [Fact]
    public async Task AWorkoutBuiltWhileTheScreenWasCovered_IsThereWhenItComesBack_AndInHand()
    {
        var screen = await Loaded();

        var built = await Built("Вечірнє");
        var profile = await _profiles.GetUserProfileAsync();
        profile.WorkoutId = built.DefinitionId;        // what the builder does on "Save"
        await _profiles.SaveUserProfileAsync(profile);
        await screen.LoadAsync();

        screen.Programs.Select(p => p.Name).Should().EndWith("Вечірнє");
        screen.WorkoutName.Should().Be("Вечірнє");
        screen.Programs.Count(p => p.IsSelected).Should().Be(1);
    }

    [Fact]
    public async Task TheWayToTheBuilder_IsOpenForANewWorkout_AndForTheBuiltOneInHand()
    {
        var built = await Built();
        var screen = await Loaded();

        await screen.NewWorkoutCommand.ExecuteAsync(null);

        _builderOpened.Should().Be(1);
        _builderParameters.Should().BeNull("a new workout has nothing to hand over");

        await screen.EditWorkoutCommand.ExecuteAsync(null);
        _builderOpened.Should().Be(1, "a shipped workout is not changed");

        await screen.SelectProgramCommand.ExecuteAsync(screen.Programs[^1]);
        await screen.EditWorkoutCommand.ExecuteAsync(null);

        _builderOpened.Should().Be(2);
        _builderParameters![WorkoutRoutes.CustomWorkoutParameter].Should().Be(built.Id.ToString());
    }

    [Fact]
    public async Task AReadOnlyDiary_BuildsNothing_AndAsksForThePaywall()
    {
        var screen = await Loaded();
        _access.SetupGet(a => a.CanWrite).Returns(false);
        using var paywall = new PaywallRequests();

        await screen.NewWorkoutCommand.ExecuteAsync(null);

        paywall.Reasons.Should().Equal(PaywallReason.WriteBlocked);
        _builderOpened.Should().Be(0);
    }

    // ---- The history ------------------------------------------------------------------------------

    [Fact]
    public async Task TheMarks_AreListedWithTheHistory_TheEarnedOnesTicked_TheOthersWithHowFarTheyAre()
    {
        await Session(daysAgo: 1);
        await Session(daysAgo: 0);
        await Session(daysAgo: 3, WorkoutOutcome.Aborted, done: 4);

        var screen = await Loaded();

        screen.Marks.Select(m => m.Name).Should().Equal(
            "Перше тренування", "10 тренувань", "50 тренувань", "100 тренувань",
            "Серія 7 днів", "Серія 30 днів", "Пройдений план", "Власне тренування");
        screen.Marks.Where(m => m.IsEarned).Select(m => m.Kind).Should().Equal(WorkoutAchievementKind.FirstWorkout);
        screen.Marks.Select(m => m.Progress).Should().Equal(
            "", "2 з 10", "2 з 50", "2 з 100", "2 з 7", "2 з 30", "", "");
        screen.MarksText.Should().Be("1 з 8");
    }

    [Fact]
    public async Task TheMarkOfAFinishedPlan_StandsWithTheOthers_NowThatPlansAreOnTheScreen()
    {
        var screen = await Loaded();

        screen.Marks.Should().Contain(m => m.Kind == WorkoutAchievementKind.PlanCompleted);
        screen.Marks.Should().HaveCount(8).And.OnlyContain(m => !m.IsEarned);
        screen.MarksText.Should().Be("0 з 8");
    }

    [Fact]
    public async Task TheHistory_IsByMonth_TheLatestFirst_WithWhatEachMonthCameTo()
    {
        await Session(12);                                                  // 25 November
        await Session(10);                                                  // 27 November
        await Session(0);                                                   // 7 December
        await Session(1, WorkoutOutcome.Aborted, done: 2);                  // 6 December, does not count

        var screen = await Loaded();

        screen.HasHistory.Should().BeTrue();
        screen.History.Select(m => m.Title).Should().Equal("Грудень 2026", "Листопад 2026");
        screen.History[0].Rows.Select(r => r.DateText).Should().Equal("7 грудня", "6 грудня");
        screen.History[0].Summary.Should().Be("1 · 8 хв", "the one broken off is listed and not counted");
        screen.History[1].Rows.Select(r => r.DateText).Should().Equal("27 листопада", "25 листопада");
        screen.History[1].Summary.Should().Be("2 · 16 хв");
    }

    [Fact]
    public async Task AMonthWithNothingThatCounts_SaysNothingAboutItsTotal()
    {
        await Session(0, WorkoutOutcome.Aborted, done: 1);

        var screen = await Loaded();

        screen.History.Should().ContainSingle().Which.Summary.Should().BeEmpty();
    }
}
