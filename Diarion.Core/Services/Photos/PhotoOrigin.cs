using System;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Resources.Localization;

namespace Diarion.Services.Photos;

/// <summary>
/// One picture as the person gave it: the picture, or nothing with the words for what went wrong
/// (empty when the person simply backed out).
/// </summary>
public sealed record PhotoOriginResult(PreparedPhoto? Picture, string Problem = "");

/// <summary>
/// Gets one picture from wherever the person says (spec 24, step F; the owner's word of 2026-12-20:
/// «крім фото має бути змога вибрати з галереї фото за потреби»): on a device with a camera the
/// person is asked first — take a photo or choose one from the gallery; on a device without one
/// the gallery opens at once. The same question wherever one picture is wanted: a meal's photo,
/// another picture in a photo's place.
/// </summary>
public static class PhotoOrigin
{
    /// <summary>
    /// <paramref name="title"/> heads the question. Never throws: a camera or a window that did not
    /// open comes back as <see cref="PhotoOriginResult.Problem"/>.
    /// </summary>
    public static async Task<PhotoOriginResult> OneAsync(IPhotoSource source, IDialogService dialogs, string title)
    {
        var fromCamera = false;
        if (source.HasCamera)
        {
            var camera = AppResources.PhotosSourceCamera;
            var gallery = AppResources.PhotosSourceGallery;
            var chosen = await dialogs.ShowActionSheetAsync(title, AppResources.CancelButtonLabel, camera, gallery);

            if (chosen == camera) fromCamera = true;
            else if (chosen != gallery) return new PhotoOriginResult(null);
        }

        PhotoPickResult got;
        try
        {
            got = fromCamera ? await source.TakeAsync() : await source.PickAsync(1);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"No picture came ({(fromCamera ? "camera" : "gallery")}): {ex}");
            return new PhotoOriginResult(null, fromCamera ? AppResources.PhotosCameraFailed : AppResources.PhotosPickFailed);
        }

        if (got.CameraRefused) return new PhotoOriginResult(null, AppResources.PhotosCameraRefused);

        // The system's window does not always hold the limit of one: the first is the one.
        var picture = got.Photos.FirstOrDefault();
        return picture is not null
            ? new PhotoOriginResult(picture)
            : new PhotoOriginResult(null, got.Failed > 0 ? AppResources.PhotosAddFailedOne : string.Empty);
    }
}
