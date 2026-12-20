using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Services.Photos;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Graphics.Platform;
using Microsoft.Maui.Media;
using Microsoft.Maui.Storage;

namespace Diarion.Services;

/// <summary>
/// Pictures from the system's own window for choosing photos (spec 24, step E). That window hands
/// over only what the person chose, so the app asks for no access to the gallery: no permission on
/// Android, no usage text on iOS.
/// <para>
/// The window is asked to scale the pictures down, turn them upright and drop their metadata. What
/// it really did is not taken on trust: <see cref="PhotoPreparation"/> checks every picture and
/// encodes anew what is not yet what the diary keeps, and the photo service strips the metadata
/// once more whatever arrived.
/// </para>
/// </summary>
public class MauiPhotoSource : IPhotoSource
{
    /// <summary>
    /// What this platform's encoder does with a picture that lies on its side: iOS draws it upright
    /// or writes the note to turn it; Android and Windows give the pixels as they lay, without the note.
    /// </summary>
#if IOS || MACCATALYST
    private const bool EncoderTurnsUpright = true;
#else
    private const bool EncoderTurnsUpright = false;
#endif

    public async Task<PhotoPickResult> PickAsync(int limit)
    {
        if (limit <= 0) return PhotoPickResult.Nothing;

        var chosen = await MainThread.InvokeOnMainThreadAsync(() => MediaPicker.Default.PickPhotosAsync(new MediaPickerOptions
        {
            SelectionLimit = limit,
            MaximumWidth = PhotoRules.MaxSide,
            MaximumHeight = PhotoRules.MaxSide,
            CompressionQuality = PhotoRules.ImageQuality,
            RotateImage = true,
            PreserveMetaData = false,
        }));

        if (chosen is null || chosen.Count == 0) return PhotoPickResult.Nothing;

        // Not every window holds the limit: what was chosen beyond it is not even read.
        var photos = new List<PreparedPhoto>();
        var failed = 0;
        foreach (var file in chosen.Take(limit))
        {
            var prepared = await Task.Run(() => PrepareAsync(file));
            if (prepared is null) failed++;
            else photos.Add(prepared);
        }

        return new PhotoPickResult(photos, failed, Math.Max(0, chosen.Count - limit));
    }

    private static async Task<PreparedPhoto?> PrepareAsync(FileResult file)
    {
        try
        {
            byte[] picked;
            await using (var stream = await file.OpenReadAsync())
            using (var memory = new MemoryStream())
            {
                await stream.CopyToAsync(memory);
                picked = memory.ToArray();
            }

            return PhotoPreparation.Prepare(picked, Encode, EncoderTurnsUpright);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"A chosen picture was not read: {ex}");
            return null;
        }
    }

    /// <summary>Any picture the platform reads, as a JPEG no longer than <paramref name="maxSide"/> on its longer side.</summary>
    private static byte[]? Encode(byte[] picture, int maxSide, int quality)
    {
        using var source = new MemoryStream(picture);
        using var image = PlatformImage.FromStream(source, ImageFormat.Jpeg);
        if (image is null || image.Width <= 0 || image.Height <= 0) return null;

        using var output = new MemoryStream();
        if (Math.Max(image.Width, image.Height) > maxSide)
        {
            using var smaller = image.Downsize(maxSide, disposeOriginal: false);
            smaller.Save(output, ImageFormat.Jpeg, quality / 100f);
        }
        else
        {
            image.Save(output, ImageFormat.Jpeg, quality / 100f);
        }

        return output.ToArray();
    }
}
