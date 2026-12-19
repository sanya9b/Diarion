using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Workouts;
using Diarion.ViewModels.Workouts;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The settings of the module (spec 22, D17): the figure, its four colours, the voice and the
/// signals, and the reminder on the training days of a plan (D8). Each choice is worn at once and
/// kept in the profile, which is real and in memory.
/// </summary>
public class WorkoutSettingsViewModelTests : IDisposable
{
    private static readonly WorkoutCatalog Catalog = WorkoutCatalogs.WithWarmup;

    private readonly CultureInfo? _previousCulture = AppResources.Culture;
    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly Mock<INavigationService> _navigation = new();
    private readonly Mock<INotificationService> _notifications = new();
    private readonly Mock<IWorkoutReminderService> _reminders = new();

    public WorkoutSettingsViewModelTests()
    {
        AppResources.Culture = new CultureInfo("uk");
        _navigation.Setup(n => n.NavigateBackAsync()).Returns(Task.CompletedTask);
        _notifications.Setup(n => n.RequestPermissionsAsync()).ReturnsAsync(true);
        _reminders.Setup(r => r.RefreshAsync()).Returns(Task.CompletedTask);
    }

    public void Dispose()
    {
        AppResources.Culture = _previousCulture;
        _db.Dispose();
    }

    /// <summary>The page as it comes up: over the diary, with a profile service of its own.</summary>
    private async Task<WorkoutSettingsViewModel> Settings()
    {
        var settings = new WorkoutSettingsViewModel(
            Catalog, new ProfileService(_db), _navigation.Object, _notifications.Object, _reminders.Object);
        await settings.LoadAsync();
        return settings;
    }

    /// <summary>What the diary holds, read by a service that has nothing in mind.</summary>
    private Task<UserProfile> Kept() => new ProfileService(_db).GetUserProfileAsync();

    private async Task Given(Action<UserProfile> change)
    {
        var profiles = new ProfileService(_db);
        var profile = await profiles.GetUserProfileAsync();
        change(profile);
        await profiles.SaveUserProfileAsync(profile);
    }

    private static FigureColorOption Of(IEnumerable<FigureColorOption> row, string? hex) =>
        row.Single(o => o.Hex == hex);

    private static string?[] Marked(IEnumerable<FigureColorOption> row) =>
        row.Where(o => o.IsSelected).Select(o => o.Hex).ToArray();

    [Fact]
    public async Task ADiaryWhereNothingWasChosen_ShowsTheFemaleFigure_InTheColoursItComesWith()
    {
        var settings = await Settings();

        settings.Figure.Should().Be(ExerciseFigure.Female);
        settings.IsFemale.Should().BeTrue();
        settings.IsMale.Should().BeFalse();
        settings.SkinColor.Should().BeNull();
        settings.HairColor.Should().BeNull();
        settings.ShirtColor.Should().BeNull();
        settings.ShortsColor.Should().BeNull();

        Marked(settings.SkinTones).Should().Equal(FigureAppearance.DefaultSkinTone);
        Marked(settings.HairColors).Should().Equal(new string?[] { null });
        Marked(settings.ShirtColors).Should().Equal(FigureAppearance.ClothingColors[0]);
        Marked(settings.ShortsColors).Should().Equal(FigureAppearance.ClothingColors[1]);
    }

    [Fact]
    public async Task TheRows_OfferSixTones_SixHairColoursAfterTheFiguresOwn_AndSixColoursForEachPieceOfClothing()
    {
        var settings = await Settings();

        settings.SkinTones.Select(o => o.Hex).Should().Equal(FigureAppearance.SkinTones);
        settings.HairColors.Select(o => o.Hex).Should().Equal(new string?[] { null }.Concat(FigureAppearance.HairColors));
        settings.HairColors[0].IsOwn.Should().BeTrue();
        settings.HairColors.Skip(1).Should().OnlyContain(o => !o.IsOwn);
        settings.ShirtColors.Select(o => o.Hex).Should().Equal(FigureAppearance.ClothingColors);
        settings.ShortsColors.Select(o => o.Hex).Should().Equal(FigureAppearance.ClothingColors);
    }

