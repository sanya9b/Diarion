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
/// The builder of the person's own workouts (spec 22, "Конструктор"; the owner's word of
/// 2026-12-08): a name, exercises of the library in any order, the seconds of work and of rest,
/// and nothing kept until "Save". The diary behind it is real and in memory.
/// </summary>
public class WorkoutBuilderViewModelTests : IDisposable
{
    private static readonly WorkoutCatalog Catalog = WorkoutCatalogs.WithWarmup;

    private readonly CultureInfo? _previousCulture = AppResources.Culture;
    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly ProfileService _profiles;
    private readonly WorkoutService _workouts;
    private readonly Mock<IAccessGuard> _access = new();
    private readonly Mock<INavigationService> _navigation = new();
    private readonly Mock<IDialogService> _dialogs = new();
    private readonly string _pictureFolder = Path.Combine(Path.GetTempPath(), "diarion-tests", Guid.NewGuid().ToString("N"));
    private readonly ExercisePictureStore _pictures;
    private bool _answer = true;
    private int _asked;

    public WorkoutBuilderViewModelTests()
    {
        AppResources.Culture = new CultureInfo("uk");
        _profiles = new ProfileService(_db);
        _workouts = new WorkoutService(_db, Catalog, _profiles);
        _pictures = new ExercisePictureStore(_pictureFolder, "1");
        _access.SetupGet(a => a.CanWrite).Returns(true);
        _navigation.Setup(n => n.NavigateBackAsync()).Returns(Task.CompletedTask);
        _dialogs.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(() =>
            {
                _asked++;
                return _answer;
            });
    }

    public void Dispose()
    {
        AppResources.Culture = _previousCulture;
        _db.Dispose();
        if (Directory.Exists(_pictureFolder)) Directory.Delete(_pictureFolder, recursive: true);
    }

    private async Task<WorkoutBuilderViewModel> Builder(Guid? workout = null)
    {
        var builder = new WorkoutBuilderViewModel(
            Catalog, new WorkoutTimelineBuilder(Catalog), _workouts, _profiles, _access.Object, _navigation.Object,
            _dialogs.Object, _pictures)
        {
            PictureStyle = "#E9E7E1/168",
            WorkoutId = workout?.ToString()
        };
        await builder.LoadAsync();
        return builder;
    }

    private static ExerciseLibraryRow Pick(WorkoutBuilderViewModel builder, string exerciseId) =>
        builder.Sections.SelectMany(s => s.Rows).Single(r => r.ExerciseId == exerciseId);

    /// <summary>A press on the tile of each, as a finger does it.</summary>
    private static void Add(WorkoutBuilderViewModel builder, params string[] exerciseIds)
    {
        foreach (var id in exerciseIds) builder.AddCommand.Execute(Pick(builder, id));
    }

    /// <summary>A press on the plus of the counter of each.</summary>
    private static void Plus(WorkoutBuilderViewModel builder, params string[] exerciseIds)
    {
        foreach (var id in exerciseIds) builder.AddOneCommand.Execute(Pick(builder, id));
    }

    private static void Minus(WorkoutBuilderViewModel builder, string exerciseId) =>
        builder.RemoveOneCommand.Execute(Pick(builder, exerciseId));

    private Task<CustomWorkout> Kept() => _workouts.SaveCustomWorkoutAsync(new CustomWorkout
    {
        Name = "Ранкове",
        Exercises = ["squat", "plank", "push-up"],
        WorkSeconds = 40,
        RestSeconds = 15
    });

    private void VerifyBack(Times times) => _navigation.Verify(n => n.NavigateBackAsync(), times);

    // ---- A new workout -------------------------------------------------------------

