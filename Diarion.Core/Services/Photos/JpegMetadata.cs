using System;
using System.IO;

namespace Diarion.Services.Photos;

/// <summary>
/// Reads a JPEG's structure without decoding it (spec 24, step E): takes out everything that says
/// where, when and with what the picture was taken, and reads its size. Pure.
/// <para>
/// A photo from a phone carries the place it was taken at (EXIF GPS), the camera, the time, sometimes
/// a caption or a name (XMP, IPTC), and some carry a short video after the picture. The diary keeps
/// the picture and none of that: a copy of the diary may travel to iCloud or be handed to someone.
/// Whatever prepared the picture, what is kept goes through <see cref="Strip"/> first.
/// </para>
/// <para>
/// One thing of the EXIF block is kept, as a block of its own with nothing else in it: which way up
/// the picture stands. A phone held upright writes a picture lying on its side and a note to turn
/// it; without the note the photo would lie on its side in the diary.
/// </para>
/// </summary>
public static class JpegMetadata
{
    private const byte Marker = 0xFF;
    private const byte Soi = 0xD8, Eoi = 0xD9, Sos = 0xDA, Com = 0xFE, Tem = 0x01;
    private const byte App0 = 0xE0, App1 = 0xE1, App2 = 0xE2, App14 = 0xEE, App15 = 0xEF;

    /// <summary>The EXIF tag that says which way up the picture stands, and the value for "as it is".</summary>
    private const int OrientationTag = 0x0112, Upright = 1;

    private static readonly byte[] IccProfile = "ICC_PROFILE\0"u8.ToArray();
    private static readonly byte[] ExifHeader = "Exif\0\0"u8.ToArray();

    /// <summary>
    /// The same picture, pixel for pixel, without its metadata: no EXIF, XMP, IPTC, comments or
    /// maker's blocks, and nothing after the end of the picture. Kept are the blocks the colours
    /// depend on (JFIF, a colour profile, Adobe's colour marker) and which way up the picture
    /// stands. Null for bytes that are not a whole JPEG: such a thing is not kept at all.
    /// </summary>
    public static byte[]? Strip(byte[]? jpeg) => Rebuild(jpeg, ReadOrientation(jpeg));

    /// <summary>
    /// <see cref="Strip"/>, with the way up given from outside: for a picture encoded anew by
    /// something that kept the pixels as they lay and dropped the note to turn them.
    /// </summary>
    public static byte[]? WithOrientation(byte[]? jpeg, int orientation) => Rebuild(jpeg, orientation);

    /// <summary>
    /// Which way up the picture stands: the EXIF orientation, 1 to 8. 1, "as it is", when the
    /// picture does not say or is no JPEG.
    /// </summary>
    public static int ReadOrientation(byte[]? jpeg)
    {
        if (jpeg is null || jpeg.Length < 4 || jpeg[0] != Marker || jpeg[1] != Soi) return Upright;

        var at = 2;
        while (TryReadMarker(jpeg, ref at, out var marker))
        {
            if (marker == Eoi || marker == Sos) return Upright;
            if (IsBare(marker)) continue;
            if (!TryReadLength(jpeg, at, out var length)) return Upright;

            if (marker == App1 && StartsWith(jpeg, at + 2, length - 2, ExifHeader))
            {
                return OrientationOf(jpeg.AsSpan(at + 2 + ExifHeader.Length, length - 2 - ExifHeader.Length));
            }

            at += length;
        }

        return Upright;
    }

    /// <summary>True when the picture as shown is as wide as its pixels are tall: it lies on its side.</summary>
    public static bool LiesOnItsSide(int orientation) => orientation is >= 5 and <= 8;

    /// <summary>Reads the orientation out of an EXIF block (a small TIFF file); 1 for anything unexpected.</summary>
    private static int OrientationOf(ReadOnlySpan<byte> tiff)
    {
        if (tiff.Length < 8) return Upright;

        bool little;
        if (tiff[0] == (byte)'I' && tiff[1] == (byte)'I') little = true;
        else if (tiff[0] == (byte)'M' && tiff[1] == (byte)'M') little = false;
        else return Upright;

        if (Number(tiff, 2, 2, little) != 42) return Upright;

        var directory = Number(tiff, 4, 4, little);
        if (directory < 8 || directory > tiff.Length - 2) return Upright;

        var entries = (int)Number(tiff, (int)directory, 2, little);
        for (var i = 0; i < entries; i++)
        {
            // tag(2) type(2) count(4) value(4)
            var entry = directory + 2 + (i * 12L);
            if (entry + 12 > tiff.Length) return Upright;

            if (Number(tiff, (int)entry, 2, little) != OrientationTag) continue;

            var value = (int)Number(tiff, (int)entry + 8, 2, little);
            var isShort = Number(tiff, (int)entry + 2, 2, little) == 3;
            return isShort && value is >= 1 and <= 8 ? value : Upright;
        }

        return Upright;
    }

    private static long Number(ReadOnlySpan<byte> bytes, int at, int size, bool little)
    {
        long value = 0;
        for (var i = 0; i < size; i++)
        {
            value = (value << 8) | bytes[little ? at + size - 1 - i : at + i];
        }

        return value;
    }

