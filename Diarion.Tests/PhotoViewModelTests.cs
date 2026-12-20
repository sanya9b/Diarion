using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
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

/// <summary>The system's window for choosing pictures and the camera, as a test answers for them.</summary>
internal sealed class FakePhotoSource : IPhotoSource
{
    /// <summary>How many pictures each opening was asked for.</summary>
    public List<int> Asked { get; } = [];

    /// <summary>What the person chooses; one good picture unless a test says otherwise.</summary>
    public Func<int, PhotoPickResult> Answer { get; set; } = _ => Pictures(1);

    public Task<PhotoPickResult> PickAsync(int limit)
    {
        Asked.Add(limit);
        return Task.FromResult(Answer(limit));
    }

    /// <summary>Whether the device has a camera; it has unless a test says otherwise.</summary>
    public bool HasCamera { get; set; } = true;

    /// <summary>How many times the camera was opened.</summary>
    public int Taken { get; private set; }

    /// <summary>What the camera gives; one good picture unless a test says otherwise.</summary>
    public Func<Task<PhotoPickResult>> Shot { get; set; } = () => Task.FromResult(Pictures(1));

    public Task<PhotoPickResult> TakeAsync()
    {
        Taken++;
        return Shot();
    }

    public static PhotoPickResult Pictures(int count, int failed = 0)
        => new(Enumerable.Range(0, count).Select(_ => PhotoServiceTests.Picture()).ToList(), failed);
}

internal static class PhotoTestWait
{
    /// <summary>For what a message sets going and nobody awaits.</summary>
    public static async Task Until(Func<bool> condition, string what)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10);

        condition().Should().BeTrue(what);
    }
}

/// <summary>The row of an owner's photos with its tile to add one (spec 24, step E).</summary>
public class PhotoStripViewModelTests : IDisposable
{
    private static readonly DateTime Day = new(2026, 12, 20);
    private static readonly PhotoOwner Owner = PhotoOwner.Day(Day);

    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly PhotoService _photos;
    private readonly FakePhotoSource _source = new();
    private readonly Mock<INavigationService> _navigation = new();
    private readonly Mock<IDialogService> _dialogs = new();

    public PhotoStripViewModelTests()
    {
        _photos = new PhotoService(_db);
        _dialogs
            .Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(true);
    }

    public void Dispose() => _db.Dispose();

    private PhotoStripViewModel Strip(IPhotoService? photos = null, IAccessGuard? access = null)
        => new(photos ?? _photos, _source, _navigation.Object, _dialogs.Object, access);

    private async Task Kept(PhotoOwner owner, int count)
    {
        for (var i = 0; i < count; i++) await _photos.AddAsync(owner, PhotoServiceTests.Picture());
    }

    [Fact]
    public async Task The_row_shows_the_owners_photos_and_whether_one_more_fits()
    {
        await Kept(Owner, 2);
        await Kept(PhotoOwner.Day(Day.AddDays(1)), 1);
        var strip = Strip();

        await strip.LoadAsync(Owner);

        strip.IsVisible.Should().BeTrue();
        strip.Photos.Should().HaveCount(2);
        strip.Photos.Should().OnlyContain(tile => !tile.IsWaiting && tile.Thumbnail.Length > 0);
        strip.HasPhotos.Should().BeTrue();
        strip.CanAdd.Should().BeTrue();
        strip.CountText.Should().Be(string.Format(AppResources.PhotosCountFormat, 2, 5));
        strip.HasMessage.Should().BeFalse();
    }

    [Fact]
    public async Task An_owner_without_photos_has_an_empty_row_that_is_still_there()
    {
        var strip = Strip();

        await strip.LoadAsync(Owner);

        strip.IsVisible.Should().BeTrue("the tile to add a photo is the row");
        strip.HasPhotos.Should().BeFalse();
        strip.CanAdd.Should().BeTrue();
        strip.CountText.Should().BeEmpty();
    }

