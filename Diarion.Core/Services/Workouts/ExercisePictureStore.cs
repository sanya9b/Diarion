using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Diarion.Services.Workouts;

/// <summary>
/// <see cref="IExercisePictureStore"/> over a folder of the app's cache: <c>{folder}/{stamp}/{look}/{exercise}.png</c>.
/// <para>
/// The stamp is the build of the app. A new build may bring a figure that moves differently, and a
/// picture of the old movement under the new one would be wrong, so pictures never outlive the build
/// that drew them. The look is a hash of the look's text: a folder name of a fixed length, whatever
/// the colours are written like.
/// </para>
/// <para>
/// A file, once written, is never written again with other content: its path says everything that
/// makes the picture what it is. Image caches that go by the path therefore never show a stale one.
/// </para>
/// </summary>
public sealed partial class ExercisePictureStore : IExercisePictureStore
{
    private const string Extension = ".png";

    private readonly string _folder;
    private readonly string _stamp;

    public ExercisePictureStore(string folder, string stamp)
    {
        if (string.IsNullOrWhiteSpace(folder)) throw new ArgumentException("A folder is needed.", nameof(folder));

        _folder = folder;
        _stamp = Name().IsMatch(stamp ?? string.Empty) ? stamp! : "0";
    }

    public IReadOnlyDictionary<string, string> Find(string look, IEnumerable<string> exerciseIds)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        var folder = FolderOf(look);

        try
        {
            foreach (var id in exerciseIds)
            {
                if (!Name().IsMatch(id)) continue;

                var file = Path.Combine(folder, id + Extension);
                if (File.Exists(file)) found[id] = file;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A cache that cannot be read is an empty cache.
        }

        return found;
    }

    public async Task<IReadOnlyDictionary<string, string>> SaveAsync(string look, IReadOnlyDictionary<string, byte[]> pictures)
    {
        var saved = new Dictionary<string, string>(StringComparer.Ordinal);
        var folder = FolderOf(look);

        try
        {
            Directory.CreateDirectory(folder);
            DropOthers(folder);

            foreach (var (id, picture) in pictures)
            {
                if (!Name().IsMatch(id) || picture.Length == 0) continue;

                // Written beside its place and moved into it: a picture half written when the app
                // was closed would otherwise be found the next time and shown broken.
                var file = Path.Combine(folder, id + Extension);
                var draft = file + ".part";
                await File.WriteAllBytesAsync(draft, picture).ConfigureAwait(false);
                File.Move(draft, file, overwrite: true);
                saved[id] = file;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // No room, or no right to write: what was written so far is the answer.
        }

        return saved;
    }

    private string FolderOf(string look)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(look ?? string.Empty));
        return Path.Combine(_folder, _stamp, Convert.ToHexString(hash, 0, 8).ToLowerInvariant());
    }

    /// <summary>Removes the pictures of other builds and of other looks; failing to is not worth a word.</summary>
    private void DropOthers(string keep)
    {
        var stamp = Path.Combine(_folder, _stamp);

        foreach (var other in Directory.EnumerateDirectories(_folder))
        {
            if (!SamePath(other, stamp)) TryDelete(other);
        }

        foreach (var other in Directory.EnumerateDirectories(stamp))
        {
            if (!SamePath(other, keep)) TryDelete(other);
        }
    }

    private static bool SamePath(string one, string other) =>
        string.Equals(Path.GetFullPath(one).TrimEnd(Path.DirectorySeparatorChar),
            Path.GetFullPath(other).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);

    private static void TryDelete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // It stays until the next time.
        }
    }

    /// <summary>What may become a file or folder name here: exercise ids as the catalogue writes them, and build numbers.</summary>
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_.-]{0,39}$")]
    private static partial Regex Name();
}