    [Fact]
    public async Task AManInTheProfile_SeesTheMaleFigure_UntilAFigureIsChosen()
    {
        await Given(p => p.Gender = GenderType.Male);

        var settings = await Settings();
        settings.Figure.Should().Be(ExerciseFigure.Male);
        settings.IsMale.Should().BeTrue();
        (await Kept()).WorkoutFigure.Should().BeNull("looking at the page chooses nothing");

        await settings.SelectFigureCommand.ExecuteAsync(ExerciseFigure.Female);

        settings.Figure.Should().Be(ExerciseFigure.Female);
        settings.IsFemale.Should().BeTrue();
        (await Kept()).WorkoutFigure.Should().Be(ExerciseFigure.Female);
        (await Settings()).Figure.Should().Be(ExerciseFigure.Female, "the choice outlives the page and outweighs the profile's sex");
    }

    [Fact]
    public async Task APressOnTheFigureAlreadyShown_ChoosesNothing()
    {
        var settings = await Settings();

        await settings.SelectFigureCommand.ExecuteAsync(ExerciseFigure.Female);

        (await Kept()).WorkoutFigure.Should().BeNull("the figure still follows the profile");
    }

    [Fact]
    public async Task ASkinTone_IsWornAtOnce_AndKept()
    {
        var settings = await Settings();
        var darkest = FigureAppearance.SkinTones[0];

        await settings.SelectColorCommand.ExecuteAsync(Of(settings.SkinTones, darkest));

        settings.SkinColor.Should().Be(darkest);
        Marked(settings.SkinTones).Should().Equal(darkest);
        (await Kept()).WorkoutSkinColor.Should().Be(darkest);
    }

    [Fact]
    public async Task TheToneTheFiguresComeWith_IsKeptAsNothingChosen()
    {
        var settings = await Settings();
        await settings.SelectColorCommand.ExecuteAsync(Of(settings.SkinTones, FigureAppearance.SkinTones[5]));

        await settings.SelectColorCommand.ExecuteAsync(Of(settings.SkinTones, FigureAppearance.DefaultSkinTone));

        settings.SkinColor.Should().BeNull();
        Marked(settings.SkinTones).Should().Equal(FigureAppearance.DefaultSkinTone);
        (await Kept()).WorkoutSkinColor.Should().BeNull("the pictures drawn for the figure as it comes stay good");
    }

    [Fact]
    public async Task AHairColour_IsKept_AndTheFiguresOwnTakesItBack()
    {
        var settings = await Settings();
        var red = FigureAppearance.HairColors[5];

        await settings.SelectColorCommand.ExecuteAsync(Of(settings.HairColors, red));

        settings.HairColor.Should().Be(red);
        Marked(settings.HairColors).Should().Equal(red);
        (await Kept()).WorkoutHairColor.Should().Be(red);

        await settings.SelectColorCommand.ExecuteAsync(settings.HairColors[0]);

        settings.HairColor.Should().BeNull();
        Marked(settings.HairColors).Should().Equal(new string?[] { null });
        (await Kept()).WorkoutHairColor.Should().BeNull();
    }

    [Fact]
    public async Task TheTShirtAndTheShorts_AreChosenApart()
    {
        var settings = await Settings();
        var coral = FigureAppearance.ClothingColors[3];
        var white = FigureAppearance.ClothingColors[2];

        await settings.SelectColorCommand.ExecuteAsync(Of(settings.ShirtColors, coral));

        settings.ShirtColor.Should().Be(coral);
        settings.ShortsColor.Should().BeNull("the shorts were not touched");
        Marked(settings.ShirtColors).Should().Equal(coral);
        Marked(settings.ShortsColors).Should().Equal(FigureAppearance.ClothingColors[1]);

        await settings.SelectColorCommand.ExecuteAsync(Of(settings.ShortsColors, white));

        settings.ShirtColor.Should().Be(coral);
        settings.ShortsColor.Should().Be(white);
        Marked(settings.ShortsColors).Should().Equal(white);

        var kept = await Kept();
        kept.WorkoutShirtColor.Should().Be(coral);
        kept.WorkoutShortsColor.Should().Be(white);
    }

