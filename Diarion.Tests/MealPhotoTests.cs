using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Models;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Photos;
using Diarion.Services.Store;
using Diarion.ViewModels;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>What the person answers to "take a photo or choose one from the gallery", as a test says.</summary>
internal static class PhotoQuestion
{
    /// <summary>A dialog service whose sheet is answered with <paramref name="answer"/> (null: backed out).</summary>
    public static Mock<IDialogService> Answered(Func<string?> answer)
    {
        var dialogs = new Mock<IDialogService>();
        dialogs
            .Setup(d => d.ShowActionSheetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string[]>()))
            .ReturnsAsync(() => answer());
        dialogs
            .Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(true);
        return dialogs;
    }

    public static Mock<IDialogService> Camera() => Answered(() => AppResources.PhotosSourceCamera);

    public static Mock<IDialogService> Gallery() => Answered(() => AppResources.PhotosSourceGallery);

    public static void WasAskedOnce(this Mock<IDialogService> dialogs, string title)
        => dialogs.Verify(d => d.ShowActionSheetAsync(
            title,
            AppResources.CancelButtonLabel,
            It.Is<string[]>(options => options.SequenceEqual(new[] { AppResources.PhotosSourceCamera, AppResources.PhotosSourceGallery }))), Times.Once);

    public static void WasNotAsked(this Mock<IDialogService> dialogs)
        => dialogs.Verify(d => d.ShowActionSheetAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string[]>()), Times.Never);

    /// <summary>Another picture than <see cref="PhotoServiceTests.Picture"/>: kept as it is, with nothing to strip.</summary>
    public static PreparedPhoto AnotherPicture() => new(PhotoFixtures.Bare, PhotoFixtures.Bare);
}

/// <summary>One picture from the camera or the gallery, as the person says (spec 24, step F).</summary>
public class PhotoOriginTests
{
    private readonly FakePhotoSource _source = new();

    [Fact]
    public async Task With_a_camera_the_person_is_asked_and_the_camera_takes_the_picture()
    {
        var dialogs = PhotoQuestion.Camera();

        var got = await PhotoOrigin.OneAsync(_source, dialogs.Object, "Title");

        got.Picture.Should().NotBeNull();
        got.Problem.Should().BeEmpty();
        _source.Taken.Should().Be(1);
        _source.Asked.Should().BeEmpty();
        dialogs.WasAskedOnce("Title");
    }

    [Fact]
    public async Task The_gallery_gives_one_picture_when_the_person_says_so()
    {
        _source.Answer = _ => FakePhotoSource.Pictures(2);

        var got = await PhotoOrigin.OneAsync(_source, PhotoQuestion.Gallery().Object, "Title");

        got.Picture.Should().NotBeNull("the first of what a window without a limit handed over");
        _source.Asked.Should().Equal(1);
        _source.Taken.Should().Be(0);
    }

    [Fact]
    public async Task Backing_out_of_the_question_opens_nothing()
    {
        var got = await PhotoOrigin.OneAsync(_source, PhotoQuestion.Answered(() => null).Object, "Title");

        got.Picture.Should().BeNull();
        got.Problem.Should().BeEmpty();
        _source.Taken.Should().Be(0);
        _source.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task Without_a_camera_nobody_is_asked_and_the_gallery_opens_at_once()
    {
        _source.HasCamera = false;
        var dialogs = PhotoQuestion.Camera();

        var got = await PhotoOrigin.OneAsync(_source, dialogs.Object, "Title");

        got.Picture.Should().NotBeNull();
        _source.Asked.Should().Equal(1);
        _source.Taken.Should().Be(0);
        dialogs.WasNotAsked();
    }

    [Fact]
    public async Task What_went_wrong_comes_back_as_words_and_never_as_an_exception()
    {
        _source.Shot = () => throw new InvalidOperationException("no camera today");
        (await PhotoOrigin.OneAsync(_source, PhotoQuestion.Camera().Object, "Title"))
            .Should().Be(new PhotoOriginResult(null, AppResources.PhotosCameraFailed));

        _source.Answer = _ => throw new InvalidOperationException("no gallery today");
        (await PhotoOrigin.OneAsync(_source, PhotoQuestion.Gallery().Object, "Title"))
            .Should().Be(new PhotoOriginResult(null, AppResources.PhotosPickFailed));

        _source.Shot = () => Task.FromResult(PhotoPickResult.Nothing with { CameraRefused = true });
        (await PhotoOrigin.OneAsync(_source, PhotoQuestion.Camera().Object, "Title"))
            .Should().Be(new PhotoOriginResult(null, AppResources.PhotosCameraRefused));

        _source.Shot = () => Task.FromResult(FakePhotoSource.Pictures(0, failed: 1));
        (await PhotoOrigin.OneAsync(_source, PhotoQuestion.Camera().Object, "Title"))
            .Should().Be(new PhotoOriginResult(null, AppResources.PhotosAddFailedOne));

        _source.Shot = () => Task.FromResult(PhotoPickResult.Nothing);
        (await PhotoOrigin.OneAsync(_source, PhotoQuestion.Camera().Object, "Title"))
            .Should().Be(new PhotoOriginResult(null), "backing out of the camera is not a fault");
    }
}

/// <summary>The photos of a day's meals in the food block (spec 24, step F).</summary>
public class MealPhotosViewModelTests : IDisposable
{
    private static readonly DateTime Day = new(2026, 12, 20);

    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly PhotoService _photos;
    private readonly FakePhotoSource _source = new();
    private readonly Mock<INavigationService> _navigation = new();
    private readonly List<(DateTime Day, DayMeal Meal)> _told = [];
    private Mock<IDialogService> _dialogs = PhotoQuestion.Camera();

