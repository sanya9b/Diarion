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
/// The module's screen in three leaves (the owner's words of 2026-12-08 and 2026-12-09): the day,
/// the workouts with the person's own among them and the warm-up offered before the start, and the
/// library of exercises by difficulty. The diary behind it is real and in memory; the catalogue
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
            catalog, new WorkoutTimelineBuilder(catalog), _workouts, _profiles, _access.Object, WorkoutGuards.Open(),
            _navigation.Object, _dialogs.Object, _pictures, _clock) { PictureStyle = "#E9E7E1/168" };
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
    public async Task TheScreen_OpensOnTheDay_AndOneLeafIsShownAtATime()
    {
        var screen = await Loaded();

        screen.Tab.Should().Be(WorkoutsTab.Today);
        (screen.IsTodayTab, screen.IsProgramsTab, screen.IsExercisesTab).Should().Be((true, false, false));

        screen.SelectTabCommand.Execute(WorkoutsTab.Programs);
        (screen.IsTodayTab, screen.IsProgramsTab, screen.IsExercisesTab).Should().Be((false, true, false));

        screen.SelectTabCommand.Execute(WorkoutsTab.Exercises);
        (screen.IsTodayTab, screen.IsProgramsTab, screen.IsExercisesTab).Should().Be((false, false, true));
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

        screen.Library.Where(s => s.IsByDifficulty).Select(s => s.Difficulty).Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
        screen.Library[0].Difficulty.Should().Be(ExerciseDifficulty.Warmup);
        screen.Library[0].Title.Should().Be("Розминка й розтяжка");
        screen.Library[0].Level.Should().Be(0, "the owner's category 0 is the warm-up moves");
        screen.Library[0].Rows.Select(r => r.ExerciseId).Should().Equal(
            [.. catalog.WarmupExercises, "shoulder-circles", "side-bends", "forward-back-bends", "overhead-reach-breath",
                "big-arm-circles", "side-leg-swings", "standing-knee-hug"],
            "the four moves the figure leads before a workout, then the warm-up moves that are in no block");
        screen.Library[0].Rows.Where(r => r.ExerciseId != "side-leg-swings")
            .Should().OnlyContain(r => r.Note == "Розминка", "the category holds the stretch too, so a row says which it is");
        screen.Library[0].Rows[^2].Note.Should().Be("Розминка · на кожен бік", "the leg swings are done with one leg and then with the other");
        screen.Library[0].CountText.Should().Be("11 вправ");

        var listed = screen.Library.SelectMany(s => s.Rows).Select(r => r.ExerciseId).ToList();
        listed.Should().BeEquivalentTo(catalog.LibraryExercises.Select(e => e.Id));
        listed.Should().NotContain("burpee-no-jump", "a form that is only somebody's variant is not listed on its own");
        listed.Should().OnlyContain(id => catalog.Exercise(id).Animated);
        screen.Library.Where(s => s.IsByDifficulty).Should().OnlyContain(s => s.Rows.All(r => r.Difficulty == s.Difficulty));
    }

    [Fact]
    public async Task WhatNeedsABar_StandsAfterTheCategories_UnderTheNameOfItsKind()
    {
        var screen = await Loaded();

        var kind = screen.Library[^2];
        kind.IsByDifficulty.Should().BeFalse();
        kind.Equipment.Should().Be(WorkoutEquipment.BarAndDips);
        kind.Title.Should().Be("Турнік і бруси");
        kind.Rows.Select(r => r.ExerciseId).Should().Equal("pull-up", "inverted-row", "bar-dip", "dead-hang", "hanging-knee-raise");
        kind.CountText.Should().Be("5 вправ");
        screen.Library.Where(s => s.IsByDifficulty).SelectMany(s => s.Rows)
            .Should().NotContain(r => r.ExerciseId == "pull-up", "a category of difficulty holds what a circuit is built from");

        // What needs weights stands after it, the last of the library, in the catalogue's order.
        var weights = screen.Library[^1];
        weights.IsByDifficulty.Should().BeFalse();
        weights.Equipment.Should().Be(WorkoutEquipment.Weights);
        weights.Title.Should().Be("Гантелі та штанга");
        weights.Rows.Select(r => r.ExerciseId).Should().Equal(
            "goblet-squat", "dumbbell-row", "dumbbell-floor-press", "dumbbell-shoulder-press", "dumbbell-deadlift",
            "dumbbell-curl", "dumbbell-triceps-extension", "dumbbell-lunge", "dumbbell-russian-twist",
            "barbell-squat", "barbell-row", "barbell-floor-press", "barbell-overhead-press", "barbell-deadlift",
            "barbell-curl", "barbell-triceps-extension", "barbell-lunge", "barbell-glute-bridge");
        weights.CountText.Should().Be("18 вправ");
        screen.Library.Where(s => s.IsByDifficulty).SelectMany(s => s.Rows)
            .Should().NotContain(r => r.ExerciseId == "goblet-squat");
        screen.LibraryFilters[^1].Name.Should().Be("Гантелі та штанга");

        // The bar has a way of its own to look through the library, after the categories.
        var choice = screen.LibraryFilters[^2];
        choice.Name.Should().Be("Турнік і бруси");
        choice.IsAll.Should().BeFalse();
        screen.SelectLibraryFilterCommand.Execute(choice);
        screen.ShownLibrary.Should().ContainSingle().Which.Should().BeSameAs(kind);

        // A category of difficulty does not hold it, and "all" does.
        screen.SelectLibraryFilterCommand.Execute(screen.LibraryFilters[1]);
        screen.ShownLibrary.Should().NotContain(kind);
        screen.SelectLibraryFilterCommand.Execute(screen.LibraryFilters[0]);
        screen.ShownLibrary.Should().Contain(kind);
    }

    [Fact]
    public async Task WithTheMotionsOfTheStretch_CategoryZeroHoldsBoth_AndEachRowSaysWhichItIs()
    {
        var screen = await Loaded(WorkoutCatalogs.WithBlocks);

        var rows = screen.Library[0].Rows;

        rows.Should().HaveCount(21, "eleven moves of the warm-up kind and ten stretches");
        rows.Take(9).Should().OnlyContain(r => r.Note == "Розминка");
        rows[9].Note.Should().Be("Розминка · на кожен бік");
        rows[10].Note.Should().Be("Розминка", "the knee hug changes legs every time: there is nothing to say about sides");
        rows.Take(11).Select(r => r.ExerciseId).Should().EndWith(
            ["shoulder-circles", "side-bends", "forward-back-bends", "overhead-reach-breath", "big-arm-circles",
                "side-leg-swings", "standing-knee-hug"],
            "they come later in the catalogue than the stretches, and still stand with the warm-up");
        rows.Skip(11).Select(r => r.Note).Should().Equal(
            "Розтяжка", "Розтяжка", "Розтяжка", "Розтяжка", "Розтяжка · на кожен бік", "Розтяжка", "Розтяжка",
            "Розтяжка · на кожен бік", "Розтяжка · на кожен бік", "Розтяжка · на кожен бік");
        rows[^1].ExerciseId.Should().Be("lying-twist");
        screen.Library[0].CountText.Should().Be("21 вправа");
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

        screen.Library.Where(s => s.IsByDifficulty).Select(s => s.Difficulty).Should().NotContain(ExerciseDifficulty.Warmup);
        screen.Library[0].Title.Should().Be("Легкі");
        screen.LibraryFilters.Select(f => f.Name)
            .Should().Equal("Усі", "Легкі", "Середні", "Складні", "Турнік і бруси", "Гантелі та штанга");
    }

    // ---- The ways to look through the library (the owner's word of 2026-12-09) --------------

    [Fact]
    public async Task TheLibrary_IsLookedThroughByCategory_AllOfItFirst()
    {
        var screen = await Loaded(WorkoutCatalogs.WithBlocks);

        // All of it, the categories of difficulty, then what needs equipment, a kind under its name.
        screen.LibraryFilters.Select(f => f.Name)
            .Should().Equal("Усі", "Розминка й розтяжка", "Легкі", "Середні", "Складні", "Турнік і бруси", "Гантелі та штанга");
        screen.LibraryFilters.Skip(1).Where(f => f.Equipment == WorkoutEquipment.None).Select(f => f.Difficulty)
            .Should().Equal(screen.Library.Where(s => s.IsByDifficulty).Select(s => (ExerciseDifficulty?)s.Difficulty));
        screen.LibraryFilters.TakeLast(2).Select(f => f.Equipment)
            .Should().Equal(WorkoutEquipment.BarAndDips, WorkoutEquipment.Weights);
        screen.LibraryFilters.TakeLast(2).Should().OnlyContain(f => f.Difficulty == null);
        screen.LibraryFilter.IsAll.Should().BeTrue();
        screen.LibraryFilters.Where(f => f.IsSelected).Should().Equal(screen.LibraryFilter);
        screen.ShownLibrary.Should().Equal(screen.Library);
        screen.IsLibraryFilterShown.Should().BeTrue();
    }

    [Fact]
    public async Task ACategoryChosen_LeavesItsExercisesAlone_AndAllBringsTheRestBack()
    {
        var screen = await Loaded(WorkoutCatalogs.WithBlocks);
        var whole = screen.Library.ToList();
        var changes = new List<string?>();
        screen.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        var hard = screen.LibraryFilters.Single(f => f.Difficulty == ExerciseDifficulty.Hard);
        screen.SelectLibraryFilterCommand.Execute(hard);

        screen.LibraryFilter.Should().BeSameAs(hard);
        screen.LibraryFilters.Where(f => f.IsSelected).Should().Equal(hard);
        screen.ShownLibrary.Should().ContainSingle().Which.Should().BeSameAs(whole.Single(s => s.Difficulty == ExerciseDifficulty.Hard));
        screen.Library.Should().Equal(whole, "the library itself stays whole: the pictures go to every row of it");
        changes.Should().Contain(nameof(WorkoutsViewModel.LibraryFilter), "the page fades the list in when it changes");

        screen.SelectLibraryFilterCommand.Execute(screen.LibraryFilters[0]);

        screen.LibraryFilter.IsAll.Should().BeTrue();
        screen.ShownLibrary.Should().Equal(whole);
    }

    [Fact]
    public async Task TheCategoryInForce_ChosenAgain_ChangesNothing_NorDoesAChoiceOfAnotherScreen()
    {
        var screen = await Loaded(WorkoutCatalogs.WithBlocks);
        var easy = screen.LibraryFilters.Single(f => f.Difficulty == ExerciseDifficulty.Easy);
        screen.SelectLibraryFilterCommand.Execute(easy);
        var changes = new List<string?>();
        screen.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        screen.SelectLibraryFilterCommand.Execute(easy);
        screen.SelectLibraryFilterCommand.Execute(null);
        screen.SelectLibraryFilterCommand.Execute(ExerciseLibraryFilterChoice.Of(ExerciseDifficulty.Hard));

        changes.Should().BeEmpty();
        screen.LibraryFilter.Should().BeSameAs(easy);
        screen.ShownLibrary.Should().ContainSingle().Which.Difficulty.Should().Be(ExerciseDifficulty.Easy);
    }

    [Fact]
    public async Task ThePictures_ReachTheRowsOfACategoryThatIsNotShown()
    {
        var screen = await Loaded(WorkoutCatalogs.WithBlocks);
        screen.SelectLibraryFilterCommand.Execute(screen.LibraryFilters.Single(f => f.Difficulty == ExerciseDifficulty.Easy));
        var hidden = screen.Library.Where(s => s.Difficulty != ExerciseDifficulty.Easy).SelectMany(s => s.Rows).ToList();
        hidden.Should().NotBeEmpty().And.OnlyContain(r => !r.HasPicture);

        await screen.KeepPicturesAsync(Drawn(screen.MissingPictures));

        hidden.Should().OnlyContain(r => r.HasPicture, "a category chosen later must not come up without its pictures");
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
        screen.WarmupText.Should().Be("4 вправи · 1:20", "four moves of twenty seconds");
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
        screen.LengthText.Should().Be("9:30", "ten seconds to get ready, four warm-up moves of twenty seconds, a rest, and the circuit");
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
        screen.Programs[0].LengthText.Should().Be("9:30", "a card says what the session takes as things are chosen");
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
        screen.LengthText.Should().Be("11:50", "a warm-up of 1:20 before and a stretch of two minutes after");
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
            "Легкий старт", "Заряд енергії", "Усе тіло без стрибків", "Кор", "Прес на підлозі", "Прес і планки",
            "Прес: складні вправи", "Ноги й сідниці", "Сідниці: легкі вправи", "Сідниці й стегна",
            "Сідниці зі стрибками", "Верх тіла", "Кардіо", "Кардіо без стрибків", "Довге кардіо-коло",
            "Інтервали 30/30", "Інтервали 40/20", "Ранкове");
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

        screen.Programs.Should().HaveCount(22);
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

    // ---- The ways to look through the workouts (the owner's word of 2026-12-09) -------------------

    [Fact]
    public async Task TheWorkouts_AreLookedThroughByWhatTheyAreAbout()
    {
        var screen = await Loaded();

        screen.Filters.Select(f => f.Name).Should().Equal("Усі", "Усе тіло", "Кор", "Ноги", "Верх тіла", "Кардіо");
        screen.Filter.IsAll.Should().BeTrue();
        screen.Filters.Where(f => f.IsSelected).Should().Equal(screen.Filter);
        screen.ShownPrograms.Should().Equal(screen.Programs);

        var core = screen.Filters.Single(f => f.Focus == WorkoutFocus.Core);
        screen.SelectFilterCommand.Execute(core);

        screen.Filter.Should().BeSameAs(core);
        screen.Filters.Where(f => f.IsSelected).Should().Equal(core);
        screen.ShownPrograms.Select(p => p.Workout.Id).Should().Equal("core-stability", "core", "abs-floor", "abs-planks", "abs-hard");

        screen.SelectFilterCommand.Execute(screen.Filters[0]);

        screen.ShownPrograms.Should().Equal(screen.Programs);
    }

    [Fact]
    public async Task EveryFilter_HoldsAWorkout_AndEveryShippedWorkoutStandsUnderOne()
    {
        var screen = await Loaded();
        var seen = new List<string>();

        foreach (var filter in screen.Filters.Where(f => !f.IsAll))
        {
            screen.SelectFilterCommand.Execute(filter);
            screen.ShownPrograms.Should().NotBeEmpty($"the filter '{filter.Name}' is offered");
            seen.AddRange(screen.ShownPrograms.Select(p => p.Workout.Id));
        }

        seen.Should().BeEquivalentTo(screen.Programs.Select(p => p.Workout.Id), "each stands under one thing it is about");
    }

    [Fact]
    public async Task ThePersonsOwn_HaveAFilterOfTheirs_WhileThereIsOne()
    {
        var screen = await Loaded();
        screen.Filters.Should().NotContain(f => f.IsOwn);

        var built = await Built();
        await screen.LoadAsync();

        var own = screen.Filters.Should().ContainSingle(f => f.IsOwn).Subject;
        own.Name.Should().Be("Свої");
        screen.Filters[^1].Should().BeSameAs(own);
        screen.ShownPrograms.Should().Contain(p => p.IsCustom, "under 'all' a built workout stands with the rest");

        screen.SelectFilterCommand.Execute(own);
        screen.ShownPrograms.Should().ContainSingle().Which.Name.Should().Be("Ранкове");

        await _workouts.DeleteCustomWorkoutAsync(built.Id);
        await screen.LoadAsync();

        screen.Filters.Should().NotContain(f => f.IsOwn);
        screen.Filter.IsAll.Should().BeTrue("standing on a filter that is gone would leave the leaf empty");
        screen.Filters[0].IsSelected.Should().BeTrue();
        screen.ShownPrograms.Should().Equal(screen.Programs);
    }

    [Fact]
    public async Task ABuiltWorkout_StandsUnderNoPartOfTheBody()
    {
        await Built();
        var screen = await Loaded();

        foreach (var filter in screen.Filters.Where(f => f.Focus is not null))
        {
            screen.SelectFilterCommand.Execute(filter);
            screen.ShownPrograms.Should().NotContain(p => p.IsCustom);
        }
    }

    [Fact]
    public async Task TheFilterInForce_StaysWhenTheScreenIsReadAgain()
    {
        var screen = await Loaded();
        var cardio = screen.Filters.Single(f => f.Focus == WorkoutFocus.Cardio);
        screen.SelectFilterCommand.Execute(cardio);
        var shown = screen.ShownPrograms.ToList();

        await screen.LoadAsync();

        screen.Filter.Should().BeSameAs(cardio);
        screen.ShownPrograms.Should().Equal(shown);
    }

    [Fact]
    public async Task APressOnAWorkout_TakesItInHand_AndBringsUpWhatItHolds()
    {
        var screen = await Loaded();
        var cardio = screen.Programs.Single(p => p.Workout.Id == "cardio");

        await screen.OpenProgramCommand.ExecuteAsync(cardio);

        cardio.IsSelected.Should().BeTrue();
        screen.WorkoutName.Should().Be(cardio.Name);
        screen.IsPreviewOpen.Should().BeTrue();
        screen.IsSessionPreview.Should().BeTrue();
        screen.TodayName.Should().Be(cardio.Name, "with no plan the day's workout is the one in hand");

        // The one already in hand: its list comes up all the same.
        screen.ClosePreviewCommand.Execute(null);
        await screen.OpenProgramCommand.ExecuteAsync(cardio);

        screen.IsPreviewOpen.Should().BeTrue();
    }

    [Fact]
    public async Task InAReadOnlyDiary_APressOnAWorkout_ShowsWhy_AndNoList()
    {
        var screen = await Loaded();
        _access.SetupGet(a => a.CanWrite).Returns(false);
        using var paywall = new PaywallRequests();

        await screen.OpenProgramCommand.ExecuteAsync(screen.Programs.Single(p => p.Workout.Id == "cardio"));

        paywall.Reasons.Should().Equal(PaywallReason.WriteBlocked);
        screen.IsPreviewOpen.Should().BeFalse();
    }

    [Fact]
    public async Task ChangingABuiltWorkout_FromItsList_PutsTheListAway()
    {
        var built = await Built();
        var screen = await Loaded();
        await screen.OpenProgramCommand.ExecuteAsync(screen.Programs.Single(p => p.IsCustom));

        await screen.EditWorkoutCommand.ExecuteAsync(null);

        screen.IsPreviewOpen.Should().BeFalse("the builder is not opened over a sheet");
        _builderParameters![WorkoutRoutes.CustomWorkoutParameter].Should().Be(built.Id.ToString());
    }
}
