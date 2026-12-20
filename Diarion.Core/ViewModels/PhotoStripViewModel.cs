using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Models;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Photos;
using Diarion.Services.Store;

namespace Diarion.ViewModels;

/// <summary>Where the photo screens are.</summary>
public static class PhotoRoutes
{
    /// <summary>One photo on the whole screen.</summary>
    public const string Viewer = "PhotoViewer";

    /// <summary>The id of the photo to show, as text.</summary>
    public const string PhotoIdParameter = "photoId";
}

/// <summary>A photo in a strip: its small picture, and where it is kept.</summary>
public sealed class PhotoTile
{
    /// <summary>The photo's id; empty while the photo waits for its owner to be saved.</summary>
    public Guid Id { get; init; }

    public required byte[] Thumbnail { get; init; }

    /// <summary>The picture itself while it waits: the owner does not exist yet, so nothing is kept.</summary>
    internal PreparedPhoto? Waiting { get; init; }

    public bool IsWaiting => Waiting is not null;
}

/// <summary>
/// The photos of one owner as a row of small pictures with a tile to add one (spec 24, step E).
/// One view model for every place photos appear: the day's block, a happy moment, whatever comes
/// next — the place says whose photos to show and the rest is the same.
/// <para>
/// A photo is kept the moment it is chosen and gone the moment it is deleted: nothing waits for a
/// Save button. The one exception is an owner that does not exist yet (<see cref="BeginWaiting"/>):
/// there the chosen pictures wait in memory until <see cref="KeepWaitingAsync"/> names the owner.
/// </para>
/// </summary>
public partial class PhotoStripViewModel : ObservableObject
{
    private readonly IPhotoService _photos;
    private readonly IPhotoSource _source;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly IAccessGuard _access;

    private PhotoOwner? _owner;
    private bool _isWaiting;
    private int _limit;
    private int _load;
    private bool _announcing;

    public PhotoStripViewModel(
        IPhotoService photos,
        IPhotoSource source,
        INavigationService navigation,
        IDialogService dialogs,
        IAccessGuard? access = null)
    {
        _photos = photos;
        _source = source;
        _navigation = navigation;
        _dialogs = dialogs;
        _access = access ?? AccessGuard.Unrestricted;

        // A photo deleted on the full screen is gone from the row it was opened from; a photo added
        // in one row appears in any other that shows the same owner.
        WeakReferenceMessenger.Default.Register<PhotosChangedMessage>(this, static (recipient, message) =>
            _ = ((PhotoStripViewModel)recipient).OnPhotosChangedAsync(message));
    }

    public ObservableCollection<PhotoTile> Photos { get; } = [];

    /// <summary>True when the row is to be on the screen at all.</summary>
    [ObservableProperty]
    private bool _isVisible;

    [ObservableProperty]
    private bool _hasPhotos;

    /// <summary>True while the owner has room for one more.</summary>
    [ObservableProperty]
    private bool _canAdd;

    /// <summary>"2 of 5"; empty for an owner that has one photo at most.</summary>
    [ObservableProperty]
    private string _countText = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    /// <summary>What went wrong with the last pictures chosen; empty when nothing did.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string _message = string.Empty;

    public bool HasMessage => Message.Length > 0;

    /// <summary>
    /// Shows the owner's photos. <paramref name="shown"/> is the switch of the place (the day's
    /// block can be off): switched off, nothing is read. Never throws: the screen the row stands on
    /// is not to fail over it.
    /// </summary>
    public async Task LoadAsync(PhotoOwner owner, bool shown = true)
    {
        // The last owner asked for wins: days are tapped faster than they are read.
        var load = Interlocked.Increment(ref _load);

        if (_owner != owner || _isWaiting) Message = string.Empty;
        _isWaiting = false;

        if (!shown)
        {
            _owner = null;
            Show([], 0);
            IsVisible = false;
            return;
        }

        _owner = owner;
        _limit = owner.Limit;

        try
        {
            var rows = await _photos.GetAsync(owner);
            if (load != _load) return;

            Show(rows.Select(row => new PhotoTile { Id = row.Id, Thumbnail = row.Thumbnail }), _limit);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"The photos of {owner} were not read: {ex}");
            if (load != _load) return;

            Show([], _limit);
        }