    [Fact]
    public async Task TheColourAPieceOfClothingComesIn_IsNothingChosen_ButOnTheOtherPieceItIsAChoice()
    {
        var settings = await Settings();
        var shirtOwn = FigureAppearance.ClothingColors[0];
        var shortsOwn = FigureAppearance.ClothingColors[1];

        // Away and back: each piece returns to the colour it comes in.
        await settings.SelectColorCommand.ExecuteAsync(Of(settings.ShirtColors, FigureAppearance.ClothingColors[4]));
        await settings.SelectColorCommand.ExecuteAsync(Of(settings.ShirtColors, shirtOwn));
        await settings.SelectColorCommand.ExecuteAsync(Of(settings.ShortsColors, FigureAppearance.ClothingColors[5]));
        await settings.SelectColorCommand.ExecuteAsync(Of(settings.ShortsColors, shortsOwn));

        settings.ShirtColor.Should().BeNull();
        settings.ShortsColor.Should().BeNull();
        var kept = await Kept();
        kept.WorkoutShirtColor.Should().BeNull();
        kept.WorkoutShortsColor.Should().BeNull();

        // The colour of the shorts, put on the T-shirt, is a choice like any other.
        await settings.SelectColorCommand.ExecuteAsync(Of(settings.ShirtColors, shortsOwn));

        settings.ShirtColor.Should().Be(shortsOwn);
        Marked(settings.ShirtColors).Should().Equal(shortsOwn);
        (await Kept()).WorkoutShirtColor.Should().Be(shortsOwn);
    }

    [Fact]
    public async Task TheVoiceAndTheSignals_AreSwitchedApart_AndKept()
    {
        var settings = await Settings();
        settings.IsVoiceEnabled.Should().BeTrue();
        settings.IsSoundsEnabled.Should().BeTrue();

        await settings.ToggleVoiceCommand.ExecuteAsync(null);

        settings.IsVoiceEnabled.Should().BeFalse();
        settings.IsSoundsEnabled.Should().BeTrue();
        var kept = await Kept();
        kept.IsWorkoutVoiceEnabled.Should().BeFalse();
        kept.IsWorkoutSoundsEnabled.Should().BeTrue();

        await settings.ToggleSoundsCommand.ExecuteAsync(null);
        await settings.ToggleVoiceCommand.ExecuteAsync(null);

        settings.IsVoiceEnabled.Should().BeTrue();
        settings.IsSoundsEnabled.Should().BeFalse();
        kept = await Kept();
        kept.IsWorkoutVoiceEnabled.Should().BeTrue();
        kept.IsWorkoutSoundsEnabled.Should().BeFalse();
    }

    // ---- The reminder on the training days of a plan (D8) ---------------------------------------

    [Fact]
    public async Task TheReminder_IsOff_AndSetForSixInTheEvening_UntilItIsAskedFor()
    {
        var settings = await Settings();

        settings.IsReminderEnabled.Should().BeFalse();
        settings.ReminderTime.Should().Be(new TimeSpan(18, 0, 0));
        settings.ReminderNote.Should().Be("Раз на день, поки триває план.");
        _notifications.Verify(n => n.RequestPermissionsAsync(), Times.Never);
        _reminders.Verify(r => r.RefreshAsync(), Times.Never);
    }

    [Fact]
    public async Task TurnedOn_TheReminderAsksThePhone_IsKept_AndPlaced()
    {
        var settings = await Settings();

        await settings.ToggleReminderCommand.ExecuteAsync(null);

        settings.IsReminderEnabled.Should().BeTrue();
        (await Kept()).IsWorkoutReminderEnabled.Should().BeTrue();
        _notifications.Verify(n => n.RequestPermissionsAsync(), Times.Once);
        _reminders.Verify(r => r.RefreshAsync(), Times.Once);
    }

