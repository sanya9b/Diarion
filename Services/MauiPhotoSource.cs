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
/// Pictures from the system's own window for choosing photos (spec 24, step E) and from the camera
/// (step F). The window hands over only what the person chose, so the app asks for no access to
/// the gallery: no permission on Android, no usage text on iOS. The camera is the phone's own
/// camera app on Android (no permission either, see <c>AndroidCameraCapture</c>) and the system's
/// camera screen on iOS, which asks the person once with the text of
/// <c>NSCameraUsageDescription</c>.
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

    public bool HasCamera
    {
        get
        {
#if ANDROID
            return AndroidCameraCapture.HasCamera;
#elif IOS && !MACCATALYST
            return MediaPicker.Default.IsCaptureSupported;
#else
            return false;
#endif
        }
    }

    public async Task<PhotoPickResult> PickAsync(int limit)
    {
        if (limit <= 0) return PhotoPickResult.Nothing;

        var chosen = await MainThread.InvokeOnMainThreadAsync(() => MediaPicker.Default.PickPhotosAsync(Options(limit)));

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

    public async Task<PhotoPickResult> TakeAsync()
    {
#if ANDROID
        if (AndroidCameraCapture.HasCamera)
        {
            var shot = await MainThread.InvokeOnMainThreadAsync(AndroidCameraCapture.TakeAsync);
            if (!shot.NoCameraApp)
            {
                if (shot.Picture is null) return PhotoPickResult.Nothing;

                var picture = shot.Picture;
                return One(await Task.Run(() => Prepare(picture)));
            }
        }
#elif IOS && !MACCATALYST
        // The phone only: the camera's usage text is in the iOS Info.plist and in no other.
        if (MediaPicker.Default.IsCaptureSupported)
        {
            FileResult? file;
            try
            {
                file = await MainThread.InvokeOnMainThreadAsync(() => MediaPicker.Default.CapturePhotoAsync(Options(1)));
            }
            catch (PermissionException)
            {
                // The person said no to the camera, now or earlier: only the phone's settings undo it.
                return PhotoPickResult.Nothing with { CameraRefused = true };
            }

            if (file is null) return PhotoPickResult.Nothing;

            return One(await Task.Run(() => PrepareAsync(file)));
        }
#endif

        // No camera here (a computer, a simulator, a phone without a camera app): one picture is chosen.
        return await PickAsync(1);
    }

    private static MediaPickerOptions Options(int limit) => new()
    {
        SelectionLimit = limit,
        MaximumWidth = PhotoRules.MaxSide,
        MaximumHeight = PhotoRules.MaxSide,
        CompressionQuality = PhotoRules.ImageQuality,
        RotateImage = true,
        PreserveMetaData = false,
    };

    private static PhotoPickResult One(PreparedPhoto? prepared)
        => prepared is null
            ? new PhotoPickResult(new List<PreparedPhoto>(), 1)
            : new PhotoPickResult(new List<PreparedPhoto> { prepared }, 0);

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

            return Prepare(picked);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"A chosen picture was not read: {ex}");
            return null;
        }
    }

    private static PreparedPhoto? Prepare(byte[] picture)
    {
        try
        {
            return PhotoPreparation.Prepare(picture, Encode, EncoderTurnsUpright);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"A picture was not made ready: {ex}");
            return null;
        }
    }

#if ANDROID
    /// <summary>
    /// Any picture Android reads, as a JPEG no longer than <paramref name="maxSide"/> on its longer side.
    /// <para>
    /// A camera's picture is 12 to 50 megapixels: decoded whole it takes 50 to 200 MB of memory
    /// for a picture that is kept at 1600 pixels. So the decoder is told to skip pixels while it
    /// reads (by whole powers of two, which is all it can), and only the rest of the way down is
    /// scaled.
    /// </para>
    /// </summary>
    private static byte[]? Encode(byte[] picture, int maxSide, int quality)
    {
        var bounds = new Android.Graphics.BitmapFactory.Options { InJustDecodeBounds = true };
        Android.Graphics.BitmapFactory.DecodeByteArray(picture, 0, picture.Length, bounds);
        if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0) return null;

        var sample = 1;
        while (Math.Max(bounds.OutWidth, bounds.OutHeight) / (sample * 2) >= maxSide) sample *= 2;

        using var bitmap = Android.Graphics.BitmapFactory.DecodeByteArray(
            picture, 0, picture.Length, new Android.Graphics.BitmapFactory.Options { InSampleSize = sample });
        if (bitmap is null || bitmap.Width <= 0 || bitmap.Height <= 0) return null;

        using var output = new MemoryStream();
        var longer = Math.Max(bitmap.Width, bitmap.Height);
        if (longer > maxSide)
        {
            var scale = (double)maxSide / longer;
            using var smaller = Android.Graphics.Bitmap.CreateScaledBitmap(
                bitmap,
                Math.Max(1, (int)Math.Round(bitmap.Width * scale)),
                Math.Max(1, (int)Math.Round(bitmap.Height * scale)),
                true);
            if (smaller is null || !smaller.Compress(Android.Graphics.Bitmap.CompressFormat.Jpeg!, quality, output)) return null;
        }
        else if (!bitmap.Compress(Android.Graphics.Bitmap.CompressFormat.Jpeg!, quality, output))
        {
            return null;
        }

        return output.ToArray();
    }
#else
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
#endif
}