    public MealPhotosViewModelTests() => _photos = new PhotoService(_db);

    public void Dispose() => _db.Dispose();

    private MealPhotosViewModel Meals(IPhotoService? photos = null, IAccessGuard? access = null)
        => new(photos ?? _photos, _source, _navigation.Object, _dialogs.Object, access)
        {
            WhenPhotographed = (day, meal) =>
            {
                _told.Add((day, meal));
                return Task.CompletedTask;
            },
        };

    private async Task<Photo> Kept(DateTime day, DayMeal meal)
        => (await _photos.AddAsync(PhotoOwner.Meal(day, meal), PhotoServiceTests.Picture())).Photo!;

    [Fact]
    public async Task Each_meal_shows_its_own_photo_and_the_others_a_camera()
    {
        await Kept(Day, DayMeal.Lunch);
        await Kept(Day.AddDays(1), DayMeal.Breakfast);
        var meals = Meals();

        await meals.LoadAsync(Day);

        meals.Slots.Select(slot => slot.Meal).Should().Equal(
            DayMeal.Breakfast, DayMeal.SecondBreakfast, DayMeal.Lunch, DayMeal.Snack, DayMeal.Dinner);
        meals.Lunch.HasPhoto.Should().BeTrue();
        meals.Lunch.ShowsCamera.Should().BeFalse();
        meals.Lunch.Thumbnail.Should().NotBeEmpty();
        meals.Lunch.Description.Should().Be(AppResources.MealPhotoOpen);
        meals.Slots.Where(slot => slot != meals.Lunch).Should().OnlyContain(slot => !slot.HasPhoto && slot.ShowsCamera);
        meals.Breakfast.Description.Should().Be(AppResources.PhotosAdd);
        meals.HasMessage.Should().BeFalse();
    }

    [Fact]
    public async Task Another_day_has_its_own_meals()
    {
        await Kept(Day, DayMeal.Lunch);
        await Kept(Day.AddDays(1), DayMeal.Breakfast);
        var meals = Meals();
        await meals.LoadAsync(Day);

        await meals.LoadAsync(Day.AddDays(1));

        meals.Lunch.HasPhoto.Should().BeFalse();
        meals.Breakfast.HasPhoto.Should().BeTrue();
    }

    [Fact]
    public async Task A_tap_on_the_camera_asks_takes_a_photo_keeps_it_at_once_and_tells_the_day()
    {
        var meals = Meals();
        await meals.LoadAsync(Day);

        await meals.Breakfast.TapCommand.ExecuteAsync(null);

        _dialogs.WasAskedOnce(AppResources.PhotosAdd);
        _source.Taken.Should().Be(1);
        _source.Asked.Should().BeEmpty("the camera, as the person said");
        var kept = await _photos.GetAsync(PhotoOwner.Meal(Day, DayMeal.Breakfast));
        kept.Should().ContainSingle();
        kept[0].Owner.Should().Be("meal:20261220-breakfast");
        meals.Breakfast.HasPhoto.Should().BeTrue();
        meals.Breakfast.IsBusy.Should().BeFalse();
        meals.Slots.Count(slot => slot.HasPhoto).Should().Be(1);
        meals.HasMessage.Should().BeFalse();
        _told.Should().Equal((Day, DayMeal.Breakfast));
    }

    [Fact]
    public async Task A_photo_chosen_from_the_gallery_is_the_meals_photo_just_the_same()
    {
        _dialogs = PhotoQuestion.Gallery();
        var meals = Meals();
        await meals.LoadAsync(Day);

        await meals.Dinner.TapCommand.ExecuteAsync(null);

        _source.Asked.Should().Equal(1);
        _source.Taken.Should().Be(0);
        (await _photos.GetAsync(PhotoOwner.Meal(Day, DayMeal.Dinner))).Should().ContainSingle();
        meals.Dinner.HasPhoto.Should().BeTrue();
        _told.Should().Equal((Day, DayMeal.Dinner));
    }