    [Fact]
    public async Task RefusedByThePhone_TheReminderStaysOff_AndThePageSaysWhy()
    {
        _notifications.Setup(n => n.RequestPermissionsAsync()).ReturnsAsync(false);
        var settings = await Settings();

        await settings.ToggleReminderCommand.ExecuteAsync(null);

        settings.IsReminderEnabled.Should().BeFalse();
        settings.ReminderNote.Should().Be("Сповіщення для Diarion вимкнено в налаштуваннях телефона.");
        (await Kept()).IsWorkoutReminderEnabled.Should().BeFalse();
        _reminders.Verify(r => r.RefreshAsync(), Times.Never);

        // Allowed in the phone's settings since: the next press turns it on, and the line says the usual.
        _notifications.Setup(n => n.RequestPermissionsAsync()).ReturnsAsync(true);
        await settings.ToggleReminderCommand.ExecuteAsync(null);

        settings.IsReminderEnabled.Should().BeTrue();
        settings.ReminderNote.Should().Be("Раз на день, поки триває план.");
    }

    [Fact]
    public async Task TurnedOff_TheReminderAsksNothingOfThePhone_AndIsTakenAway()
    {
        await Given(p => p.IsWorkoutReminderEnabled = true);
        var settings = await Settings();
        settings.IsReminderEnabled.Should().BeTrue();

        await settings.ToggleReminderCommand.ExecuteAsync(null);

        settings.IsReminderEnabled.Should().BeFalse();
        (await Kept()).IsWorkoutReminderEnabled.Should().BeFalse();
        _notifications.Verify(n => n.RequestPermissionsAsync(), Times.Never);
        _reminders.Verify(r => r.RefreshAsync(), Times.Once);
    }

    [Fact]
    public async Task AnotherTimeOfDay_IsKept_AndTheRemindersMoveToIt()
    {
        var settings = await Settings();

        settings.ReminderTime = new TimeSpan(7, 30, 0);
        await settings.CloseCommand.ExecuteAsync(null);

        (await Kept()).WorkoutReminderTime.Should().Be(new TimeSpan(7, 30, 0));
        (await Kept()).IsWorkoutReminderEnabled.Should().BeFalse("a time is not a wish to be reminded");
        _reminders.Verify(r => r.RefreshAsync(), Times.Once);
    }

    [Fact]
    public async Task WhatTheProfileHolds_IsShown_AndNotWrittenBack()
    {
        var profile = new UserProfile { IsWorkoutReminderEnabled = true, WorkoutReminderTime = new TimeSpan(7, 30, 0) };
        var profiles = new Mock<IProfileService>();
        profiles.Setup(p => p.GetUserProfileAsync()).ReturnsAsync(profile);
        var settings = new WorkoutSettingsViewModel(
            Catalog, profiles.Object, _navigation.Object, _notifications.Object, _reminders.Object);

        await settings.LoadAsync();

        // The page is seen again after another time was kept elsewhere: it takes that in as well.
        profile.WorkoutReminderTime = new TimeSpan(21, 15, 0);
        await settings.LoadAsync();
        await settings.CloseCommand.ExecuteAsync(null);

        settings.IsReminderEnabled.Should().BeTrue();
        settings.ReminderTime.Should().Be(new TimeSpan(21, 15, 0));
        profiles.Verify(p => p.SaveUserProfileAsync(It.IsAny<UserProfile>()), Times.Never);
        _reminders.Verify(r => r.RefreshAsync(), Times.Never);
    }

    [Fact]
    public async Task BeforeTheProfileIsRead_TheReminderIsNotSwitched_NorItsTimeKept()
    {
        var settings = new WorkoutSettingsViewModel(
            Catalog, new ProfileService(_db), _navigation.Object, _notifications.Object, _reminders.Object);

        await settings.ToggleReminderCommand.ExecuteAsync(null);
        settings.ReminderTime = new TimeSpan(7, 30, 0);
        await settings.CloseCommand.ExecuteAsync(null);

        var kept = await Kept();
        kept.IsWorkoutReminderEnabled.Should().BeFalse();
        kept.WorkoutReminderTime.Should().Be(new TimeSpan(18, 0, 0));
        _notifications.Verify(n => n.RequestPermissionsAsync(), Times.Never);
        _reminders.Verify(r => r.RefreshAsync(), Times.Never);
    }

