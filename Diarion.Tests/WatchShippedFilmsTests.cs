using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The films that ship inside the Apple Watch app (spec 22, D12):
/// <c>native/watch-app/DiarionWatch/Films/exercise-films.bin</c>, a pack like the one the phone
/// sends (<see cref="WatchPosePack"/>), of the figure as it is before a person changes anything.
/// With it the watch shows every exercise being done from its first launch; the person's own
/// figure, once the phone has sent it, stands in its place.
/// <para>
/// The file is drawn by the app itself and committed, so it goes stale when the catalogue gains an
/// exercise or the figure's model changes, motions and all: these tests say so. To draw it anew,
/// on Windows: build Debug, start Diarion.exe with <c>DIARION_SANDBOX_DIR</c> set to an empty
/// folder, <c>DIARION_SANDBOX_WATCH=1</c> and <c>DIARION_OPEN_FIGURE=workouts</c> (the workouts
/// screen is then the whole window, so nobody has to click their way to it, and the window may
/// stand behind others), wait until <c>watch-poses.bin</c> appears in that folder (about a
/// minute), copy it over the file named above, and put the model's new SHA-256 into
/// <c>native/watch-app/films-drawn-from.txt</c>. A fresh sandbox has the figure and the colours
/// nobody has chosen yet, which is what ships, and keeps the films it draws in its own folder: an
/// empty folder always draws them anew. Films of movements that did not change come out byte for
/// byte as they were, so the difference of the two packs shows what was drawn anew.
/// </para>
/// </summary>
public class WatchShippedFilmsTests
{
    private const string HowTo = "draw the films anew: see the summary of WatchShippedFilmsTests";

    private static readonly string Root = FindRoot();
    private static readonly string PackFile = Path.Combine(Root, "native", "watch-app", "DiarionWatch", "Films", "exercise-films.bin");
    private static readonly string DrawnFromFile = Path.Combine(Root, "native", "watch-app", "films-drawn-from.txt");
    private static readonly string FigureFolder = Path.Combine(Root, "Resources", "Raw", "figure");

    private static readonly Lazy<WatchPoseSet?> Pack = new(() => WatchPosePack.Read(File.ReadAllBytes(PackFile)));

    private static IReadOnlyDictionary<string, byte[]> Films()
    {
        Pack.Value.Should().NotBeNull("the file is a pack the watch reads");
        return Pack.Value!.Pictures;
    }

    [Fact]
    public void ThePack_HoldsAFilmOfEveryExerciseThatMoves()
    {
        var moving = WorkoutCatalog.LoadEmbedded().Exercises.Where(exercise => exercise.Animated).Select(exercise => exercise.Id);

        moving.Where(id => !Films().ContainsKey(id))
            .Should().BeEmpty("the watch shows a figure doing every exercise without waiting for the phone; " + HowTo);
    }

    [Fact]
    public void ThePack_HoldsNothingTheCatalogueDoesNotName()
    {
        var known = WorkoutCatalog.LoadEmbedded().Exercises.Select(exercise => exercise.Id).ToHashSet(StringComparer.Ordinal);

        Films().Keys.Where(id => !known.Contains(id))
            .Should().BeEmpty("a film of an exercise that is gone is weight the watch app carries for nothing; " + HowTo);
    }

    [Fact]
    public void EveryFilm_IsOneTheWatchPlays()
    {
        foreach (var (id, film) in Films())
        {
            var info = WatchFilm.Read(film);
            info.Should().NotBeNull("{0} is a film, not a still picture", id);

            var (width, height) = JpegSize(film, info!.PictureOffset);
            height.Should().Be(WatchPoses.Pixels, "the frames of {0} are of the watch's size", id);
            width.Should().Be(info.Frames * height, "the watch cuts the picture of {0} into {1} square frames", id, info.Frames);
        }
    }

    [Fact]
    public void EveryFilm_HasTheFramesAMovementFlowsWith()
    {
        // The page draws thirty frames for a second of a movement, no fewer than twelve and no
        // more than a film holds (FILM_RATE, FILM_LEAST and FILM_MOST of tools/figure/web/src/viewer.js).
        // A pack drawn before that, at eight a second and twenty-four at most, stepped on the
        // watch like a slide show (the owner's word, 2026-12-11). The length here is the film's
        // own, rounded to the millisecond, so a frame either way is the same film.
        foreach (var (id, film) in Films())
        {
            var info = WatchFilm.Read(film)!;
            var expected = Math.Clamp(
                (int)Math.Round(info.Milliseconds / 1000.0 * 30, MidpointRounding.AwayFromZero), 12, WatchFilm.MostFrames);

            info.Frames.Should().BeInRange(expected - 1, expected + 1,
                "{0} takes {1} ms, and a film has thirty frames for a second of it, up to the most a film holds; {2}",
                id, info.Milliseconds, HowTo);
        }
    }

    [Fact]
    public void TheFilms_WereDrawnFromTheFigureAsItIsNow()
    {
        var drawnFrom = File.ReadAllLines(DrawnFromFile)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToList();

        drawnFrom.Should().NotBeEmpty();
        drawnFrom.Should().OnlyContain(parts => parts.Length == 2, "a line is a file of Resources/Raw/figure and its SHA-256");

        foreach (var parts in drawnFrom)
        {
            var now = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(FigureFolder, parts[0]))));

            now.Should().BeEquivalentTo(parts[1],
                "{0} has changed since the films in the watch app were drawn, so they may show a movement as it no longer is; {1}", parts[0], HowTo);
        }
    }

    /// <summary>The width and the height a JPEG says it has, in its frame header.</summary>
    private static (int Width, int Height) JpegSize(byte[] bytes, int start)
    {
        bytes.Length.Should().BeGreaterThan(start + 4);
        bytes[start].Should().Be(0xFF);
        bytes[start + 1].Should().Be(0xD8, "the picture of a film is a JPEG");

        var at = start + 2;
        while (at + 8 < bytes.Length && bytes[at] == 0xFF)
        {
            var marker = bytes[at + 1];
            // A frame header: SOF0 to SOF15, without the three of that row that are something else.
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                return ((bytes[at + 7] << 8) | bytes[at + 8], (bytes[at + 5] << 8) | bytes[at + 6]);
            }

            at += 2 + ((bytes[at + 2] << 8) | bytes[at + 3]);
        }

        throw new InvalidDataException("The JPEG has no frame header where one is looked for.");
    }

    private static string FindRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Diarion.csproj"))) return folder.FullName;
        }

        throw new DirectoryNotFoundException("The repository root (the folder of Diarion.csproj) was not found above the test binaries.");
    }
}