    [Fact]
    public async Task ANewWorkout_StartsEmpty_AtThePaceOfTheMiddleLevel_WithTheLibraryToChooseFrom()
    {
        var builder = await Builder();

        builder.Title.Should().Be("Нове тренування");
        builder.IsNew.Should().BeTrue();
        builder.Name.Should().BeEmpty();
        builder.Rows.Should().BeEmpty();
        builder.HasRows.Should().BeFalse();
        builder.SummaryText.Should().BeEmpty();
        builder.WorkText.Should().Be("30 с");
        builder.RestText.Should().Be("10 с");
        builder.HasError.Should().BeFalse();
        builder.IsPickerOpen.Should().BeFalse();

        builder.Sections.Select(s => s.Difficulty).Should().BeInAscendingOrder();
        builder.Sections[0].Title.Should().Be("Розминка й розтяжка", "category 0 is there to build from like any other");
        // A built workout is a circuit, and a circuit is done without equipment: nothing of the bar is offered.
        builder.Sections.SelectMany(s => s.Rows).Select(r => r.ExerciseId)
            .Should().BeEquivalentTo(Catalog.LibraryExercises.Where(e => e.Equipment == WorkoutEquipment.None).Select(e => e.Id))
            .And.NotContain("pull-up");
        builder.Sections.Should().OnlyContain(s => s.IsByDifficulty);
        builder.Sections.SelectMany(s => s.Rows).Should().OnlyContain(r => r.Count == 0 && !r.IsAdded);
    }

    [Fact]
    public async Task AddedExercises_StandInTheOrderTheyWereAdded_AndTheWorkoutSaysWhatItComesTo()
    {
        var builder = await Builder();

        Add(builder, "squat", "plank", "arm-circles");

        builder.Rows.Select(r => r.ExerciseId).Should().Equal("squat", "plank", "arm-circles");
        builder.Rows.Select(r => r.Number).Should().Equal(1, 2, 3);
        builder.Rows[0].Name.Should().Be(WorkoutText.ExerciseName("squat"));
        builder.Rows[0].Note.Should().Be("Ноги");
        builder.HasRows.Should().BeTrue();
        builder.SummaryText.Should().Be("2:00 · 3 вправи", "ten seconds to get ready, three times thirty, two rests of ten");
        Pick(builder, "squat").Count.Should().Be(1);
        Pick(builder, "squat").IsAdded.Should().BeTrue();
        Pick(builder, "push-up").IsAdded.Should().BeFalse();
    }

    // The owner, 2026-12-08: "по тапу одразу додаються повторення вправи але не можна зняти в тому
    // вікні ... щоб можна було змінювати кількість одразу бо можна випадкові тапи робити".

    [Fact]
    public async Task APressOnAnExerciseAlreadyIn_AddsNoRepeat()
    {
        var builder = await Builder();

        Add(builder, "squat", "plank", "squat");

        builder.Rows.Select(r => r.ExerciseId).Should().Equal("squat", "plank");
        Pick(builder, "squat").Count.Should().Be(1, "a stray press on a tile is not a wish to do the exercise twice");
        builder.HasError.Should().BeFalse();
    }

    [Fact]
    public async Task ThePlusOfTheCounter_PutsTheExerciseInOnceMore_AtTheEnd()
    {
        var builder = await Builder();
        Add(builder, "squat", "plank");

        Plus(builder, "squat");

        builder.Rows.Select(r => r.ExerciseId).Should().Equal("squat", "plank", "squat");
        builder.Rows.Select(r => r.Number).Should().Equal(1, 2, 3);
        Pick(builder, "squat").Count.Should().Be(2);
        builder.SummaryText.Should().Be("2:00 · 3 вправи");
    }

    [Fact]
    public async Task ThePlusOfAnExerciseNotInYet_PutsItIn()
    {
        var builder = await Builder();

        Plus(builder, "plank");

        builder.Rows.Select(r => r.ExerciseId).Should().Equal("plank");
        Pick(builder, "plank").Count.Should().Be(1);
    }

    [Fact]
    public async Task TheMinusOfTheCounter_TakesOutTheLastPlaceTheExerciseStandsAt_DownToNone()
    {
        var builder = await Builder();
        Add(builder, "squat", "plank");
        Plus(builder, "squat", "push-up");
        builder.Rows.Select(r => r.ExerciseId).Should().Equal("squat", "plank", "squat", "push-up");

        Minus(builder, "squat");

        builder.Rows.Select(r => r.ExerciseId).Should().Equal("squat", "plank", "push-up");
        builder.Rows.Select(r => r.Number).Should().Equal(1, 2, 3);
        Pick(builder, "squat").Count.Should().Be(1);
        builder.SummaryText.Should().Be("2:00 · 3 вправи");

        Minus(builder, "squat");

        builder.Rows.Select(r => r.ExerciseId).Should().Equal("plank", "push-up");
        Pick(builder, "squat").IsAdded.Should().BeFalse();

        Minus(builder, "squat");

        builder.Rows.Should().HaveCount(2, "there is none of it left to take out");
    }

