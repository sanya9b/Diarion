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
/// One photo on the whole screen (spec 24, step E): the picture itself, read only here, and the one
/// thing that can be done with it — deleting it. The same screen for a photo of any owner.
/// </summary>
public partial class PhotoViewerViewModel : ObservableObject
{
    private readonly IPhotoService _photos;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;

    private Photo? _photo;

    public PhotoViewerViewModel(IPhotoService photos, INavigationService navigation, IDialogService dialogs)
    {
        _photos = photos;
        _navigation = navigation;
        _dialogs = dialogs;
    }

    /// <summary>The picture, a JPEG; null until it is read and when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImage))]
    private byte[]? _image;

    public bool HasImage => Image is not null;

    /// <summary>True when the photo asked for is not in the diary (deleted meanwhile, or a wrong id).</summary>
    [ObservableProperty]
    private bool _isMissing;

    /// <summary>Reads the photo with this id. Never throws: a photo that cannot be read is a missing one.</summary>
    public async Task LoadAsync(string? photoId)
    {
        _photo = null;
        Image = null;
        IsMissing = false;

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
