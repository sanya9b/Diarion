using System;
using System.Globalization;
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

/// <summary>
/// One photo on the whole screen (spec 24, steps E and F): the picture itself, read only here,
/// and the two things that can be done with it — putting another picture in its place and
/// deleting it. The same screen for a photo of any owner.
/// </summary>
public partial class PhotoViewerViewModel : ObservableObject
{
    private readonly IPhotoService _photos;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly IPhotoSource? _source;
    private readonly IAccessGuard _access;

    private Photo? _photo;

    public PhotoViewerViewModel(
        IPhotoService photos,
        INavigationService navigation,
        IDialogService dialogs,
        IPhotoSource? source = null,
        IAccessGuard? access = null)
    {
        _photos = photos;
        _navigation = navigation;
        _dialogs = dialogs;
        _source = source;
        _access = access ?? AccessGuard.Unrestricted;
    }

    /// <summary>The picture, a JPEG; null until it is read and when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImage))]
    [NotifyPropertyChangedFor(nameof(CanReplace))]
    private byte[]? _image;

    public bool HasImage => Image is not null;

    /// <summary>True when another picture can be put in this photo's place.</summary>
    public bool CanReplace => HasImage && _source is not null;

    /// <summary>True while another picture is being asked for and kept.</summary>
    [ObservableProperty]
    private bool _isBusy;

    /// <summary>What went wrong with the picture meant to replace this one; empty when nothing did.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string _message = string.Empty;

    public bool HasMessage => Message.Length > 0;

    /// <summary>True when the photo asked for is not in the diary (deleted meanwhile, or a wrong id).</summary>
    [ObservableProperty]
    private bool _isMissing;

    /// <summary>Reads the photo with this id. Never throws: a photo that cannot be read is a missing one.</summary>
    public async Task LoadAsync(string? photoId)
    {
        _photo = null;
        Image = null;
        IsMissing = false;
        Message = string.Empty;

        if (!Guid.TryParse(photoId, CultureInfo.InvariantCulture, out var id))
        {
            IsMissing = true;
            return;
        }

        try
        {
            var photo = await _photos.FindAsync(id);
            var image = photo is null ? null : await _photos.GetImageAsync(id);
            if (photo is null || image is null)
            {
                IsMissing = true;
                return;
            }

            _photo = photo;
            Image = image;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"The photo was not read: {ex}");
            IsMissing = true;
        }
    }

    /// <summary>
    /// Another picture in this photo's place, taken or chosen (the owner's word of 2026-12-20:
    /// «якщо відкрили можна замінити ту картинку»). The photo stays what it was — whose it is and
    /// where it stands — and this screen stays open on the new picture.
    /// </summary>
    [RelayCommand]
    private async Task ReplaceAsync()
    {
        if (IsBusy || _photo is not { } photo || _source is null) return;

        // A read-only diary is told so before the question and the camera, not after the picture.
        if (!_access.CanWrite)
        {
            WeakReferenceMessenger.Default.Send(new PaywallRequestedMessage(PaywallReason.WriteBlocked));
            return;
        }

        IsBusy = true;
        try
        {
            Message = string.Empty;

            var got = await PhotoOrigin.OneAsync(_source, _dialogs, AppResources.PhotoViewerReplace);
            if (got.Picture is not { } picture)
            {
                Message = got.Problem;
                return;
            }

            PhotoReplaceOutcome? outcome = null;
            if (!await WriteGate.TryAsync(async () => outcome = await _photos.ReplaceAsync(photo.Id, picture))) return;

            switch (outcome)
            {
                case PhotoReplaceOutcome.Replaced:
                    Image = await _photos.GetImageAsync(photo.Id) ?? Image;
                    WeakReferenceMessenger.Default.Send(new PhotosChangedMessage(photo.Owner));
                    break;

                case PhotoReplaceOutcome.Gone:
                    // Deleted from somewhere else while the new picture was being taken.
                    _photo = null;
                    Image = null;
                    IsMissing = true;
                    WeakReferenceMessenger.Default.Send(new PhotosChangedMessage(photo.Owner));
                    break;

                default:
                    Message = AppResources.PhotosAddFailedOne;
                    break;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"The photo was not replaced: {ex}");
            Message = AppResources.PhotosAddFailedOne;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (_photo is not { } photo) return;

        var confirm = await _dialogs.ShowConfirmationAsync(
            AppResources.PhotoDeleteConfirmTitle,
            AppResources.PhotoDeleteConfirmMessage,
            AppResources.DeleteConfirmYes,
            AppResources.DeleteConfirmNo);
        if (!confirm) return;

        if (!await WriteGate.TryAsync(() => _photos.DeleteAsync(photo.Id))) return;

        _photo = null;
        WeakReferenceMessenger.Default.Send(new PhotosChangedMessage(photo.Owner));
        await _navigation.NavigateBackAsync();
    }

    [RelayCommand]
    private Task CloseAsync() => _navigation.NavigateBackAsync();
}