    [Fact]
    public async Task On_a_device_without_a_camera_the_gallery_opens_at_once()
    {
        _source.HasCamera = false;
        var meals = Meals();
        await meals.LoadAsync(Day);

        await meals.Lunch.TapCommand.ExecuteAsync(null);

        _dialogs.WasNotAsked();
        _source.Asked.Should().Equal(1);
        meals.Lunch.HasPhoto.Should().BeTrue();
    }

    [Fact]
    public async Task Backing_out_of_the_question_or_of_the_camera_changes_nothing()
    {
        var answer = (string?)null;
        _dialogs = PhotoQuestion.Answered(() => answer);
        _source.Shot = () => Task.FromResult(PhotoPickResult.Nothing);
        var meals = Meals();
        await meals.LoadAsync(Day);

        await meals.Dinner.TapCommand.ExecuteAsync(null);
        _source.Taken.Should().Be(0, "the person backed out of the question");

        answer = AppResources.PhotosSourceCamera;
        await meals.Dinner.TapCommand.ExecuteAsync(null);
        _source.Taken.Should().Be(1);

        meals.Dinner.HasPhoto.Should().BeFalse();
        meals.Dinner.ShowsCamera.Should().BeTrue();
        meals.HasMessage.Should().BeFalse();
        _told.Should().BeEmpty();
        (await _photos.GetAsync(PhotoOwner.Meal(Day, DayMeal.Dinner))).Should().BeEmpty();
    }

    [Fact]
    public async Task A_picture_that_could_not_be_read_is_said_and_the_next_good_one_clears_it()
    {
        _source.Shot = () => Task.FromResult(FakePhotoSource.Pictures(0, failed: 1));
        var meals = Meals();
        await meals.LoadAsync(Day);

        await meals.Snack.TapCommand.ExecuteAsync(null);

        meals.Message.Should().Be(AppResources.PhotosAddFailedOne);
        meals.Snack.HasPhoto.Should().BeFalse();
        _told.Should().BeEmpty();

        _source.Shot = () => Task.FromResult(FakePhotoSource.Pictures(1));
        await meals.Snack.TapCommand.ExecuteAsync(null);

        meals.HasMessage.Should().BeFalse();
        meals.Snack.HasPhoto.Should().BeTrue();
    }

    [Fact]
    public async Task What_the_camera_gave_and_the_diary_will_not_keep_is_said()
    {
        _source.Shot = () => Task.FromResult(new PhotoPickResult(
            new List<PreparedPhoto> { new([1, 2, 3], [4, 5, 6]) }, 0));
        var meals = Meals();
        await meals.LoadAsync(Day);

        await meals.Lunch.TapCommand.ExecuteAsync(null);

        meals.Message.Should().Be(AppResources.PhotosAddFailedOne);
        meals.Lunch.HasPhoto.Should().BeFalse();
        _told.Should().BeEmpty("a meal with no photo kept was not photographed");
    }

    [Fact]
    public async Task A_refused_camera_is_said_with_the_way_back()
    {
        _source.Shot = () => Task.FromResult(PhotoPickResult.Nothing with { CameraRefused = true });
        var meals = Meals();
        await meals.LoadAsync(Day);

        await meals.Lunch.TapCommand.ExecuteAsync(null);

        meals.Message.Should().Be(AppResources.PhotosCameraRefused);
        meals.Lunch.ShowsCamera.Should().BeTrue();
        _told.Should().BeEmpty();
    }

    [Fact]
    public async Task A_camera_that_did_not_open_is_said_and_the_button_comes_back()
    {
        _source.Shot = () => throw new InvalidOperationException("no camera today");
        var meals = Meals();
        await meals.LoadAsync(Day);

        await meals.Invoking(m => m.Lunch.TapCommand.ExecuteAsync(null)).Should().NotThrowAsync();

        meals.Message.Should().Be(AppResources.PhotosCameraFailed);
        meals.Lunch.IsBusy.Should().BeFalse();
        meals.Lunch.ShowsCamera.Should().BeTrue();
    }

    [Fact]
    public async Task In_a_diary_that_takes_no_changes_nothing_is_asked_or_opened_and_the_paywall_is_asked_for()
    {
        var readOnly = new AccessGuard(new FixedEntitlementService(AccessState.ReadOnly));
        var meals = Meals(new PhotoService(_db, readOnly), readOnly);
        await meals.LoadAsync(Day);

        var paywalls = 0;
        var listener = new object();
        WeakReferenceMessenger.Default.Register<PaywallRequestedMessage>(listener, (_, _) => paywalls++);
        try
        {
            await meals.Breakfast.TapCommand.ExecuteAsync(null);
        }
        finally
        {
            WeakReferenceMessenger.Default.Unregister<PaywallRequestedMessage>(listener);
        }

        paywalls.Should().Be(1);
        _dialogs.WasNotAsked();
        _source.Taken.Should().Be(0);
        _told.Should().BeEmpty();
    }