    [Fact]
    public async Task Switched_off_the_row_is_gone_and_nothing_is_read()
    {
        var photos = new Mock<IPhotoService>();
        var strip = Strip(photos.Object);

        await strip.LoadAsync(Owner, shown: false);

        strip.IsVisible.Should().BeFalse();
        strip.CanAdd.Should().BeFalse();
        photos.Verify(p => p.GetAsync(It.IsAny<PhotoOwner>()), Times.Never);

        await strip.AddCommand.ExecuteAsync(null);
        _source.Asked.Should().BeEmpty("a row that is not there adds nothing");
    }

    [Fact]
    public async Task A_chosen_picture_is_kept_at_once_and_shown()
    {
        var strip = Strip();
        await strip.LoadAsync(Owner);

        await strip.AddCommand.ExecuteAsync(null);

        _source.Asked.Should().Equal(5);
        strip.Photos.Should().ContainSingle();
        (await _photos.GetAsync(Owner)).Should().ContainSingle().Which.Id.Should().Be(strip.Photos[0].Id);
        strip.HasMessage.Should().BeFalse();
        strip.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task The_window_is_asked_for_no_more_than_there_is_room_for()
    {
        await Kept(Owner, 3);
        var strip = Strip();
        await strip.LoadAsync(Owner);
        _source.Answer = limit => FakePhotoSource.Pictures(limit);

        await strip.AddCommand.ExecuteAsync(null);

        _source.Asked.Should().Equal(2);
        strip.Photos.Should().HaveCount(5);
        strip.CanAdd.Should().BeFalse();
        strip.CountText.Should().Be(string.Format(AppResources.PhotosCountFormat, 5, 5));

        await strip.AddCommand.ExecuteAsync(null);
        _source.Asked.Should().HaveCount(1, "a full owner does not open the window");
    }

    [Fact]
    public async Task A_window_that_does_not_hold_the_limit_gets_only_the_room_filled_and_the_person_is_told()
    {
        await Kept(Owner, 4);
        var strip = Strip();
        await strip.LoadAsync(Owner);
        _source.Answer = _ => FakePhotoSource.Pictures(3);

        await strip.AddCommand.ExecuteAsync(null);

        (await _photos.GetAsync(Owner)).Should().HaveCount(5);
        strip.Photos.Should().HaveCount(5);
        strip.Message.Should().Be(AppResources.PhotosNoMoreRoom);
    }

    [Fact]
    public async Task Pictures_that_could_not_be_read_are_named_and_the_rest_is_kept()
    {
        var strip = Strip();
        await strip.LoadAsync(Owner);

        _source.Answer = _ => FakePhotoSource.Pictures(1, failed: 1);
        await strip.AddCommand.ExecuteAsync(null);
        strip.Photos.Should().ContainSingle();
        strip.Message.Should().Be(AppResources.PhotosAddFailedOne);

        // What the source handed over as a picture and is none counts as not read as well.
        _source.Answer = _ => new PhotoPickResult(
            [new PreparedPhoto(Encoding.ASCII.GetBytes("no picture"), PhotoFixtures.BaselineClean), PhotoServiceTests.Picture()], 1);
        await strip.AddCommand.ExecuteAsync(null);
        strip.Photos.Should().HaveCount(2);
        strip.Message.Should().Be(string.Format(AppResources.PhotosAddFailedManyFormat, 2));

        // The next good one clears the words.
        _source.Answer = _ => FakePhotoSource.Pictures(1);
        await strip.AddCommand.ExecuteAsync(null);
        strip.HasMessage.Should().BeFalse();
    }

    [Fact]
    public async Task Backing_out_of_the_window_changes_nothing_and_says_nothing()
    {
        var strip = Strip();
        await strip.LoadAsync(Owner);
        _source.Answer = _ => PhotoPickResult.Nothing;

        await strip.AddCommand.ExecuteAsync(null);

        strip.Photos.Should().BeEmpty();
        strip.HasMessage.Should().BeFalse();
    }

    [Fact]
    public async Task A_window_that_fails_to_open_is_said_and_nothing_breaks()
    {
        var strip = Strip();
        await strip.LoadAsync(Owner);
        _source.Answer = _ => throw new InvalidOperationException("no picker on this device");

        await strip.Invoking(s => s.AddCommand.ExecuteAsync(null)).Should().NotThrowAsync();

        strip.Message.Should().Be(AppResources.PhotosPickFailed);
        strip.IsBusy.Should().BeFalse();
        strip.Photos.Should().BeEmpty();
    }

    [Fact]
    public async Task In_a_diary_that_takes_no_changes_the_window_is_not_opened_and_the_paywall_is_asked_for()
    {
        await Kept(Owner, 1);
        var readOnly = new AccessGuard(new FixedEntitlementService(AccessState.ReadOnly));
        var strip = Strip(new PhotoService(_db, readOnly), readOnly);
        await strip.LoadAsync(Owner);

        var paywalls = 0;
        var listener = new object();
        WeakReferenceMessenger.Default.Register<PaywallRequestedMessage>(listener, (_, _) => paywalls++);
        try
        {
            await strip.AddCommand.ExecuteAsync(null);
        }
        finally
        {
            WeakReferenceMessenger.Default.Unregister<PaywallRequestedMessage>(listener);
        }

        paywalls.Should().Be(1);
        _source.Asked.Should().BeEmpty();
        strip.Photos.Should().ContainSingle("what is kept is still shown");
    }

    [Fact]
    public async Task A_photo_opens_on_the_whole_screen_by_its_id()
    {
        await Kept(Owner, 1);
        var strip = Strip();
        await strip.LoadAsync(Owner);
        var tile = strip.Photos[0];

        await strip.OpenCommand.ExecuteAsync(tile);

        _navigation.Verify(n => n.NavigateToAsync(
            PhotoRoutes.Viewer,
            It.Is<IDictionary<string, object>>(p => (string)p[PhotoRoutes.PhotoIdParameter] == tile.Id.ToString("N"))), Times.Once);
        _dialogs.Verify(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task A_photo_deleted_elsewhere_leaves_the_row_and_another_owners_change_is_not_its_business()
    {
        await Kept(Owner, 2);
        var strip = Strip();
        await strip.LoadAsync(Owner);
        var first = strip.Photos[0];
        var second = strip.Photos[1];

        await _photos.DeleteAsync(first.Id);
        WeakReferenceMessenger.Default.Send(new PhotosChangedMessage(PhotoOwner.Day(Day.AddDays(1)).ToString()));
        await Task.Delay(50);
        strip.Photos.Should().HaveCount(2, "the message was about another day");

        WeakReferenceMessenger.Default.Send(new PhotosChangedMessage(Owner.ToString()));
        await PhotoTestWait.Until(() => strip.Photos.Count == 1, "the row reads its owner again");

        strip.Photos[0].Id.Should().Be(second.Id);
        strip.CanAdd.Should().BeTrue();
    }

    [Fact]
    public async Task The_last_owner_asked_for_wins()
    {
        // Days are tapped faster than they are read.
        var slow = new TaskCompletionSource<IReadOnlyList<Photo>>();
        var yesterday = PhotoOwner.Day(Day.AddDays(-1));
        var photos = new Mock<IPhotoService>();
        photos.Setup(p => p.GetAsync(yesterday)).Returns(slow.Task);
        photos.Setup(p => p.GetAsync(Owner)).ReturnsAsync(new List<Photo> { new() { Owner = Owner.ToString(), Thumbnail = [1] } });
        var strip = Strip(photos.Object);

        var first = strip.LoadAsync(yesterday);
        await strip.LoadAsync(Owner);
        slow.SetResult(new List<Photo> { new() { Thumbnail = [2] }, new() { Thumbnail = [3] } });
        await first;

        strip.Photos.Should().ContainSingle().Which.Thumbnail.Should().Equal(1);
    }

    [Fact]
    public async Task Photos_that_cannot_be_read_leave_an_empty_row_and_break_nothing()
    {
        var photos = new Mock<IPhotoService>();
        photos.Setup(p => p.GetAsync(It.IsAny<PhotoOwner>())).ThrowsAsync(new InvalidOperationException("the database is being swapped"));
        var strip = Strip(photos.Object);

        await strip.Invoking(s => s.LoadAsync(Owner)).Should().NotThrowAsync();

        strip.IsVisible.Should().BeTrue();
        strip.Photos.Should().BeEmpty();
    }

    [Fact]
    public async Task For_an_owner_that_does_not_exist_yet_a_picture_waits_and_is_kept_when_the_owner_is_named()
    {
        var strip = Strip();
        strip.BeginWaiting(PhotoOwnerKind.HappyMoment);
        strip.IsVisible.Should().BeTrue();
        strip.CanAdd.Should().BeTrue();

        await strip.AddCommand.ExecuteAsync(null);

        _source.Asked.Should().Equal(1);
        strip.Photos.Should().ContainSingle().Which.IsWaiting.Should().BeTrue();
        strip.CanAdd.Should().BeFalse("a happy moment has one photo");
        _db.GetCollection<Photo>(DatabaseConstants.PhotosCollection).Count().Should().Be(0, "nothing is kept for an owner that is not there");

        var moment = PhotoOwner.HappyMoment(Guid.NewGuid());
        (await strip.KeepWaitingAsync(moment)).Should().BeTrue();

        (await _photos.GetAsync(moment)).Should().ContainSingle();
    }

    [Fact]
    public async Task A_waiting_picture_is_taken_back_with_a_tap_and_a_yes()
    {
        var strip = Strip();
        strip.BeginWaiting(PhotoOwnerKind.HappyMoment);
        await strip.AddCommand.ExecuteAsync(null);

        _dialogs
            .Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(false);
        await strip.OpenCommand.ExecuteAsync(strip.Photos[0]);
        strip.Photos.Should().ContainSingle("the answer was no");

        _dialogs
            .Setup(d => d.ShowConfirmationAsync(AppResources.PhotosRemoveWaitingTitle, AppResources.PhotosRemoveWaitingMessage, AppResources.DeleteConfirmYes, AppResources.DeleteConfirmNo))
            .ReturnsAsync(true);
        await strip.OpenCommand.ExecuteAsync(strip.Photos[0]);

        strip.Photos.Should().BeEmpty();
        strip.CanAdd.Should().BeTrue();
        _navigation.Verify(n => n.NavigateToAsync(It.IsAny<string>(), It.IsAny<IDictionary<string, object>>()), Times.Never);

        (await strip.KeepWaitingAsync(PhotoOwner.HappyMoment(Guid.NewGuid()))).Should().BeTrue();
        _db.GetCollection<Photo>(DatabaseConstants.PhotosCollection).Count().Should().Be(0);
    }

    [Fact]
    public async Task A_waiting_row_does_not_take_what_the_diary_would_not_keep()
    {
        var strip = Strip();
        strip.BeginWaiting(PhotoOwnerKind.HappyMoment);
        _source.Answer = _ => new PhotoPickResult([new PreparedPhoto(Encoding.ASCII.GetBytes("no picture"), PhotoFixtures.BaselineClean)], 0);

        await strip.AddCommand.ExecuteAsync(null);

        strip.Photos.Should().BeEmpty();
        strip.Message.Should().Be(AppResources.PhotosAddFailedOne);
    }

    [Fact]
    public async Task A_cleared_row_shows_nothing_and_keeps_nothing()
    {
        var strip = Strip();
        strip.BeginWaiting(PhotoOwnerKind.HappyMoment);
        await strip.AddCommand.ExecuteAsync(null);

        strip.Clear();

        strip.IsVisible.Should().BeFalse();
        strip.Photos.Should().BeEmpty();
        (await strip.KeepWaitingAsync(PhotoOwner.HappyMoment(Guid.NewGuid()))).Should().BeTrue();
        _db.GetCollection<Photo>(DatabaseConstants.PhotosCollection).Count().Should().Be(0, "the form was closed without saving");
    }
}

/// <summary>One photo on the whole screen.</summary>
public class PhotoViewerViewModelTests : IDisposable
{
    private static readonly PhotoOwner Owner = PhotoOwner.Day(new DateTime(2026, 12, 20));

    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly PhotoService _photos;
    private readonly Mock<INavigationService> _navigation = new();
    private readonly Mock<IDialogService> _dialogs = new();

    public PhotoViewerViewModelTests()
    {
        _photos = new PhotoService(_db);
        _dialogs
            .Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(true);
    }

    public void Dispose() => _db.Dispose();

    private async Task<Photo> Kept() => (await _photos.AddAsync(Owner, PhotoServiceTests.Picture())).Photo!;

    private PhotoViewerViewModel Viewer(IPhotoService? photos = null) => new(photos ?? _photos, _navigation.Object, _dialogs.Object);

    [Fact]
    public async Task The_picture_itself_is_shown()
    {
        var photo = await Kept();
        var viewer = Viewer();

        await viewer.LoadAsync(photo.Id.ToString("N"));

        viewer.Image.Should().Equal(PhotoFixtures.BaselineClean);
        viewer.HasImage.Should().BeTrue();
        viewer.IsMissing.Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not an id")]
    [InlineData("3f2a8c1e0b7d4e559a106c2f1d9e8b77")]
    public async Task A_photo_that_is_not_there_is_said_to_be_missing(string? id)
    {
        await Kept();
        var viewer = Viewer();

        await viewer.LoadAsync(id);

        viewer.IsMissing.Should().BeTrue();
        viewer.HasImage.Should().BeFalse();

        await viewer.DeleteCommand.ExecuteAsync(null);
        _dialogs.Verify(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Deleting_asks_first_then_tells_the_rows_and_goes_back()
    {
        var photo = await Kept();
        var other = await Kept();
        var viewer = Viewer();
        await viewer.LoadAsync(photo.Id.ToString("N"));

        var told = new List<string>();
        var listener = new object();
        WeakReferenceMessenger.Default.Register<PhotosChangedMessage>(listener, (_, message) => told.Add(message.Owner));
        try
        {
            await viewer.DeleteCommand.ExecuteAsync(null);
        }
        finally
        {
            WeakReferenceMessenger.Default.Unregister<PhotosChangedMessage>(listener);
        }

        _dialogs.Verify(d => d.ShowConfirmationAsync(
            AppResources.PhotoDeleteConfirmTitle, AppResources.PhotoDeleteConfirmMessage,
            AppResources.DeleteConfirmYes, AppResources.DeleteConfirmNo), Times.Once);
        (await _photos.GetAsync(Owner)).Should().ContainSingle().Which.Id.Should().Be(other.Id);
        told.Should().Equal(Owner.ToString());
        _navigation.Verify(n => n.NavigateBackAsync(), Times.Once);
    }

    [Fact]
    public async Task A_no_deletes_nothing()
    {
        var photo = await Kept();
        _dialogs
            .Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(false);
        var viewer = Viewer();
        await viewer.LoadAsync(photo.Id.ToString("N"));

        await viewer.DeleteCommand.ExecuteAsync(null);

        (await _photos.GetAsync(Owner)).Should().ContainSingle();
        _navigation.Verify(n => n.NavigateBackAsync(), Times.Never);
    }

    [Fact]
    public async Task In_a_diary_that_takes_no_changes_the_photo_is_shown_and_not_deleted()
    {
        var photo = await Kept();
        var viewer = Viewer(new PhotoService(_db, new AccessGuard(new FixedEntitlementService(AccessState.ReadOnly))));
        await viewer.LoadAsync(photo.Id.ToString("N"));
        viewer.HasImage.Should().BeTrue();

        var paywalls = 0;
        var listener = new object();
        WeakReferenceMessenger.Default.Register<PaywallRequestedMessage>(listener, (_, _) => paywalls++);
        try
        {
            await viewer.DeleteCommand.ExecuteAsync(null);
        }
        finally
        {
            WeakReferenceMessenger.Default.Unregister<PaywallRequestedMessage>(listener);
        }

        paywalls.Should().Be(1);
        (await _photos.GetAsync(Owner)).Should().ContainSingle();
        _navigation.Verify(n => n.NavigateBackAsync(), Times.Never);
    }

    [Fact]
    public async Task Closing_goes_back()
    {
        var viewer = Viewer();

        await viewer.CloseCommand.ExecuteAsync(null);

        _navigation.Verify(n => n.NavigateBackAsync(), Times.Once);
    }
}

/// <summary>The photo of a happy moment (spec 24, step E): one, in the moment's form and on its card.</summary>
public class HappyMomentPhotoTests : IDisposable
{
    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly AuxiliaryService _moments;
    private readonly PhotoService _photos;
    private readonly FakePhotoSource _source = new();
    private readonly Mock<IDialogService> _dialogs = new();

    public HappyMomentPhotoTests()
    {
        _moments = new AuxiliaryService(_db);
        _photos = new PhotoService(_db);
        _dialogs
            .Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(true);
    }

    public void Dispose() => _db.Dispose();

    private async Task<HappyMomentsViewModel> OpenAsync()
    {
        var strip = new PhotoStripViewModel(_photos, _source, new Mock<INavigationService>().Object, _dialogs.Object);
        var viewModel = new HappyMomentsViewModel(_moments, strip, _photos);
        await viewModel.LoadAsync();
        return viewModel;
    }

    private async Task<HappyMoment> Saved(string title, int slot = 1)
    {
        await _moments.SaveHappyMomentAsync(new HappyMoment { SlotNumber = slot, Title = title, Date = new DateTime(2026, 12, 19) });
        return (await _moments.GetHappyMomentsAsync()).Single(m => m.SlotNumber == slot);
    }

    private int PhotosKept() => _db.GetCollection<Photo>(DatabaseConstants.PhotosCollection).Count();

    [Fact]
    public async Task A_new_moment_is_saved_with_the_picture_chosen_in_its_form()
    {
        var viewModel = await OpenAsync();
        viewModel.SelectSlotCommand.Execute(viewModel.MomentSlots[0]);
        viewModel.Photo!.IsVisible.Should().BeTrue();

        await viewModel.Photo.AddCommand.ExecuteAsync(null);
        viewModel.Photo.Photos.Should().ContainSingle().Which.IsWaiting.Should().BeTrue();
        PhotosKept().Should().Be(0, "the moment is not saved yet");

        viewModel.NewMomentTitle = "Перший сніг";
        await viewModel.SaveSelectedMomentCommand.ExecuteAsync(null);

        var moment = (await _moments.GetHappyMomentsAsync()).Should().ContainSingle().Subject;
        (await _photos.GetAsync(PhotoOwner.HappyMoment(moment.Id))).Should().ContainSingle();

        await PhotoTestWait.Until(
            () => viewModel.MomentSlots.Count == 2 && viewModel.MomentSlots[1].HasPhoto && !viewModel.IsBusy,
            "the card carries the picture");
        viewModel.MomentSlots[1].ShowsSign.Should().BeFalse();
        viewModel.MomentSlots[1].MomentId.Should().Be(moment.Id);
        viewModel.IsAddMomentFormVisible.Should().BeFalse("the form closed with the save and a list read twice does not open it again");
        viewModel.Photo.IsVisible.Should().BeFalse();
    }

    [Fact]
    public async Task A_moment_saved_with_its_picture_reads_the_list_once()
    {
        // The word that the picture was kept would start a second reading beside the save's own,
        // and two readings building one list at the same time is what this keeps out.
        var counted = new Mock<IAuxiliaryService>();
        counted.Setup(s => s.GetHappyMomentsAsync()).Returns(() => _moments.GetHappyMomentsAsync());
        counted
            .Setup(s => s.SaveHappyMomentAsync(It.IsAny<HappyMoment>()))
            .Returns((HappyMoment moment) => _moments.SaveHappyMomentAsync(moment));
        var strip = new PhotoStripViewModel(_photos, _source, new Mock<INavigationService>().Object, _dialogs.Object);
        var viewModel = new HappyMomentsViewModel(counted.Object, strip, _photos);
        await viewModel.LoadAsync();

        viewModel.SelectSlotCommand.Execute(viewModel.MomentSlots[0]);
        await viewModel.Photo!.AddCommand.ExecuteAsync(null);
        viewModel.NewMomentTitle = "Перший сніг";
        await viewModel.SaveSelectedMomentCommand.ExecuteAsync(null);

        counted.Verify(s => s.GetHappyMomentsAsync(), Times.Exactly(2), "once on opening and once after the save");
        viewModel.MomentSlots.Should().HaveCount(2);
        viewModel.MomentSlots[1].HasPhoto.Should().BeTrue("the save's own reading already sees the picture");
        viewModel.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task An_older_reading_that_comes_back_later_does_not_replace_the_newer_list()
    {
        var slow = new TaskCompletionSource<List<HappyMoment>>();
        var kept = new HappyMoment { SlotNumber = 1, Title = "Перший сніг", Date = new DateTime(2026, 12, 19) };
        var service = new Mock<IAuxiliaryService>();
        service.SetupSequence(s => s.GetHappyMomentsAsync())
            .Returns(slow.Task)
            .ReturnsAsync(new List<HappyMoment> { kept });
        var viewModel = new HappyMomentsViewModel(service.Object);

        var older = viewModel.LoadAsync();
        await viewModel.LoadAsync();
        viewModel.MomentSlots.Should().HaveCount(2);
        viewModel.IsBusy.Should().BeFalse("the reading that counts is done");

        slow.SetResult(new List<HappyMoment>());
        await older;

        viewModel.MomentSlots.Should().HaveCount(2, "the older reading saw the list before the moment was kept");
        viewModel.MomentSlots[1].MomentTitle.Should().Be("Перший сніг");
        viewModel.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task A_form_closed_without_saving_keeps_no_picture()
    {
        var viewModel = await OpenAsync();
        var slot = viewModel.MomentSlots[0];
        viewModel.SelectSlotCommand.Execute(slot);
        await viewModel.Photo!.AddCommand.ExecuteAsync(null);

        viewModel.SelectSlotCommand.Execute(slot);

        viewModel.IsAddMomentFormVisible.Should().BeFalse();
        viewModel.Photo.Photos.Should().BeEmpty();
        PhotosKept().Should().Be(0);

        // Opened again, the form is empty.
        viewModel.SelectSlotCommand.Execute(viewModel.MomentSlots[0]);
        viewModel.Photo.Photos.Should().BeEmpty();
        viewModel.Photo.CanAdd.Should().BeTrue();
    }

    [Fact]
    public async Task A_moment_without_a_picture_is_saved_as_before()
    {
        var viewModel = await OpenAsync();
        viewModel.SelectSlotCommand.Execute(viewModel.MomentSlots[0]);
        viewModel.NewMomentTitle = "Кава з Олею";

        await viewModel.SaveSelectedMomentCommand.ExecuteAsync(null);

        viewModel.MomentSlots.Should().HaveCount(2);
        viewModel.MomentSlots[1].HasPhoto.Should().BeFalse();
        viewModel.MomentSlots[1].ShowsSign.Should().BeTrue();
        PhotosKept().Should().Be(0);
    }

    [Fact]
    public async Task A_kept_moment_shows_its_picture_and_takes_one_at_once()
    {
        var moment = await Saved("Перший сніг");
        var viewModel = await OpenAsync();
        viewModel.MomentSlots[1].HasPhoto.Should().BeFalse();

        viewModel.SelectSlotCommand.Execute(viewModel.MomentSlots[1]);
        await PhotoTestWait.Until(() => viewModel.Photo!.IsVisible && viewModel.Photo.CanAdd, "the form's row is read");

        await viewModel.Photo!.AddCommand.ExecuteAsync(null);

        (await _photos.GetAsync(PhotoOwner.HappyMoment(moment.Id))).Should().ContainSingle("a kept moment's photo waits for no button");
        viewModel.Photo.Photos.Should().ContainSingle().Which.IsWaiting.Should().BeFalse();
        viewModel.Photo.CanAdd.Should().BeFalse();
        await PhotoTestWait.Until(
            () => viewModel.MomentSlots.Count == 2 && viewModel.MomentSlots[1].HasPhoto && !viewModel.IsBusy,
            "the card behind the form shows it");
        viewModel.IsAddMomentFormVisible.Should().BeTrue("the form stays open over a list read again");
        viewModel.NewMomentTitle.Should().Be("Перший сніг");
    }

    [Fact]
    public async Task Saving_a_kept_moment_again_leaves_its_picture_with_it()
    {
        var moment = await Saved("Перший сніг");
        await _photos.AddAsync(PhotoOwner.HappyMoment(moment.Id), PhotoServiceTests.Picture());
        var viewModel = await OpenAsync();
        viewModel.MomentSlots[1].HasPhoto.Should().BeTrue();

        viewModel.SelectSlotCommand.Execute(viewModel.MomentSlots[1]);
        viewModel.NewMomentTitle = "Перший сніг у парку";
        await viewModel.SaveSelectedMomentCommand.ExecuteAsync(null);

        var saved = (await _moments.GetHappyMomentsAsync()).Should().ContainSingle().Subject;
        saved.Id.Should().Be(moment.Id);
        saved.Title.Should().Be("Перший сніг у парку");
        (await _photos.GetAsync(PhotoOwner.HappyMoment(moment.Id))).Should().ContainSingle();
        viewModel.MomentSlots[1].HasPhoto.Should().BeTrue();
    }

    [Fact]
    public async Task A_deleted_moment_takes_its_picture_with_it_and_nobody_elses()
    {
        var first = await Saved("Перший сніг", slot: 1);
        var second = await Saved("Кава з Олею", slot: 2);
        await _photos.AddAsync(PhotoOwner.HappyMoment(first.Id), PhotoServiceTests.Picture());
        await _photos.AddAsync(PhotoOwner.HappyMoment(second.Id), PhotoServiceTests.Picture());
        await _photos.AddAsync(PhotoOwner.Day(new DateTime(2026, 12, 19)), PhotoServiceTests.Picture());
        var viewModel = await OpenAsync();

        viewModel.SelectSlotCommand.Execute(viewModel.MomentSlots.Single(s => s.MomentId == first.Id));
        await viewModel.DeleteSelectedMomentCommand.ExecuteAsync(null);

        (await _moments.GetHappyMomentsAsync()).Should().ContainSingle().Which.Id.Should().Be(second.Id);
        (await _photos.GetAsync(PhotoOwner.HappyMoment(first.Id))).Should().BeEmpty();
        (await _photos.GetAsync(PhotoOwner.HappyMoment(second.Id))).Should().ContainSingle();
        PhotosKept().Should().Be(2);
        _db.GetCollection<PhotoFile>(DatabaseConstants.PhotoFilesCollection).Count().Should().Be(2);
        viewModel.Photo!.IsVisible.Should().BeFalse();
    }

    [Fact]
    public async Task The_list_of_moments_does_not_fail_over_its_pictures()
    {
        await Saved("Перший сніг");
        var photos = new Mock<IPhotoService>();
        photos.Setup(p => p.GetManyAsync(It.IsAny<IReadOnlyCollection<PhotoOwner>>())).ThrowsAsync(new InvalidOperationException("no photos today"));
        var viewModel = new HappyMomentsViewModel(_moments, null, photos.Object);

        await viewModel.Invoking(v => v.LoadAsync()).Should().NotThrowAsync();

        viewModel.MomentSlots.Should().HaveCount(2);
        viewModel.MomentSlots[1].HasPhoto.Should().BeFalse();
        viewModel.Photo.Should().BeNull();
    }
}