    [Fact]
    public async Task APressAfterTheCounterWentBackToNone_PutsTheExerciseInAgain()
    {
        var builder = await Builder();
        Add(builder, "squat");
        Minus(builder, "squat");

        Add(builder, "squat");

        builder.Rows.Select(r => r.ExerciseId).Should().Equal("squat");
    }

    [Fact]
    public async Task ARow_MovesUpAndDown_ButNotPastTheEnds()
    {
        var builder = await Builder();
        Add(builder, "squat", "plank", "push-up");
        (builder.Rows[0].CanMoveUp, builder.Rows[0].CanMoveDown).Should().Be((false, true));
        (builder.Rows[2].CanMoveUp, builder.Rows[2].CanMoveDown).Should().Be((true, false));

        builder.MoveUpCommand.Execute(builder.Rows[2]);
        builder.Rows.Select(r => r.ExerciseId).Should().Equal("squat", "push-up", "plank");
        builder.Rows.Select(r => r.Number).Should().Equal(1, 2, 3);

        builder.MoveDownCommand.Execute(builder.Rows[0]);
        builder.Rows.Select(r => r.ExerciseId).Should().Equal("push-up", "squat", "plank");
        (builder.Rows[0].CanMoveUp, builder.Rows[1].CanMoveUp).Should().Be((false, true));

        builder.MoveUpCommand.Execute(builder.Rows[0]);
        builder.MoveDownCommand.Execute(builder.Rows[2]);
        builder.Rows.Select(r => r.ExerciseId).Should().Equal("push-up", "squat", "plank");
    }

    [Fact]
    public async Task ARemovedRow_IsGone_AndTheRestCloseUp()
    {
        var builder = await Builder();
        Add(builder, "squat", "plank", "push-up");

        builder.RemoveCommand.Execute(builder.Rows[1]);

        builder.Rows.Select(r => r.ExerciseId).Should().Equal("squat", "push-up");
        builder.Rows.Select(r => r.Number).Should().Equal(1, 2);
        Pick(builder, "plank").IsAdded.Should().BeFalse();
        builder.SummaryText.Should().Be("1:20 · 2 вправи");
    }

    [Fact]
    public async Task TheSeconds_GoByFive_WithinTheirBounds_AndNoRestIsSaidInWords()
    {
        var builder = await Builder();
        Add(builder, "squat", "plank");

        builder.MoreWorkCommand.Execute(null);
        builder.LessRestCommand.Execute(null);
        builder.WorkText.Should().Be("35 с");
        builder.RestText.Should().Be("5 с");
        builder.SummaryText.Should().Be("1:25 · 2 вправи");

        builder.LessRestCommand.Execute(null);
        builder.LessRestCommand.Execute(null);
        builder.RestSeconds.Should().Be(0);
        builder.RestText.Should().Be("0 с");

        for (var i = 0; i < 20; i++) builder.LessWorkCommand.Execute(null);
        builder.WorkSeconds.Should().Be(CustomWorkout.MinWorkSeconds);

        for (var i = 0; i < 100; i++)
        {
            builder.MoreWorkCommand.Execute(null);
            builder.MoreRestCommand.Execute(null);
        }

        builder.WorkSeconds.Should().Be(CustomWorkout.MaxWorkSeconds);
        builder.RestSeconds.Should().Be(CustomWorkout.MaxRestSeconds);
    }

    [Fact]
    public async Task AWorkout_HoldsNoMoreThanItsLimit_AndSaysSo()
    {
        var builder = await Builder();

        for (var i = 0; i < WorkoutBuilderViewModel.MaxExercises + 2; i++) Plus(builder, "squat");

        builder.Rows.Should().HaveCount(WorkoutBuilderViewModel.MaxExercises);
        builder.Error.Should().Contain(WorkoutBuilderViewModel.MaxExercises.ToString(CultureInfo.InvariantCulture));

        Minus(builder, "squat");

        builder.HasError.Should().BeFalse("with one taken out there is room again");
    }