    [Fact]
    public async Task A_tap_on_a_meals_photo_opens_it_on_the_whole_screen()
    {
        var photo = await Kept(Day, DayMeal.Dinner);
        var meals = Meals();
        await meals.LoadAsync(Day);

        await meals.Dinner.TapCommand.ExecuteAsync(null);

        _dialogs.WasNotAsked();
        _source.Taken.Should().Be(0, "a meal has one photo: the one there is shown");
        _navigation.Verify(n => n.NavigateToAsync(
            PhotoRoutes.Viewer,
            It.Is<IDictionary<string, object>>(p => (string)p[PhotoRoutes.PhotoIdParameter] == photo.Id.ToString("N"))), Times.Once);
    }

    [Fact]
    public async Task A_photo_deleted_on_the_whole_screen_gives_the_camera_back()
    {
        var photo = await Kept(Day, DayMeal.Dinner);
        var meals = Meals();
        await meals.LoadAsync(Day);

        await _photos.DeleteAsync(photo.Id);
        WeakReferenceMessenger.Default.Send(new PhotosChangedMessage(photo.Owner));

        await PhotoTestWait.Until(() => !meals.Dinner.HasPhoto, "the meal's photo is gone");
        meals.Dinner.ShowsCamera.Should().BeTrue();
    }

    [Fact]
    public async Task A_photo_replaced_on_the_whole_screen_shows_its_new_picture()
    {
        var photo = await Kept(Day, DayMeal.Dinner);
        var meals = Meals();
        await meals.LoadAsync(Day);
        var before = meals.Dinner.Thumbnail;

        await _photos.ReplaceAsync(photo.Id, PhotoQuestion.AnotherPicture());
        WeakReferenceMessenger.Default.Send(new PhotosChangedMessage(photo.Owner));

        await PhotoTestWait.Until(() => !ReferenceEquals(meals.Dinner.Thumbnail, before), "the same photo, another picture");
        meals.Dinner.Thumbnail.Should().Equal(PhotoFixtures.Bare);
        meals.Dinner.HasPhoto.Should().BeTrue();
    }

    [Fact]
    public async Task A_day_read_again_with_the_same_photos_touches_nothing()
    {
        await Kept(Day, DayMeal.Dinner);
        var meals = Meals();
        await meals.LoadAsync(Day);
        var before = meals.Dinner.Thumbnail;

        await meals.LoadAsync(Day);

        meals.Dinner.Thumbnail.Should().BeSameAs(before, "a picture set again blinks");
    }

    [Fact]
    public async Task A_change_in_somebody_elses_photos_is_not_read()
    {
        var photos = new Mock<IPhotoService>();
        photos.Setup(p => p.GetManyAsync(It.IsAny<IReadOnlyCollection<PhotoOwner>>()))
            .ReturnsAsync(new Dictionary<string, IReadOnlyList<Photo>>());
        var meals = Meals(photos.Object);
        await meals.LoadAsync(Day);

        WeakReferenceMessenger.Default.Send(new PhotosChangedMessage(PhotoOwner.Day(Day).ToString()));
        WeakReferenceMessenger.Default.Send(new PhotosChangedMessage(PhotoOwner.Meal(Day.AddDays(1), DayMeal.Lunch).ToString()));
        await Task.Delay(50);

        photos.Verify(p => p.GetManyAsync(It.IsAny<IReadOnlyCollection<PhotoOwner>>()), Times.Once);
    }

