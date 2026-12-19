using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Diarion.Services.Workouts;

/// <summary>Where the poses for the watch go: the line to the Apple Watch app on iOS, nowhere elsewhere.</summary>
public interface IWatchPoseSink
{
    /// <summary>True when a watch with the app on it is paired with this phone: only then are poses worth drawing.</summary>
    bool IsWatchThere { get; }

    /// <summary>The pack of poses the watch says it holds, by the pack's name; null when it holds none or has not said.</summary>
    string? PackOnWatch { get; }

    /// <summary>
    /// Hands a pack to the system, which carries it to the watch when the watch is there to take
    /// it. False when it could not be handed over now.
    /// </summary>
    bool Send(string file, string pack);
}

/// <summary>The sink of a platform without a watch.</summary>
public sealed class NullWatchPoseSink : IWatchPoseSink
{
    public bool IsWatchThere => false;

    public string? PackOnWatch => null;

    public bool Send(string file, string pack) => false;
}

/// <summary>What a pack of poses holds: its name and the pictures (PNG) by exercise.</summary>
public sealed record WatchPoseSet(string Pack, IReadOnlyDictionary<string, byte[]> Pictures);

/// <summary>
/// The poses for the watch as one file (spec 22, D12), version 1. Two lines of text and then the
/// pictures, end to end:
/// <code>
/// DIARION-POSES 1
/// {"pack":"…","pictures":[{"id":"plank","length":812},{"id":"squat","length":790}]}
/// …the bytes of plank.png, then of squat.png…
/// </code>
/// One file and not a hundred: the watch gets the whole set or none of it, and replaces what it
/// had in one move. The watch reads it with <c>PosePack</c> of DiarionWatchCore; the two are held
/// to the same example in <c>Diarion.Tests/Fixtures/watch-messages</c>.
/// </summary>
public static class WatchPosePack
{
    public const string Header = "DIARION-POSES 1";

    /// <summary>The key the pack's name goes under beside the file, on its way to the watch.</summary>
    public const string MetadataKey = "pack";

    /// <summary>The key under which the watch says which pack it holds.</summary>
    public const string ContextKey = "poses";

    /// <summary>The pack as bytes, its pictures in the order of their exercises' ids, so that the same set always gives the same file.</summary>
    public static byte[] Write(string pack, IReadOnlyDictionary<string, byte[]> pictures)
    {
        ArgumentNullException.ThrowIfNull(pack);
        ArgumentNullException.ThrowIfNull(pictures);

        var ordered = pictures
            .Where(picture => picture.Value.Length > 0)
            .OrderBy(picture => picture.Key, StringComparer.Ordinal)
            .ToList();

        using var file = new MemoryStream();
        file.Write(Encoding.ASCII.GetBytes(Header + "\n"));
        using (var index = new Utf8JsonWriter(file))
        {
            index.WriteStartObject();
            index.WriteString("pack", pack);
            index.WriteStartArray("pictures");
            foreach (var (id, picture) in ordered)
            {
                index.WriteStartObject();
                index.WriteString("id", id);
                index.WriteNumber("length", picture.Length);
                index.WriteEndObject();
            }

            index.WriteEndArray();
            index.WriteEndObject();
        }

        file.WriteByte((byte)'\n');
        foreach (var (_, picture) in ordered)
        {
            file.Write(picture);
        }

        return file.ToArray();
    }