    [Fact]
    public async Task WhatWasChosen_IsShownOnTheNextVisit()
    {
        var first = await Settings();
        await first.SelectFigureCommand.ExecuteAsync(ExerciseFigure.Male);
        await first.SelectColorCommand.ExecuteAsync(Of(first.SkinTones, FigureAppearance.SkinTones[1]));
        await first.SelectColorCommand.ExecuteAsync(Of(first.HairColors, FigureAppearance.HairColors[3]));
        await first.SelectColorCommand.ExecuteAsync(Of(first.ShirtColors, FigureAppearance.ClothingColors[4]));
        await first.SelectColorCommand.ExecuteAsync(Of(first.ShortsColors, FigureAppearance.ClothingColors[5]));
        await first.ToggleSoundsCommand.ExecuteAsync(null);

        var second = await Settings();

        second.Figure.Should().Be(ExerciseFigure.Male);
        second.SkinColor.Should().Be(FigureAppearance.SkinTones[1]);
        second.HairColor.Should().Be(FigureAppearance.HairColors[3]);
        second.ShirtColor.Should().Be(FigureAppearance.ClothingColors[4]);
        second.ShortsColor.Should().Be(FigureAppearance.ClothingColors[5]);
        second.IsVoiceEnabled.Should().BeTrue();
        second.IsSoundsEnabled.Should().BeFalse();
        Marked(second.SkinTones).Should().Equal(FigureAppearance.SkinTones[1]);
        Marked(second.HairColors).Should().Equal(FigureAppearance.HairColors[3]);
        Marked(second.ShirtColors).Should().Equal(FigureAppearance.ClothingColors[4]);
        Marked(second.ShortsColors).Should().Equal(FigureAppearance.ClothingColors[5]);
    }

    [Fact]
    public async Task AChoice_LeavesTheRestOfTheProfileAsItWas()
    {
        await Given(p =>
        {
            p.Gender = GenderType.Other;
            p.WorkoutHairColor = FigureAppearance.HairColors[2];
            p.IsWorkoutVoiceEnabled = false;
        });
        var settings = await Settings();

        await settings.SelectColorCommand.ExecuteAsync(Of(settings.ShortsColors, FigureAppearance.ClothingColors[3]));

        var kept = await Kept();
        kept.Gender.Should().Be(GenderType.Other);
        kept.WorkoutFigure.Should().BeNull();
        kept.WorkoutHairColor.Should().Be(FigureAppearance.HairColors[2]);
        kept.IsWorkoutVoiceEnabled.Should().BeFalse();
        kept.WorkoutShortsColor.Should().Be(FigureAppearance.ClothingColors[3]);
    }

    [Fact]
    public async Task AColourKeptInOtherLetters_MarksTheSameColourOfTheRow()
    {
        var coral = FigureAppearance.ClothingColors[3];
        await Given(p => p.WorkoutShirtColor = coral.ToLowerInvariant());

        var settings = await Settings();

        Marked(settings.ShirtColors).Should().Equal(coral);
    }

    [Fact]
    public async Task AColourThatIsInNoRow_IsWorn_AndMarksNothing()
    {
        await Given(p => p.WorkoutHairColor = "#123456");

        var settings = await Settings();

        settings.HairColor.Should().Be("#123456");
        Marked(settings.HairColors).Should().BeEmpty();
    }

    [Fact]
    public void TheFigureOnThePage_DoesTheFirstMoveOfTheWarmup()
    {
        var settings = new WorkoutSettingsViewModel(Catalog, new ProfileService(_db), _navigation.Object);

        settings.PreviewExerciseId.Should().Be(Catalog.WarmupExercises[0]);
        Catalog.LibraryExercises.Select(e => e.Id).Should().Contain(settings.PreviewExerciseId, "a move without a motion would stand still");
        settings.Title.Should().Be(AppResources.WorkoutSettingsTitle);
    }

    [Fact]
    public void WithoutAWarmup_TheFigureDoesTheFirstExerciseOfTheLibrary()
    {
        var catalog = WorkoutCatalogs.WithoutBlocks;

        var settings = new WorkoutSettingsViewModel(catalog, new ProfileService(_db), _navigation.Object);

        settings.PreviewExerciseId.Should().Be(catalog.LibraryExercises[0].Id);
    }