    [Fact]
    public async Task One_photo_at_a_time()
    {
        var camera = new TaskCompletionSource<PhotoPickResult>();
        _source.Shot = () => camera.Task;
        var meals = Meals();
        await meals.LoadAsync(Day);

        var first = meals.Breakfast.TapCommand.ExecuteAsync(null);
        meals.Breakfast.IsBusy.Should().BeTrue();
        meals.Breakfast.ShowsCamera.Should().BeFalse("the wheel turns in its place");

        await meals.Lunch.TapCommand.ExecuteAsync(null);
        _source.Taken.Should().Be(1);

        camera.SetResult(FakePhotoSource.Pictures(1));
        await first;

        meals.Breakfast.HasPhoto.Should().BeTrue();
        meals.Lunch.HasPhoto.Should().BeFalse();
        meals.Breakfast.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task A_photo_taken_while_the_screen_moved_to_another_day_is_kept_for_its_own_day()
    {
        var camera = new TaskCompletionSource<PhotoPickResult>();
        _source.Shot = () => camera.Task;
        var meals = Meals();
        await meals.LoadAsync(Day);

        var tap = meals.Lunch.TapCommand.ExecuteAsync(null);
        await meals.LoadAsync(Day.AddDays(1));
        camera.SetResult(FakePhotoSource.Pictures(1));
        await tap;

        (await _photos.GetAsync(PhotoOwner.Meal(Day, DayMeal.Lunch))).Should().ContainSingle();
        (await _photos.GetAsync(PhotoOwner.Meal(Day.AddDays(1), DayMeal.Lunch))).Should().BeEmpty();
        meals.Lunch.HasPhoto.Should().BeFalse("the day on the screen is another one");
        _told.Should().Equal((Day, DayMeal.Lunch));
    }

    [Fact]
    public async Task With_the_food_block_off_nothing_is_read_and_a_tap_does_nothing()
    {
        var photos = new Mock<IPhotoService>();
        var meals = Meals(photos.Object);

        await meals.LoadAsync(Day, shown: false);
        await meals.Breakfast.TapCommand.ExecuteAsync(null);

        photos.Verify(p => p.GetManyAsync(It.IsAny<IReadOnlyCollection<PhotoOwner>>()), Times.Never);
        _dialogs.WasNotAsked();
        _source.Taken.Should().Be(0);
    }

    [Fact]
    public async Task The_last_day_asked_for_wins()
    {
        var slow = new TaskCompletionSource<IReadOnlyDictionary<string, IReadOnlyList<Photo>>>();
        var first = PhotoOwner.Meal(Day, DayMeal.Lunch).ToString();
        var photos = new Mock<IPhotoService>();
        photos.Setup(p => p.GetManyAsync(It.Is<IReadOnlyCollection<PhotoOwner>>(o => o.Any(owner => owner.ToString() == first))))
            .Returns(slow.Task);
        photos.Setup(p => p.GetManyAsync(It.Is<IReadOnlyCollection<PhotoOwner>>(o => o.All(owner => owner.ToString() != first))))
            .ReturnsAsync(new Dictionary<string, IReadOnlyList<Photo>>());
        var meals = Meals(photos.Object);

        var early = meals.LoadAsync(Day);
        await meals.LoadAsync(Day.AddDays(1));
        slow.SetResult(new Dictionary<string, IReadOnlyList<Photo>>
        {
            [first] = new List<Photo> { new() { Owner = first, Thumbnail = [1] } },
        });
        await early;

        meals.Lunch.HasPhoto.Should().BeFalse("the day read late is not the day on the screen");
    }

    [Fact]
    public async Task Photos_that_cannot_be_read_leave_the_cameras_and_fail_nothing()
    {
        var photos = new Mock<IPhotoService>();
        photos.Setup(p => p.GetManyAsync(It.IsAny<IReadOnlyCollection<PhotoOwner>>()))
            .ThrowsAsync(new InvalidOperationException("no photos today"));
        var meals = Meals(photos.Object);

        await meals.Invoking(m => m.LoadAsync(Day)).Should().NotThrowAsync();

        meals.Slots.Should().OnlyContain(slot => slot.ShowsCamera);
    }
}

/// <summary>Another picture in a photo's place: in the database, on the whole screen, in a row (spec 24, step F).</summary>
public class PhotoReplaceTests : IDisposable
{
    private static readonly DateTime Day = new(2026, 12, 20);
    private static readonly PhotoOwner Owner = PhotoOwner.Day(Day);

    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly PhotoService _photos;
    private readonly FakePhotoSource _source = new() { Shot = () => Task.FromResult(Another()) };
    private readonly Mock<INavigationService> _navigation = new();
    private Mock<IDialogService> _dialogs = PhotoQuestion.Camera();

    public PhotoReplaceTests() => _photos = new PhotoService(_db);

    public void Dispose() => _db.Dispose();

    private static PhotoPickResult Another() => new(new List<PreparedPhoto> { PhotoQuestion.AnotherPicture() }, 0);

    private async Task<Photo> Kept(PhotoOwner? owner = null)
        => (await _photos.AddAsync(owner ?? Owner, PhotoServiceTests.Picture())).Photo!;

    private PhotoViewerViewModel Viewer(IPhotoService? photos = null, IAccessGuard? access = null)
        => new(photos ?? _photos, _navigation.Object, _dialogs.Object, _source, access);

    [Fact]
    public async Task The_photo_keeps_its_id_its_owner_and_its_place_and_shows_the_new_picture()
    {
        var first = await Kept();
        var second = await Kept();
        var third = await Kept();

        var outcome = await _photos.ReplaceAsync(second.Id, PhotoQuestion.AnotherPicture());

        outcome.Should().Be(PhotoReplaceOutcome.Replaced);
        var rows = await _photos.GetAsync(Owner);
        rows.Select(row => row.Id).Should().Equal(first.Id, second.Id, third.Id);
        rows[1].Thumbnail.Should().Equal(PhotoFixtures.Bare);
        (rows[1].Width, rows[1].Height).Should().Be((PhotoFixtures.Width, PhotoFixtures.Height), "the new picture does not lie on its side");
        rows[0].Thumbnail.Should().Equal(first.Thumbnail);
        (await _photos.GetImageAsync(second.Id)).Should().Equal(PhotoFixtures.Bare);
        (await _photos.GetImageAsync(first.Id)).Should().Equal(PhotoFixtures.BaselineClean);
        _db.GetCollection<PhotoFile>(DatabaseConstants.PhotoFilesCollection).Count().Should().Be(3, "the old picture is not left behind");
    }