    /// <summary>What a pack holds; null for bytes that are not a pack of this version, or one cut short.</summary>
    public static WatchPoseSet? Read(byte[]? file)
    {
        if (file is null) return null;

        var firstEnd = Array.IndexOf(file, (byte)'\n');
        if (firstEnd < 0 || Encoding.ASCII.GetString(file, 0, firstEnd) != Header) return null;

        var secondEnd = Array.IndexOf(file, (byte)'\n', firstEnd + 1);
        if (secondEnd < 0) return null;

        try
        {
            using var index = JsonDocument.Parse(file.AsMemory(firstEnd + 1, secondEnd - firstEnd - 1));
            if (index.RootElement.ValueKind != JsonValueKind.Object
                || !index.RootElement.TryGetProperty("pack", out var pack) || pack.ValueKind != JsonValueKind.String
                || !index.RootElement.TryGetProperty("pictures", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var pictures = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var at = secondEnd + 1;
            foreach (var entry in list.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object
                    || !entry.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String
                    || !entry.TryGetProperty("length", out var length) || length.ValueKind != JsonValueKind.Number
                    || !length.TryGetInt32(out var bytes)
                    || bytes <= 0 || bytes > file.Length - at)
                {
                    return null;
                }

                pictures[id.GetString()!] = file.AsSpan(at, bytes).ToArray();
                at += bytes;
            }

            return new WatchPoseSet(pack.GetString()!, pictures);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// What the watch shows of an exercise between the countdowns at its two ends (spec 22, D12): a
/// film of the person's own figure in the person's own colours (D17) doing the movement. The watch
/// app ships with the films of the figure as it is before a person changes anything, so that the
/// movement is there without the phone (<c>native/watch-app/DiarionWatch/Films</c>); these are the
/// person's own, shown in their place. The phone draws the films (<see cref="WatchFilm"/>) with the page that
/// draws the list's pictures, on black and at the watch's size, keeps them in its cache, and hands
/// them to the watch as one pack. (They were still poses at first, hence the names here.)
/// <para>
/// The watch says which pack it holds. A pack is named by everything that makes it what it is (the
/// build, the look and which exercises are in it), so the phone sends one only when the watch does
/// not hold exactly that: after a change of colour, after an update that brought new exercises, on
/// a watch that has just got the app. With no watch there is nothing to draw and nothing is drawn.
/// </para>
/// </summary>
public sealed class WatchPoses
{
    /// <summary>The side of a frame in pixels: the film stands about a hundred points wide on a watch of two pixels a point.</summary>
    public const int Pixels = 200;

    /// <summary>What the poses are drawn on: the watch's screen is black whatever the phone's theme.</summary>
    public const string Background = "#000000";

    private const string PackFile = "poses.bin";

    private readonly IExercisePictureStore _store;
    private readonly IWatchPoseSink _sink;
    private readonly IWorkoutCatalog _catalog;
    private readonly string _folder;
    private readonly string _stamp;
    private string? _handedOver;

    /// <param name="store">A store of its own: the phone's lists keep the pictures of one look, and these are of another.</param>
    /// <param name="folder">Where the pack is written before it is handed over.</param>
    /// <param name="stamp">The build: a new one may bring a figure that moves differently.</param>
    public WatchPoses(IExercisePictureStore store, IWatchPoseSink sink, IWorkoutCatalog catalog, string folder, string stamp)
    {
        if (string.IsNullOrWhiteSpace(folder)) throw new ArgumentException("A folder is needed.", nameof(folder));

        _store = store;
        _sink = sink;
        _catalog = catalog;
        _folder = folder;
        _stamp = stamp ?? string.Empty;
    }

    /// <summary>
    /// The style of what is drawn as the look's text has it: what it stands on, how large, and that
    /// it is films. A watch that holds the still poses of an earlier build is sent the films.
    /// </summary>
    public static string Style => $"{Background}/{Pixels}/film";

    /// <summary>
    /// The exercises whose pose is still to be drawn for this look. Empty without a watch, and
    /// once every exercise the figure can show has one.
    /// </summary>
    public IReadOnlyList<string> ToDraw(string look)
    {
        if (!_sink.IsWatchThere) return [];

        var kept = _store.Find(look, Shown());
        return Shown().Where(id => !kept.ContainsKey(id)).ToList();
    }

    /// <summary>Keeps poses just drawn (PNG, by exercise).</summary>
    public async Task KeepAsync(string look, IReadOnlyDictionary<string, byte[]> pictures)
    {
        if (pictures.Count == 0) return;

        await _store.SaveAsync(look, pictures).ConfigureAwait(false);
    }

    /// <summary>
    /// Packs the poses that are kept and hands the pack over, unless the watch holds exactly that
    /// pack already or it was handed over since the app started. Called when the drawing is done
    /// for now. Never throws: a watch without poses shows the countdown as before.
    /// </summary>
    /// <returns>True when a pack was handed over.</returns>
    public async Task<bool> SendAsync(string look)
    {
        try
        {
            if (!_sink.IsWatchThere) return false;

            var kept = _store.Find(look, Shown());
            if (kept.Count == 0) return false;

            var pack = PackName(look, kept.Keys);
            if (pack == _sink.PackOnWatch || pack == _handedOver) return false;

            var pictures = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var (id, file) in kept)
            {
                pictures[id] = await File.ReadAllBytesAsync(file).ConfigureAwait(false);
            }

            Directory.CreateDirectory(_folder);
            var path = Path.Combine(_folder, PackFile);
            var draft = path + ".part";
            await File.WriteAllBytesAsync(draft, WatchPosePack.Write(pack, pictures)).ConfigureAwait(false);
            File.Move(draft, path, overwrite: true);

            if (!_sink.Send(path, pack)) return false;

            _handedOver = pack;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // No room, or the cache was cleared under us: the next visit tries again.
            return false;
        }
    }

    /// <summary>
    /// The name of a pack: the build, the look and the exercises in it, as a short hash. Two packs
    /// of one name hold the same pictures.
    /// </summary>
    public string PackName(string look, IEnumerable<string> exercises)
    {
        var text = string.Join('\n', new[] { _stamp, look }.Concat(exercises.OrderBy(id => id, StringComparer.Ordinal)));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0, 8).ToLowerInvariant();
    }

    /// <summary>The exercises the figure can show: only they have a pose.</summary>
    private List<string> Shown() => _catalog.Exercises.Where(exercise => exercise.Animated).Select(exercise => exercise.Id).ToList();
}