    [Fact]
    public async Task BeforeTheProfileIsRead_APressChangesNothing()
    {
        await Given(p => p.WorkoutShirtColor = FigureAppearance.ClothingColors[3]);
        var settings = new WorkoutSettingsViewModel(Catalog, new ProfileService(_db), _navigation.Object);

        settings.Figure.Should().BeNull("the page draws no figure it would have to swap");
        await settings.ToggleVoiceCommand.ExecuteAsync(null);
        await settings.SelectFigureCommand.ExecuteAsync(ExerciseFigure.Male);
        await settings.SelectColorCommand.ExecuteAsync(Of(settings.ShirtColors, FigureAppearance.ClothingColors[0]));

        var kept = await Kept();
        kept.IsWorkoutVoiceEnabled.Should().BeTrue();
        kept.WorkoutFigure.Should().BeNull();
        kept.WorkoutShirtColor.Should().Be(FigureAppearance.ClothingColors[3]);
    }

    [Fact]
    public async Task PressesOneRightAfterAnother_AreAllKept()
    {
        var settings = await Settings();

        // Nobody waits between the presses: each write reads the whole profile and puts it back.
        var presses = new[]
        {
            settings.SelectFigureCommand.ExecuteAsync(ExerciseFigure.Male),
            settings.SelectColorCommand.ExecuteAsync(Of(settings.SkinTones, FigureAppearance.SkinTones[0])),
            settings.SelectColorCommand.ExecuteAsync(Of(settings.HairColors, FigureAppearance.HairColors[4])),
            settings.SelectColorCommand.ExecuteAsync(Of(settings.ShirtColors, FigureAppearance.ClothingColors[5])),
            settings.SelectColorCommand.ExecuteAsync(Of(settings.ShortsColors, FigureAppearance.ClothingColors[2])),
            settings.ToggleVoiceCommand.ExecuteAsync(null),
            settings.ToggleSoundsCommand.ExecuteAsync(null)
        };
        await Task.WhenAll(presses);

        var kept = await Kept();
        kept.WorkoutFigure.Should().Be(ExerciseFigure.Male);
        kept.WorkoutSkinColor.Should().Be(FigureAppearance.SkinTones[0]);
        kept.WorkoutHairColor.Should().Be(FigureAppearance.HairColors[4]);
        kept.WorkoutShirtColor.Should().Be(FigureAppearance.ClothingColors[5]);
        kept.WorkoutShortsColor.Should().Be(FigureAppearance.ClothingColors[2]);
        kept.IsWorkoutVoiceEnabled.Should().BeFalse();
        kept.IsWorkoutSoundsEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task Close_WaitsForAChoiceMadeAMomentBefore()
    {
        // The screen underneath reads the look as soon as it is seen again.
        var profile = new UserProfile();
        var saved = new TaskCompletionSource();
        var profiles = new Mock<IProfileService>();
        profiles.Setup(p => p.GetUserProfileAsync()).ReturnsAsync(profile);
        profiles.Setup(p => p.SaveUserProfileAsync(profile)).Returns(saved.Task);
        var settings = new WorkoutSettingsViewModel(Catalog, profiles.Object, _navigation.Object);
        await settings.LoadAsync();

        var press = settings.SelectColorCommand.ExecuteAsync(Of(settings.SkinTones, FigureAppearance.SkinTones[0]));
        var close = settings.CloseCommand.ExecuteAsync(null);

        _navigation.Verify(n => n.NavigateBackAsync(), Times.Never);

        saved.SetResult();
        await press;
        await close;

        profile.WorkoutSkinColor.Should().Be(FigureAppearance.SkinTones[0]);
        _navigation.Verify(n => n.NavigateBackAsync(), Times.Once);
    }

    [Fact]
    public async Task Close_GoesBack()
    {
        var settings = await Settings();

        await settings.CloseCommand.ExecuteAsync(null);

        _navigation.Verify(n => n.NavigateBackAsync(), Times.Once);
    }
}