    [Fact]
    public async Task The_new_picture_is_cleaned_as_an_added_one_is()
    {
        var photo = await Kept(PhotoOwner.Meal(Day, DayMeal.Lunch));
        await _photos.ReplaceAsync(photo.Id, PhotoQuestion.AnotherPicture());

        (await _photos.ReplaceAsync(photo.Id, PhotoServiceTests.Picture())).Should().Be(PhotoReplaceOutcome.Replaced);

        (await _photos.GetImageAsync(photo.Id)).Should().Equal(PhotoFixtures.BaselineClean, "no place, no camera, no time");
        (await _photos.GetAsync(PhotoOwner.Meal(Day, DayMeal.Lunch))).Should().ContainSingle("a meal still has one photo");
    }

    [Fact]
    public async Task What_is_not_a_picture_replaces_nothing_and_a_photo_that_is_gone_is_said_to_be_gone()
    {
        var photo = await Kept();

        (await _photos.ReplaceAsync(photo.Id, new PreparedPhoto([1, 2, 3], [4, 5, 6]))).Should().Be(PhotoReplaceOutcome.NotAPicture);
        (await _photos.GetImageAsync(photo.Id)).Should().Equal(PhotoFixtures.BaselineClean, "the old picture stays");

        (await _photos.ReplaceAsync(Guid.NewGuid(), PhotoQuestion.AnotherPicture())).Should().Be(PhotoReplaceOutcome.Gone);
        _db.GetCollection<PhotoFile>(DatabaseConstants.PhotoFilesCollection).Count().Should().Be(1, "no picture without its row");
    }

    [Fact]
    public async Task On_the_whole_screen_another_picture_is_asked_for_kept_and_shown_and_the_screen_stays()
    {
        var photo = await Kept();
        var viewer = Viewer();
        await viewer.LoadAsync(photo.Id.ToString("N"));
        viewer.CanReplace.Should().BeTrue();

        var announced = new List<string>();
        var listener = new object();
        WeakReferenceMessenger.Default.Register<PhotosChangedMessage>(listener, (_, message) => announced.Add(message.Owner));
        try
        {
            await viewer.ReplaceCommand.ExecuteAsync(null);
        }
        finally
        {
            WeakReferenceMessenger.Default.Unregister<PhotosChangedMessage>(listener);
        }

        _dialogs.WasAskedOnce(AppResources.PhotoViewerReplace);
        _source.Taken.Should().Be(1);
        viewer.Image.Should().Equal(PhotoFixtures.Bare);
        viewer.HasMessage.Should().BeFalse();
        viewer.IsBusy.Should().BeFalse();
        announced.Should().Equal(Owner.ToString());
        (await _photos.GetAsync(Owner)).Should().ContainSingle().Which.Id.Should().Be(photo.Id);
        _navigation.Verify(n => n.NavigateBackAsync(), Times.Never);
    }

    [Fact]
    public async Task The_new_picture_can_come_from_the_gallery()
    {
        _dialogs = PhotoQuestion.Gallery();
        _source.Answer = _ => Another();
        var photo = await Kept();
        var viewer = Viewer();
        await viewer.LoadAsync(photo.Id.ToString("N"));

        await viewer.ReplaceCommand.ExecuteAsync(null);

        _source.Asked.Should().Equal(1);
        _source.Taken.Should().Be(0);
        viewer.Image.Should().Equal(PhotoFixtures.Bare);
    }

    [Fact]
    public async Task Backing_out_keeps_the_picture_and_a_fault_is_said()
    {
        var answer = (string?)null;
        _dialogs = PhotoQuestion.Answered(() => answer);
        var photo = await Kept();
        var viewer = Viewer();
        await viewer.LoadAsync(photo.Id.ToString("N"));

        await viewer.ReplaceCommand.ExecuteAsync(null);
        viewer.Image.Should().Equal(PhotoFixtures.BaselineClean);
        viewer.HasMessage.Should().BeFalse();

        answer = AppResources.PhotosSourceCamera;
        _source.Shot = () => Task.FromResult(FakePhotoSource.Pictures(0, failed: 1));
        await viewer.ReplaceCommand.ExecuteAsync(null);
        viewer.Image.Should().Equal(PhotoFixtures.BaselineClean);
        viewer.Message.Should().Be(AppResources.PhotosAddFailedOne);

        _source.Shot = () => Task.FromResult(new PhotoPickResult(new List<PreparedPhoto> { new([1, 2, 3], [4, 5, 6]) }, 0));
        await viewer.ReplaceCommand.ExecuteAsync(null);
        viewer.Image.Should().Equal(PhotoFixtures.BaselineClean, "what the diary will not keep replaces nothing");
        viewer.Message.Should().Be(AppResources.PhotosAddFailedOne);

        _source.Shot = () => Task.FromResult(Another());
        await viewer.ReplaceCommand.ExecuteAsync(null);
        viewer.Image.Should().Equal(PhotoFixtures.Bare);
        viewer.HasMessage.Should().BeFalse("a picture kept clears what was said");
    }