    [Fact]
    public async Task TheLibrary_ComesUpWithoutWhatStoppedTheLastSave()
    {
        var builder = await Builder();
        await builder.SaveCommand.ExecuteAsync(null);
        builder.HasError.Should().BeTrue();

        builder.OpenPickerCommand.Execute(null);

        builder.HasError.Should().BeFalse("the library says what stops an exercise going in, nothing else");
        builder.IsPickerOpen.Should().BeTrue();
    }

    // ---- Keeping it ------------------------------------------------------------------

    [Fact]
    public async Task Save_KeepsTheWorkout_PutsItInHand_AndGoesBack()
    {
        var builder = await Builder();
        builder.Name = "  Ранкове  ";
        Add(builder, "arm-circles", "squat", "plank");
        builder.MoreWorkCommand.Execute(null);

        await builder.SaveCommand.ExecuteAsync(null);

        var kept = (await _workouts.GetCustomWorkoutsAsync()).Should().ContainSingle().Subject;
        kept.Name.Should().Be("Ранкове");
        kept.Exercises.Should().Equal("arm-circles", "squat", "plank");
        kept.WorkSeconds.Should().Be(35);
        kept.RestSeconds.Should().Be(10);
        (await _profiles.GetUserProfileAsync()).WorkoutId.Should().Be(kept.DefinitionId);
        VerifyBack(Times.Once());
        _asked.Should().Be(0);
    }

    [Fact]
    public async Task WithoutAName_OrWithoutAnExercise_NothingIsKept_AndThePageSaysWhatIsMissing()
    {
        var builder = await Builder();
        Add(builder, "squat");

        await builder.SaveCommand.ExecuteAsync(null);
        builder.Error.Should().Be("Дайте тренуванню назву.");

        builder.Name = "Ранкове";
        builder.HasError.Should().BeFalse("what was said is taken back once the person acts on it");
        builder.RemoveCommand.Execute(builder.Rows[0]);

        await builder.SaveCommand.ExecuteAsync(null);
        builder.Error.Should().Be("Додайте хоча б одну вправу.");

        (await _workouts.GetCustomWorkoutsAsync()).Should().BeEmpty();
        VerifyBack(Times.Never());
    }

    [Fact]
    public async Task AReadOnlyDiary_KeepsNothing_AndAsksForThePaywall()
    {
        var builder = await Builder();
        builder.Name = "Ранкове";
        Add(builder, "squat");
        _access.SetupGet(a => a.CanWrite).Returns(false);
        using var paywall = new PaywallRequests();

        await builder.SaveCommand.ExecuteAsync(null);

        paywall.Reasons.Should().Equal(PaywallReason.WriteBlocked);
        VerifyBack(Times.Never());
    }

    // ---- Changing a kept one --------------------------------------------------------------

    [Fact]
    public async Task ABuiltWorkout_OpensAsItWasKept()
    {
        var kept = await Kept();

        var builder = await Builder(kept.Id);

        builder.Title.Should().Be("Своє тренування");
        builder.IsNew.Should().BeFalse();
        builder.Name.Should().Be("Ранкове");
        builder.Rows.Select(r => r.ExerciseId).Should().Equal("squat", "plank", "push-up");
        builder.WorkText.Should().Be("40 с");
        builder.RestText.Should().Be("15 с");
        builder.SummaryText.Should().Be("2:40 · 3 вправи");
        Pick(builder, "plank").IsAdded.Should().BeTrue();
    }

    [Fact]
    public async Task SavingAChangedWorkout_ReplacesIt_AndDoesNotMakeASecondOne()
    {
        var kept = await Kept();
        var builder = await Builder(kept.Id);

        builder.Name = "Вечірнє";
        builder.RemoveCommand.Execute(builder.Rows[2]);
        Add(builder, "crunches");
        await builder.SaveCommand.ExecuteAsync(null);

        var after = (await _workouts.GetCustomWorkoutsAsync()).Should().ContainSingle().Subject;
        after.Id.Should().Be(kept.Id);
        after.Name.Should().Be("Вечірнє");
        after.Exercises.Should().Equal("squat", "plank", "crunches");
    }

