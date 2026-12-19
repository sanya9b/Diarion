using System;
using System.IO;
using System.Linq;
using System.Text;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The film of an exercise the phone draws for the watch (spec 22, D12): one line that says how to
/// play it, then the picture. The example is shared with the watch's tests
/// (<c>PoseFilmTests.swift</c>), which hold the watch to reading exactly it.
/// </summary>
public class WatchFilmTests
{
    /// <summary>What stands for the picture in the example: the first bytes of any JPEG, and a line end inside it.</summary>
    private static readonly byte[] Picture =
        [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, .. "JFIF"u8, 0x00, .. "squat\nfilm"u8];

    private static byte[] Example() =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "watch-messages", "film-v1.bin"));

    private static byte[] Film(string line) => [.. Encoding.ASCII.GetBytes(line), .. Picture];

    [Fact]
    public void Wrap_SaysExactlyWhatTheSharedExampleSays()
    {
        WatchFilm.Wrap(16, 2000, 7, Picture).Should().Equal(Example());
    }

    [Fact]
    public void Read_TheSharedExample_SaysHowItIsPlayed_AndWhereThePictureBegins()
    {
        var example = Example();

        var film = WatchFilm.Read(example);

        film.Should().NotBeNull();
        film!.Frames.Should().Be(16);
        film.Milliseconds.Should().Be(2000);
        film.Poster.Should().Be(7);
        example.Skip(film.PictureOffset).Should().Equal(Picture, "a line end inside the picture is the picture's own");
    }

    [Theory]
    [InlineData(0, 2000, 0)]      // no frames
    [InlineData(65, 2000, 7)]     // more frames than a film has
    [InlineData(16, 99, 7)]       // too short to be a movement
    [InlineData(16, 60001, 7)]    // too long to be one
    [InlineData(16, 2000, 16)]    // the telling frame is past the last one
    [InlineData(16, 2000, -1)]
    [InlineData(-16, 2000, 7)]
    public void Wrap_NumbersThatAreNotAFilms_GiveNothing(int frames, int milliseconds, int poster)
    {
        WatchFilm.Wrap(frames, milliseconds, poster, Picture).Should().BeNull();
    }

    [Fact]
    public void Wrap_WithoutAPicture_GivesNothing()
    {
        WatchFilm.Wrap(16, 2000, 7, []).Should().BeNull();
        WatchFilm.Wrap(16, 2000, 7, null).Should().BeNull();
    }

    [Fact]
    public void Wrap_TheSmallestAndTheLargestFilm_AreRead()
    {
        WatchFilm.Read(WatchFilm.Wrap(1, 100, 0, Picture))!.Frames.Should().Be(1);
        WatchFilm.Read(WatchFilm.Wrap(64, 60000, 63, Picture))!.Poster.Should().Be(63);
    }

    [Theory]
    [InlineData("DIARION-FILM 2 16 2000 7\n")]    // a version not known here
    [InlineData("DIARION-FILM 1 16 2000\n")]      // a number short
    [InlineData("DIARION-FILM 1 16 2000 7 1\n")]  // a number too many
    [InlineData("DIARION-FILM 1 0 2000 0\n")]
    [InlineData("DIARION-FILM 1 65 2000 7\n")]
    [InlineData("DIARION-FILM 1 16 99 7\n")]
    [InlineData("DIARION-FILM 1 16 60001 7\n")]
    [InlineData("DIARION-FILM 1 16 2000 16\n")]
    [InlineData("DIARION-FILM 1 -16 2000 7\n")]
    [InlineData("DIARION-FILM 1 16 2000 +7\n")]
    [InlineData("DIARION-FILM 1 16  2000 7\n")]   // two spaces
    [InlineData("DIARION-FILM 1 1e1 2000 7\n")]
    public void Read_ALineThatIsNotAFilms_IsRefused(string line)
    {
        WatchFilm.Read(Film(line)).Should().BeNull();
    }

    [Fact]
    public void Read_WhatIsNotAFilm_IsRefused()
    {
        WatchFilm.Read(null).Should().BeNull();
        WatchFilm.Read([]).Should().BeNull();
        WatchFilm.Read([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00]).Should().BeNull("a still picture of an earlier build");
        WatchFilm.Read("DIARION-FILM 1 16 2000 7\n"u8.ToArray()).Should().BeNull("a line and no picture");
        WatchFilm.Read("DIARION-FILM 1 16 2000 7"u8.ToArray()).Should().BeNull("the line has no end");
    }

    [Fact]
    public void TheWatchReadsTheSameWords()
    {
        var watchSide = File.ReadAllText(Path.Combine(
            FindRoot(), "native", "watch-app", "DiarionWatchCore", "Sources", "DiarionWatchCore", "PoseFilm.swift"));

        watchSide.Should().Contain($"header = \"{WatchFilm.Header}\"");
        watchSide.Should().Contain($"mostFrames = {WatchFilm.MostFrames}");
        watchSide.Should().Contain($"leastMilliseconds = {WatchFilm.LeastMilliseconds}");
        watchSide.Should().Contain("mostMilliseconds = 60_000");
        WatchFilm.MostMilliseconds.Should().Be(60_000);
    }

    [Fact]
    public void WhatIsDrawnForTheWatch_IsNamedAsFilms()
    {
        // The style is part of the look and so of the pack's name: a watch that holds the still
        // poses of an earlier build is sent the films.
        WatchPoses.Style.Should().Be("#000000/200/film");
    }

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Diarion.csproj")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