    [Fact]
    public async Task In_a_diary_that_takes_no_changes_nothing_is_asked_and_the_paywall_is_asked_for()
    {
        var photo = await Kept();
        var readOnly = new AccessGuard(new FixedEntitlementService(AccessState.ReadOnly));
        var viewer = Viewer(new PhotoService(_db, readOnly), readOnly);
        await viewer.LoadAsync(photo.Id.ToString("N"));

        var paywalls = 0;
        var listener = new object();
        WeakReferenceMessenger.Default.Register<PaywallRequestedMessage>(listener, (_, _) => paywalls++);
        try
        {
            await viewer.ReplaceCommand.ExecuteAsync(null);
        }
        finally
        {
            WeakReferenceMessenger.Default.Unregister<PaywallRequestedMessage>(listener);
        }

        paywalls.Should().Be(1);
        _dialogs.WasNotAsked();
        viewer.Image.Should().Equal(PhotoFixtures.BaselineClean);
    }

    [Fact]
    public async Task A_photo_deleted_meanwhile_is_shown_as_missing()
    {
        var photo = await Kept();
        var viewer = Viewer();
        await viewer.LoadAsync(photo.Id.ToString("N"));
        await _photos.DeleteAsync(photo.Id);

        await viewer.ReplaceCommand.ExecuteAsync(null);

        viewer.IsMissing.Should().BeTrue();
        viewer.HasImage.Should().BeFalse();
        viewer.CanReplace.Should().BeFalse();
        (await _photos.GetAsync(Owner)).Should().BeEmpty("a picture is not kept for a photo that is gone");
    }

    [Fact]
    public async Task Without_a_photo_or_without_a_source_there_is_nothing_to_replace()
    {
        var missing = Viewer();
        await missing.LoadAsync(Guid.NewGuid().ToString("N"));
        missing.CanReplace.Should().BeFalse();
        await missing.ReplaceCommand.ExecuteAsync(null);
        _dialogs.WasNotAsked();

        var photo = await Kept();
        var bare = new PhotoViewerViewModel(_photos, _navigation.Object, _dialogs.Object);
        await bare.LoadAsync(photo.Id.ToString("N"));
        bare.CanReplace.Should().BeFalse("a screen built without a source of pictures only shows and deletes");
        await bare.ReplaceCommand.ExecuteAsync(null);
        _dialogs.WasNotAsked();
    }

    [Fact]
    public async Task A_row_shows_the_new_picture_of_a_photo_replaced_elsewhere()
    {
        var photo = await Kept();
        var strip = new PhotoStripViewModel(_photos, _source, _navigation.Object, _dialogs.Object);
        await strip.LoadAsync(Owner);
        strip.Photos.Single().Thumbnail.Should().Equal(PhotoFixtures.ProgressiveClean);

        await _photos.ReplaceAsync(photo.Id, PhotoQuestion.AnotherPicture());
        WeakReferenceMessenger.Default.Send(new PhotosChangedMessage(Owner.ToString()));

        await PhotoTestWait.Until(() => strip.Photos.Single().Thumbnail.SequenceEqual(PhotoFixtures.Bare), "the same photo, another picture");
        strip.Photos.Single().Id.Should().Be(photo.Id);
    }
}

/// <summary>A meal of a day as an owner of a photo, and what goes with the day's entry (spec 24, step F).</summary>
public class MealPhotoOwnerTests : IDisposable
{
    private static readonly DateTime Day = new(2026, 12, 20);

    private readonly DatabaseContext _db = new(useInMemory: true);

    public void Dispose() => _db.Dispose();