        IsVisible = true;
    }

    /// <summary>
    /// For an owner that does not exist yet — a happy moment being written: the pictures chosen wait
    /// in memory and nothing is kept until <see cref="KeepWaitingAsync"/>.
    /// </summary>
    public void BeginWaiting(PhotoOwnerKind kind)
    {
        Interlocked.Increment(ref _load);
        _owner = null;
        _isWaiting = true;
        _limit = PhotoRules.LimitFor(kind);
        Message = string.Empty;
        Show([], _limit);
        IsVisible = true;
    }

    /// <summary>
    /// The owner exists now: keeps the pictures that waited for it. False when the diary takes no
    /// changes (the caller has been shown why); true otherwise, also when nothing waited.
    /// </summary>
    public async Task<bool> KeepWaitingAsync(PhotoOwner owner)
    {
        if (!_isWaiting) return true;

        var waiting = Photos.Select(tile => tile.Waiting).OfType<PreparedPhoto>().ToList();
        foreach (var picture in waiting)
        {
            if (!await WriteGate.TryAsync(() => _photos.AddAsync(owner, picture))) return false;
        }

        _isWaiting = false;
        if (waiting.Count > 0) Announce(owner);
        return true;
    }

    /// <summary>Nothing to show and nobody's photos: the form the row stood on is closed.</summary>
    public void Clear()
    {
        Interlocked.Increment(ref _load);
        _owner = null;
        _isWaiting = false;
        Message = string.Empty;
        Show([], 0);
        IsVisible = false;
    }

    /// <summary>Lets the person choose pictures and keeps as many as the owner has room for.</summary>
    [RelayCommand]
    private async Task AddAsync()
    {
        if (IsBusy || !CanAdd) return;

        var owner = _owner;
        var waiting = _isWaiting;
        if (owner is null && !waiting) return;

        // A read-only diary is told so before the gallery opens, not after a picture was chosen.
        if (!_access.CanWrite)
        {
            WeakReferenceMessenger.Default.Send(new PaywallRequestedMessage(PaywallReason.WriteBlocked));
            return;
        }

        var room = _limit - Photos.Count;
        IsBusy = true;
        try
        {
            Message = string.Empty;

            PhotoPickResult picked;
            try
            {
                picked = await _source.PickAsync(room);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"The pictures were not chosen: {ex}");
                Message = AppResources.PhotosPickFailed;
                return;
            }

            // The system's own window does not always hold the limit: no more than there is room for.
            var taken = picked.Photos.Take(room).ToList();
            var failed = picked.Failed;
            var beyond = picked.LeftOut + picked.Photos.Count - taken.Count;

            if (waiting)
            {
                // The form was closed while the pictures were being chosen: they are nobody's.
                if (!_isWaiting) return;

                foreach (var picture in taken)
                {
                    if (!PhotoService.CanBeKept(picture))
                    {
                        failed++;
                        continue;
                    }

                    Photos.Add(new PhotoTile { Thumbnail = picture.Thumbnail, Waiting = picture });
                }

                Refresh();
            }
            else
            {
                var added = 0;
                foreach (var picture in taken)
                {
                    PhotoAddResult? result = null;
                    if (!await WriteGate.TryAsync(async () => result = await _photos.AddAsync(owner!.Value, picture))) break;

                    if (result?.Outcome == PhotoAddOutcome.Added) added++;
                    else if (result?.Outcome == PhotoAddOutcome.OwnerFull) beyond++;
                    else if (result?.Outcome == PhotoAddOutcome.NotAPicture) failed++;
                }

                // Kept for the owner they were chosen for, whatever the screen shows by now.
                if (_owner == owner && !_isWaiting) await ReloadAsync(owner!.Value);
                if (added > 0) Announce(owner!.Value);
            }

            Message = Describe(failed, beyond);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>A kept photo opens on the whole screen; one that still waits can only be taken back.</summary>
    [RelayCommand]
    private async Task OpenAsync(PhotoTile? tile)
    {
        if (tile is null) return;

        if (tile.IsWaiting)
        {
            var remove = await _dialogs.ShowConfirmationAsync(
                AppResources.PhotosRemoveWaitingTitle,
                AppResources.PhotosRemoveWaitingMessage,
                AppResources.DeleteConfirmYes,
                AppResources.DeleteConfirmNo);
            if (!remove) return;

            Photos.Remove(tile);
            Refresh();
            return;
        }

        await _navigation.NavigateToAsync(
            PhotoRoutes.Viewer,
            new Dictionary<string, object> { [PhotoRoutes.PhotoIdParameter] = tile.Id.ToString("N") });
    }

    /// <summary>Tells whoever else shows this owner's photos that they changed; this row has read them already.</summary>
    private void Announce(PhotoOwner owner)
    {
        _announcing = true;
        try
        {
            WeakReferenceMessenger.Default.Send(new PhotosChangedMessage(owner.ToString()));
        }
        finally
        {
            _announcing = false;
        }
    }

    private async Task OnPhotosChangedAsync(PhotosChangedMessage message)
    {
        if (_announcing || _isWaiting || _owner is not { } owner || owner.ToString() != message.Owner) return;

        await ReloadAsync(owner);
    }

    private async Task ReloadAsync(PhotoOwner owner)
    {
        var load = Interlocked.Increment(ref _load);
        try
        {
            var rows = await _photos.GetAsync(owner);
            if (load != _load) return;

            Show(rows.Select(row => new PhotoTile { Id = row.Id, Thumbnail = row.Thumbnail }), _limit);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"The photos of {owner} were not read again: {ex}");
        }
    }

    private void Show(IEnumerable<PhotoTile> tiles, int limit)
    {
        // Only what differs is touched: a row read again with the same photos does not blink. The
        // pictures are compared too: a photo keeps its id when another picture is put in its place.
        var shown = tiles.ToList();
        if (!shown.Select(tile => tile.Id).SequenceEqual(Photos.Select(tile => tile.Id))
            || Photos.Any(tile => tile.IsWaiting)
            || !shown.Zip(Photos, (now, before) => now.Thumbnail.AsSpan().SequenceEqual(before.Thumbnail)).All(same => same))
        {
            Photos.Clear();
            foreach (var tile in shown) Photos.Add(tile);
        }

        _limit = limit;
        Refresh();
    }

    private void Refresh()
    {
        HasPhotos = Photos.Count > 0;
        CanAdd = Photos.Count < _limit;
        CountText = _limit > 1 && Photos.Count > 0
            ? string.Format(CultureInfo.CurrentCulture, AppResources.PhotosCountFormat, Photos.Count, _limit)
            : string.Empty;
    }

    private static string Describe(int failed, int beyond)
    {
        if (failed == 1) return AppResources.PhotosAddFailedOne;
        if (failed > 1) return string.Format(CultureInfo.CurrentCulture, AppResources.PhotosAddFailedManyFormat, failed);
        return beyond > 0 ? AppResources.PhotosNoMoreRoom : string.Empty;
    }
}