    /// <summary>An EXIF block that holds the orientation and nothing else.</summary>
    private static byte[] OrientationBlock(int orientation) =>
    [
        Marker, App1, 0x00, 0x22,
        (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
        (byte)'I', (byte)'I', 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00,
        0x01, 0x00,
        0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, (byte)orientation, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00,
    ];

    private static byte[]? Rebuild(byte[]? jpeg, int orientation)
    {
        if (jpeg is null || jpeg.Length < 4 || jpeg[0] != Marker || jpeg[1] != Soi) return null;

        using var clean = new MemoryStream(jpeg.Length);
        clean.WriteByte(Marker);
        clean.WriteByte(Soi);

        // "As it is" needs no saying.
        var turn = orientation is > Upright and <= 8 ? OrientationBlock(orientation) : null;

        var at = 2;
        while (TryReadMarker(jpeg, ref at, out var marker))
        {
            // The way up goes right after JFIF's own block, which has to stay first.
            if (turn is not null && marker != App0)
            {
                clean.Write(turn, 0, turn.Length);
                turn = null;
            }

            if (marker == Eoi)
            {
                clean.WriteByte(Marker);
                clean.WriteByte(Eoi);
                return clean.ToArray();
            }

            if (IsBare(marker))
            {
                clean.WriteByte(Marker);
                clean.WriteByte(marker);
                continue;
            }

            if (!TryReadLength(jpeg, at, out var length)) return null;

            if (Keeps(marker, jpeg, at, length))
            {
                clean.WriteByte(Marker);
                clean.WriteByte(marker);
                clean.Write(jpeg, at, length);
            }

            at += length;

            // After the header of a scan come the picture's own bytes, up to the next real marker.
            if (marker == Sos)
            {
                var end = EndOfScan(jpeg, at);
                clean.Write(jpeg, at, end - at);
                at = end;
            }
        }

        // The end-of-image marker never came: the file is cut short.
        return null;
    }

    /// <summary>The size in pixels, read from the frame header; false for what is not a JPEG.</summary>
    public static bool TryReadSize(byte[]? jpeg, out int width, out int height)
    {
        width = height = 0;
        if (jpeg is null || jpeg.Length < 4 || jpeg[0] != Marker || jpeg[1] != Soi) return false;

        var at = 2;
        while (TryReadMarker(jpeg, ref at, out var marker))
        {
            if (marker == Eoi) return false;
            if (IsBare(marker)) continue;
            if (!TryReadLength(jpeg, at, out var length)) return false;

            if (IsFrameHeader(marker))
            {
                // length(2) precision(1) height(2) width(2)
                if (length < 7) return false;
                height = (jpeg[at + 3] << 8) | jpeg[at + 4];
                width = (jpeg[at + 5] << 8) | jpeg[at + 6];
                return width > 0 && height > 0;
            }

            at += length;
            if (marker == Sos) at = EndOfScan(jpeg, at);
        }

        return false;
    }

    /// <summary>Steps over fill bytes to the next marker; false at the end of the bytes.</summary>
    private static bool TryReadMarker(byte[] jpeg, ref int at, out byte marker)
    {
        marker = 0;
        if (at >= jpeg.Length || jpeg[at] != Marker) return false;

        // A marker may be preceded by any number of 0xFF fill bytes.
        while (at < jpeg.Length && jpeg[at] == Marker) at++;
        if (at >= jpeg.Length) return false;

        marker = jpeg[at++];
        return marker != 0x00;
    }

    /// <summary>The length of a segment, its own two bytes included; false when it runs past the end.</summary>
    private static bool TryReadLength(byte[] jpeg, int at, out int length)
    {
        length = 0;
        if (at + 2 > jpeg.Length) return false;

        length = (jpeg[at] << 8) | jpeg[at + 1];
        return length >= 2 && at + length <= jpeg.Length;
    }

    /// <summary>Markers that stand alone, with no length after them.</summary>
    private static bool IsBare(byte marker) => marker == Tem || (marker >= 0xD0 && marker <= 0xD8);

    /// <summary>SOF0 to SOF15, without the three that are not frame headers (DHT, JPG, DAC).</summary>
    private static bool IsFrameHeader(byte marker)
        => marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC;

    private static bool Keeps(byte marker, byte[] jpeg, int at, int length)
    {
        if (marker == Com) return false;
        if (marker < App0 || marker > App15) return true;

        // Application blocks: only the three the colours depend on.
        if (marker == App0 || marker == App14) return true;
        return marker == App2 && StartsWith(jpeg, at + 2, length - 2, IccProfile);
    }

    private static bool StartsWith(byte[] jpeg, int at, int available, byte[] prefix)
        => available >= prefix.Length && jpeg.AsSpan(at, prefix.Length).SequenceEqual(prefix);

    /// <summary>
    /// Where the bytes of a scan end: at the first marker that is not a stuffed zero or a restart
    /// marker. At the end of the bytes when there is none (then the caller finds the file cut short).
    /// </summary>
    private static int EndOfScan(byte[] jpeg, int at)
    {
        while (at < jpeg.Length)
        {
            if (jpeg[at] != Marker)
            {
                at++;
                continue;
            }

            if (at + 1 >= jpeg.Length) return jpeg.Length;

            var next = jpeg[at + 1];
            if (next == 0x00 || (next >= 0xD0 && next <= 0xD7))
            {
                at += 2;
                continue;
            }

            if (next == Marker)
            {
                at++;
                continue;
            }

            return at;
        }

        return jpeg.Length;
    }
}