    [Fact]
    public void A_meal_is_its_day_and_its_own_name()
    {
        PhotoOwner.Meal(Day, DayMeal.Breakfast).ToString().Should().Be("meal:20261220-breakfast");
        PhotoOwner.Meal(Day, DayMeal.SecondBreakfast).ToString().Should().Be("meal:20261220-second-breakfast");
        PhotoOwner.Meal(Day, DayMeal.Lunch).ToString().Should().Be("meal:20261220-lunch");
        PhotoOwner.Meal(Day, DayMeal.Snack).ToString().Should().Be("meal:20261220-snack");
        PhotoOwner.Meal(Day, DayMeal.Dinner).ToString().Should().Be("meal:20261220-dinner");
        PhotoOwner.Meal(Day.AddHours(23), DayMeal.Dinner).Should().Be(PhotoOwner.Meal(Day, DayMeal.Dinner));
    }

    [Fact]
    public void The_kind_keeps_its_number_and_a_meal_has_one_photo()
    {
        // Written into the database through the prefix; a kind is added at the end, never renumbered.
        ((int)PhotoOwnerKind.Meal).Should().Be(2);
        PhotoOwner.Meal(Day, DayMeal.Lunch).Limit.Should().Be(1);
        Enum.GetValues<DayMeal>().Select(meal => PhotoOwner.Meal(Day, meal).ToString()).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task The_second_photo_of_a_meal_is_not_kept()
    {
        var photos = new PhotoService(_db);
        var lunch = PhotoOwner.Meal(Day, DayMeal.Lunch);

        (await photos.AddAsync(lunch, PhotoServiceTests.Picture())).Outcome.Should().Be(PhotoAddOutcome.Added);
        (await photos.AddAsync(lunch, PhotoServiceTests.Picture())).Outcome.Should().Be(PhotoAddOutcome.OwnerFull);
        (await photos.AddAsync(PhotoOwner.Meal(Day, DayMeal.Dinner), PhotoServiceTests.Picture())).Outcome
            .Should().Be(PhotoAddOutcome.Added, "another meal of the same day is another owner");
    }

    [Fact]
    public async Task A_deleted_entry_takes_the_photos_of_its_meals_and_leaves_the_rest()
    {
        var photos = new PhotoService(_db);
        var diary = new DiaryService(_db, new TodoService(_db), new ProfileService(_db));
        var entry = new DiaryEntry { Date = Day, IsLunchDone = true };
        await diary.SaveEntryAsync(entry);
        foreach (var meal in Enum.GetValues<DayMeal>()) await photos.AddAsync(PhotoOwner.Meal(Day, meal), PhotoServiceTests.Picture());
        await photos.AddAsync(PhotoOwner.Meal(Day.AddDays(1), DayMeal.Lunch), PhotoServiceTests.Picture());
        await photos.AddAsync(PhotoOwner.Day(Day), PhotoServiceTests.Picture());

        await diary.DeleteEntryAsync(entry.Id);

        foreach (var meal in Enum.GetValues<DayMeal>())
        {
            (await photos.GetAsync(PhotoOwner.Meal(Day, meal))).Should().BeEmpty();
        }

        (await photos.GetAsync(PhotoOwner.Meal(Day.AddDays(1), DayMeal.Lunch))).Should().ContainSingle("another day's meal");
        (await photos.GetAsync(PhotoOwner.Day(Day))).Should().ContainSingle("the photos of the day are the day's, not the entry's");
        _db.GetCollection<PhotoFile>(DatabaseConstants.PhotoFilesCollection).Count().Should().Be(2, "a picture goes with its row");
    }

    [Fact]
    public async Task Deleting_an_entry_that_is_not_there_fails_nothing()
    {
        var diary = new DiaryService(_db, new TodoService(_db), new ProfileService(_db));

        await diary.Invoking(d => d.DeleteEntryAsync(Guid.NewGuid())).Should().NotThrowAsync();
    }

    [Theory]
    [InlineData(DayMeal.Breakfast)]
    [InlineData(DayMeal.SecondBreakfast)]
    [InlineData(DayMeal.Lunch)]
    [InlineData(DayMeal.Snack)]
    [InlineData(DayMeal.Dinner)]
    public void A_photographed_meal_is_ticked_once_and_only_that_meal(DayMeal meal)
    {
        var entry = new DiaryEntryViewModel(new DiaryEntry { Date = Day });

        entry.MarkMealDone(meal).Should().BeTrue();
        entry.MarkMealDone(meal).Should().BeFalse("the tick was there already");

        var ticked = new[]
        {
            (DayMeal.Breakfast, entry.IsBreakfastDone, entry.Model.IsBreakfastDone),
            (DayMeal.SecondBreakfast, entry.IsSecondBreakfastDone, entry.Model.IsSecondBreakfastDone),
            (DayMeal.Lunch, entry.IsLunchDone, entry.Model.IsLunchDone),
            (DayMeal.Snack, entry.IsSnackDone, entry.Model.IsSnackDone),
            (DayMeal.Dinner, entry.IsDinnerDone, entry.Model.IsDinnerDone),
        };
        ticked.Should().OnlyContain(row => row.Item2 == (row.Item1 == meal) && row.Item3 == (row.Item1 == meal));
    }
}