    [Fact]
    public async Task Delete_AsksFirst_AndOnlyThenRemovesTheWorkout()
    {
        var kept = await Kept();
        var builder = await Builder(kept.Id);

        _answer = false;
        await builder.DeleteCommand.ExecuteAsync(null);

        (await _workouts.GetCustomWorkoutsAsync()).Should().ContainSingle();
        VerifyBack(Times.Never());

        _answer = true;
        await builder.DeleteCommand.ExecuteAsync(null);

        (await _workouts.GetCustomWorkoutsAsync()).Should().BeEmpty();
        _asked.Should().Be(2);
        VerifyBack(Times.Once());
    }

    [Fact]
    public async Task ANewWorkout_HasNothingToDelete()
    {
        var builder = await Builder();

        await builder.DeleteCommand.ExecuteAsync(null);

        _asked.Should().Be(0);
        VerifyBack(Times.Never());
    }

    // ---- Leaving ----------------------------------------------------------------------------

    [Fact]
    public async Task LeavingWithNothingChanged_AsksNothing()
    {
        var kept = await Kept();
        var builder = await Builder(kept.Id);

        await builder.CloseCommand.ExecuteAsync(null);

        _asked.Should().Be(0);
        VerifyBack(Times.Once());
    }

    [Fact]
    public async Task LeavingWithChangesNotKept_AsksFirst_AndStaysOnANo()
    {
        var builder = await Builder();
        Add(builder, "squat");

        _answer = false;
        await builder.CloseCommand.ExecuteAsync(null);

        _asked.Should().Be(1);
        VerifyBack(Times.Never());
        builder.Rows.Should().ContainSingle("staying keeps what was put together");

        _answer = true;
        await builder.CloseCommand.ExecuteAsync(null);

        VerifyBack(Times.Once());
        (await _workouts.GetCustomWorkoutsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task WithTheLibraryOpen_LeavingClosesTheLibraryFirst()
    {
        var builder = await Builder();
        builder.OpenPickerCommand.Execute(null);
        builder.IsPickerOpen.Should().BeTrue();

        await builder.CloseCommand.ExecuteAsync(null);

        builder.IsPickerOpen.Should().BeFalse();
        VerifyBack(Times.Never());
    }

    // ---- The pictures ---------------------------------------------------------------------------

    [Fact]
    public async Task TheBuilder_ShowsThePicturesTheModuleScreenHasKept()
    {
        var profile = await _profiles.GetUserProfileAsync();
        var look = ExercisePictureLook.Of(
            profile.GetWorkoutFigure(), profile.WorkoutSkinColor, profile.WorkoutHairColor,
            profile.WorkoutShirtColor, profile.WorkoutShortsColor, "#E9E7E1/168");
        await _pictures.SaveAsync(look, new Dictionary<string, byte[]> { ["squat"] = [0x89, 0x50, 0x4E, 0x47] });

        var builder = await Builder();
        Add(builder, "squat", "plank");

        Pick(builder, "squat").HasPicture.Should().BeTrue();
        Pick(builder, "plank").HasPicture.Should().BeFalse();
        builder.Rows[0].HasPicture.Should().BeTrue();
        File.Exists(builder.Rows[0].Picture).Should().BeTrue();
        builder.Rows[1].HasPicture.Should().BeFalse();
    }

    [Fact]
    public async Task PicturesKeptAfterTheBuilderOpened_AreThereWhenTheLibraryIsBroughtUp()
    {
        var builder = await Builder();
        Add(builder, "squat");
        Pick(builder, "squat").HasPicture.Should().BeFalse();

        // The module's screen was still drawing when the builder came up, and has kept one since.
        var profile = await _profiles.GetUserProfileAsync();
        var look = ExercisePictureLook.Of(
            profile.GetWorkoutFigure(), profile.WorkoutSkinColor, profile.WorkoutHairColor,
            profile.WorkoutShirtColor, profile.WorkoutShortsColor, "#E9E7E1/168");
        await _pictures.SaveAsync(look, new Dictionary<string, byte[]> { ["squat"] = [0x89, 0x50, 0x4E, 0x47] });

        builder.OpenPickerCommand.Execute(null);

        builder.IsPickerOpen.Should().BeTrue();
        Pick(builder, "squat").HasPicture.Should().BeTrue();
        builder.Rows[0].HasPicture.Should().BeTrue();
        Pick(builder, "plank").HasPicture.Should().BeFalse();
    }
}
