using System;
using System.Globalization;
using System.Text;

namespace Diarion.Services.Workouts;

/// <summary>How a film is played: how many frames it has, how long the movement takes, and which frame is its telling moment.</summary>
public sealed record WatchFilmInfo(int Frames, int Milliseconds, int Poster, int PictureOffset);

/// <summary>
/// A film of an exercise for the watch (spec 22, D12): the movement gone through once, its frames
/// side by side in one picture (JPEG), and before the picture one line of text that says how to
/// play it:
/// <code>
/// DIARION-FILM 1 16 2000 7
/// …the bytes of the picture…
/// </code>
/// sixteen frames, two seconds for the whole movement, and frame seven (counted from nought) is the
/// moment a still picture of the exercise shows. The watch plays the frames round and round between
/// the countdowns at the two ends of an exercise.
/// <para>
/// A film is what a pack of poses holds for an exercise (<see cref="WatchPosePack"/>), where a
/// still picture used to be: the pack itself does not care what its pictures are. The watch reads
/// a film with <c>PoseFilm</c> of DiarionWatchCore; the two are held to the same example in
/// <c>Diarion.Tests/Fixtures/watch-messages</c>.
/// </para>
/// </summary>
public static class WatchFilm
{
    public const string Header = "DIARION-FILM 1";

    /// <summary>More frames than this is not a film the page draws; a number like that is a damaged line.</summary>
    public const int MostFrames = 64;

    /// <summary>A movement shorter than a tenth of a second or longer than a minute is not one.</summary>
    public const int LeastMilliseconds = 100;

    public const int MostMilliseconds = 60_000;

    /// <summary>The film as bytes; null when the numbers are not those of a film or there is no picture.</summary>
    public static byte[]? Wrap(int frames, int milliseconds, int poster, byte[]? strip)
    {
        if (strip is null || strip.Length == 0 || !Plays(frames, milliseconds, poster)) return null;

        var line = Encoding.ASCII.GetBytes(string.Create(
            CultureInfo.InvariantCulture, $"{Header} {frames} {milliseconds} {poster}\n"));
        var film = new byte[line.Length + strip.Length];
        line.CopyTo(film, 0);
        strip.CopyTo(film, line.Length);
        return film;
    }

    /// <summary>How the film is played and where its picture begins; null for bytes that are not a film.</summary>
    public static WatchFilmInfo? Read(byte[]? film)
    {
        if (film is null) return null;

        // The line is short: a film whose first hundred bytes hold no line end is not one.
        var lineEnd = Array.IndexOf(film, (byte)'\n', 0, Math.Min(film.Length, 100));
        if (lineEnd < 0 || lineEnd + 1 >= film.Length) return null;

        var line = Encoding.ASCII.GetString(film, 0, lineEnd);
        if (!line.StartsWith(Header + " ", StringComparison.Ordinal)) return null;

        var numbers = line[(Header.Length + 1)..].Split(' ');
        if (numbers.Length != 3
            || !Number(numbers[0], out var frames)
            || !Number(numbers[1], out var milliseconds)
            || !Number(numbers[2], out var poster)
            || !Plays(frames, milliseconds, poster))
        {
            return null;
        }

        return new WatchFilmInfo(frames, milliseconds, poster, lineEnd + 1);
    }

    private static bool Number(string text, out int number) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number);

    private static bool Plays(int frames, int milliseconds, int poster) =>
        frames is >= 1 and <= MostFrames
        && milliseconds is >= LeastMilliseconds and <= MostMilliseconds
        && poster >= 0 && poster < frames;
}
