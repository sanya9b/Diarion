using System;
using Diarion.Models;

namespace Diarion.Services.Photos;

/// <summary>
/// Makes a chosen picture ready to be kept (spec 24, step E): decides what has to be encoded anew
/// and checks what came out. Pure: the encoding itself is the platform's and is handed in, so the
/// deciding is the same on every platform and can be tested without one.
/// </summary>
public static class PhotoPreparation
{
    /// <summary>
    /// Decodes a picture of any format the platform reads and gives it back as a JPEG no longer
    /// than <paramref name="maxSide"/> pixels on its longer side. Null when it cannot be read.
    /// </summary>
    public delegate byte[]? Encoder(byte[] picture, int maxSide, int quality);

    /// <summary>
    /// The picture and its small copy; null when the picture cannot be read.
    /// <para>
    /// <paramref name="encoderTurnsUpright"/> says what the platform's encoder does with a picture
    /// that lies on its side: true when what comes out stands upright or says itself how to turn
    /// (iOS); false when the pixels come out as they lay and the note to turn them is dropped
    /// (Android, Windows), so that the note is put back here.
    /// </para>
    /// </summary>
    public static PreparedPhoto? Prepare(byte[]? picked, Encoder encode, bool encoderTurnsUpright)
    {
        if (picked is null || picked.Length == 0) return null;

        // What the system's window handed over is usually what the diary keeps already: a JPEG
        // scaled down. Encoding it once more would only cost sharpness.
        var image = FitsAsItIs(picked)
            ? picked
            : Encoded(picked, PhotoRules.MaxSide, PhotoRules.ImageQuality, encode, encoderTurnsUpright);
        if (image is null) return null;

        var thumbnail = Encoded(image, PhotoRules.ThumbnailSide, PhotoRules.ThumbnailQuality, encode, encoderTurnsUpright);
        return thumbnail is null ? null : new PreparedPhoto(image, thumbnail);
    }

    /// <summary>True for a whole JPEG that is already no larger and no heavier than what is kept.</summary>
    public static bool FitsAsItIs(byte[] picture)
        => picture.Length <= PhotoRules.MaxImageBytes
           && JpegMetadata.TryReadSize(picture, out var width, out var height)
           && Math.Max(width, height) <= PhotoRules.MaxSide
           && JpegMetadata.Strip(picture) is not null;

    private static byte[]? Encoded(byte[] picture, int maxSide, int quality, Encoder encode, bool encoderTurnsUpright)
    {
        var orientation = JpegMetadata.ReadOrientation(picture);

        var output = encode(picture, maxSide, quality);
        if (!JpegMetadata.TryReadSize(output, out var width, out var height)) return null;

        // A platform that counts in its own units and not in pixels (three pixels to a point on a
        // phone's screen) gives a picture that many times larger than asked. Asked for as much
        // less, it gives the size wanted.
        var longer = Math.Max(width, height);
        if (longer > maxSide)
        {
            var asked = Math.Max(1, (int)((long)maxSide * maxSide / longer));
            output = encode(picture, asked, quality);
            if (!JpegMetadata.TryReadSize(output, out _, out _)) return null;
        }

        return encoderTurnsUpright ? output : JpegMetadata.WithOrientation(output, orientation);
    }
}
