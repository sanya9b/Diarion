using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Store;
using Diarion.Services.Workouts;
using Diarion.ViewModels.Workouts;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The static poses for the watch (spec 22, D12): the pack they travel in, and the service that
/// keeps what the phone has drawn and hands it over. The example of a pack is shared with the
/// watch's tests (<c>PosePackTests.swift</c>), which read it: what the phone writes here is what
/// the watch is held to understand.
/// </summary>
public class WatchPosesTests : IDisposable
{
    private const string Look = "Female|#E8B79A|#3B2A20|#8FA083|#22282C|#000000/160";

    private static readonly WorkoutCatalog Catalog = WorkoutCatalog.LoadEmbedded();

    /// <summary>The first bytes of any PNG: line ends in the signature, zero bytes in the first chunk.</summary>
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52];

    private static readonly List<string> Shown = Catalog.Exercises.Where(e => e.Animated).Select(e => e.Id).ToList();

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "diarion-tests", Guid.NewGuid().ToString("N"));
    private readonly Watch _watch = new();
    private readonly WatchPoses _poses;

    public WatchPosesTests()
    {
        _poses = Service();
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    /// <summary>The service as the app makes it; a second one is the app started again.</summary>
    private WatchPoses Service(string build = "62") =>
        new(new ExercisePictureStore(Path.Combine(_folder, "pictures"), build), _watch, Catalog, _folder, build);

    private static byte[] Picture(string text) => [.. Png, .. Encoding.ASCII.GetBytes(text)];

    private static Dictionary<string, byte[]> Drawn(IEnumerable<string> exercises) =>
        exercises.ToDictionary(id => id, Picture, StringComparer.Ordinal);

    private static byte[] Example() =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "watch-messages", "poses-v1.bin"));

    private sealed class Watch : IWatchPoseSink
    {
        public bool IsWatchThere { get; set; } = true;

        public string? PackOnWatch { get; set; }

        public bool Refuses { get; set; }

        /// <summary>What was handed over: the pack's name and the file as it was at that moment.</summary>
        public List<(string Pack, byte[] File)> Sent { get; } = [];

        public bool Send(string file, string pack)
        {
            if (Refuses) return false;

            Sent.Add((pack, File.ReadAllBytes(file)));
            return true;
        }
    }

    // ---- The pack --------------------------------------------------------------

    [Fact]
    public void Write_SaysExactlyWhatTheSharedExampleSays()
    {
        var written = WatchPosePack.Write("3f9a1c0e5b7d2468", new Dictionary<string, byte[]>
        {
            // Out of order on purpose: the pack puts them in the order of their ids.
            ["squat"] = Picture("squat"),
            ["plank"] = Picture("plank-pose")
        });

        written.Should().Equal(Example());
    }

    [Fact]
    public void Read_TheSharedExample_GivesItsNameAndItsPictures()
    {
        var set = WatchPosePack.Read(Example());

        set.Should().NotBeNull();
        set!.Pack.Should().Be("3f9a1c0e5b7d2468");
        set.Pictures.Keys.Should().BeEquivalentTo("plank", "squat");
        set.Pictures["plank"].Should().Equal(Picture("plank-pose"), "line ends inside a picture are the picture's own");
        set.Pictures["squat"].Should().Equal(Picture("squat"));
    }

    [Fact]
    public void Write_LeavesOutAPictureThatIsEmpty()
    {
        var set = WatchPosePack.Read(WatchPosePack.Write("a", new Dictionary<string, byte[]>
        {
            ["plank"] = Picture("plank"),
            ["squat"] = []
        }));

        set!.Pictures.Keys.Should().Equal("plank");
    }

    [Fact]
    public void Read_WhatIsNotAPack_IsRefused()
    {
        var example = Example();
        var text = Encoding.Latin1.GetString(example);

        byte[] Changed(string from, string to)
        {
            text.Should().Contain(from);
            return Encoding.Latin1.GetBytes(text.Replace(from, to, StringComparison.Ordinal));
        }

        WatchPosePack.Read(null).Should().BeNull();
        WatchPosePack.Read([]).Should().BeNull();
        WatchPosePack.Read(Encoding.ASCII.GetBytes("DIARION-POSES 1")).Should().BeNull("no index");
        WatchPosePack.Read(Encoding.ASCII.GetBytes("DIARION-POSES 1\n{\"pack\":\"a\",\"pictures\":[]}")).Should().BeNull("the index has no end");
        WatchPosePack.Read(Changed("DIARION-POSES 1", "DIARION-POSES 2")).Should().BeNull("a version not known here");
        WatchPosePack.Read(Changed("{\"pack\"", "[\"pack\"")).Should().BeNull("the index is not what it should be");
        WatchPosePack.Read(Changed("\"pack\":\"3f9a1c0e5b7d2468\",", string.Empty)).Should().BeNull("a pack without a name");
        WatchPosePack.Read(Changed("\"length\":26", "\"length\":-26")).Should().BeNull();
        WatchPosePack.Read(Changed("\"length\":26", "\"length\":\"26\"")).Should().BeNull();
        WatchPosePack.Read(Changed("\"length\":21", "\"length\":22")).Should().BeNull("the last picture would run past the end");
        WatchPosePack.Read(example[..^3]).Should().BeNull("cut short on the way");
    }

    // ---- What is drawn ---------------------------------------------------------

    [Fact]
    public void ToDraw_WithoutAWatch_IsNothing()
    {
        _watch.IsWatchThere = false;

        _poses.ToDraw(Look).Should().BeEmpty("nothing is drawn for a watch that is not there");
    }

    [Fact]
    public async Task ToDraw_NamesEveryExerciseTheFigureShows_ThenOnlyThoseStillWithoutAPose()
    {
        _poses.ToDraw(Look).Should().Equal(Shown);

        await _poses.KeepAsync(Look, Drawn(Shown.Take(6)));

        _poses.ToDraw(Look).Should().Equal(Shown.Skip(6));

        await _poses.KeepAsync(Look, Drawn(Shown.Skip(6)));

        _poses.ToDraw(Look).Should().BeEmpty();
    }

    // ---- What is handed over ---------------------------------------------------

    [Fact]
    public async Task Send_HandsOverOnePackWithEveryPoseThatIsKept()
    {
        await _poses.KeepAsync(Look, Drawn(Shown));

        (await _poses.SendAsync(Look)).Should().BeTrue();

        _watch.Sent.Should().ContainSingle();
        var (pack, file) = _watch.Sent[0];
        pack.Should().Be(_poses.PackName(Look, Shown));
        var set = WatchPosePack.Read(file);
        set!.Pack.Should().Be(pack, "the file says the same name as the word that goes beside it");
        set.Pictures.Keys.Should().BeEquivalentTo(Shown);
        set.Pictures["squat"].Should().Equal(Picture("squat"));
    }

    [Fact]
    public async Task Send_Again_HandsNothingOver()
    {
        await _poses.KeepAsync(Look, Drawn(Shown));
        await _poses.SendAsync(Look);

        (await _poses.SendAsync(Look)).Should().BeFalse("the system is still carrying the pack, or the watch has it");

        _watch.Sent.Should().ContainSingle();
    }

    [Fact]
    public async Task Send_AfterTheAppIsStartedAgain_GoesByWhatTheWatchSaysItHolds()
    {
        await _poses.KeepAsync(Look, Drawn(Shown));
        await _poses.SendAsync(Look);

        // The watch got the pack and said so.
        _watch.PackOnWatch = _watch.Sent[0].Pack;
        (await Service().SendAsync(Look)).Should().BeFalse("the watch holds exactly this pack");

        // A watch that has just got the app, or lost its files, holds none.
        _watch.PackOnWatch = null;
        (await Service().SendAsync(Look)).Should().BeTrue();

        _watch.Sent.Should().HaveCount(2);
        _watch.Sent[1].Pack.Should().Be(_watch.Sent[0].Pack);
    }

    [Fact]
    public async Task Send_MorePosesThanTheWatchHolds_IsAnotherPack()
    {
        // The person left the screen before every pose was drawn.
        await _poses.KeepAsync(Look, Drawn(Shown.Take(6)));
        await _poses.SendAsync(Look);
        _watch.PackOnWatch = _watch.Sent[0].Pack;

        // The next visit draws the rest.
        await _poses.KeepAsync(Look, Drawn(Shown.Skip(6)));
        (await _poses.SendAsync(Look)).Should().BeTrue();

        _watch.Sent.Should().HaveCount(2);
        _watch.Sent[1].Pack.Should().NotBe(_watch.Sent[0].Pack);
        WatchPosePack.Read(_watch.Sent[0].File)!.Pictures.Should().HaveCount(6);
        WatchPosePack.Read(_watch.Sent[1].File)!.Pictures.Should().HaveCount(Shown.Count);
    }

    [Fact]
    public async Task Send_AnotherColour_OrAnotherBuild_IsAnotherPack()
    {
        var recoloured = Look.Replace("#8FA083", "#C26D53", StringComparison.Ordinal);
        await _poses.KeepAsync(Look, Drawn(Shown));
        await _poses.SendAsync(Look);
        _watch.PackOnWatch = _watch.Sent[0].Pack;

        _poses.ToDraw(recoloured).Should().Equal(Shown, "the poses of the old colours are not the person's any more");
        await _poses.KeepAsync(recoloured, Drawn(Shown));
        (await _poses.SendAsync(recoloured)).Should().BeTrue();
        _watch.PackOnWatch = _watch.Sent[1].Pack;

        // An update of the app: the figure may move differently, so everything is drawn again.
        var updated = Service(build: "63");
        updated.ToDraw(recoloured).Should().Equal(Shown);
        await updated.KeepAsync(recoloured, Drawn(Shown));
        (await updated.SendAsync(recoloured)).Should().BeTrue();

        _watch.Sent.Select(sent => sent.Pack).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task Send_WithNothingKept_OrWithoutAWatch_HandsNothingOver()
    {
        (await _poses.SendAsync(Look)).Should().BeFalse("nothing was drawn");

        await _poses.KeepAsync(Look, Drawn(Shown));
        _watch.IsWatchThere = false;
        (await _poses.SendAsync(Look)).Should().BeFalse("no watch");

        _watch.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task Send_WhenTheLineRefuses_TriesAgainTheNextTime()
    {
        await _poses.KeepAsync(Look, Drawn(Shown));
        _watch.Refuses = true;

        (await _poses.SendAsync(Look)).Should().BeFalse();

        _watch.Refuses = false;
        (await _poses.SendAsync(Look)).Should().BeTrue();
        _watch.Sent.Should().ContainSingle();
    }

    [Fact]
    public void Keys_AreTheOnesTheWatchReads()
    {
        var watchSide = File.ReadAllText(Path.Combine(
            FindRoot(), "native", "watch-app", "DiarionWatchCore", "Sources", "DiarionWatchCore", "PosePack.swift"));

        watchSide.Should().Contain($"header = \"{WatchPosePack.Header}\"");
        watchSide.Should().Contain($"metadataKey = \"{WatchPosePack.MetadataKey}\"");
        watchSide.Should().Contain($"contextKey = \"{WatchPosePack.ContextKey}\"");
    }

    // ---- The screen that draws -------------------------------------------------

    [Fact]
    public async Task TheWorkoutsScreen_AsksForThePoses_KeepsThem_AndHandsThemOver()
    {
        using var db = new DatabaseContext(useInMemory: true);
        var previous = AppResources.Culture;
        AppResources.Culture = new CultureInfo("uk");
        try
        {
            var screen = Screen(db, _poses);
            await screen.LoadAsync();

            screen.MissingWatchPoses.Should().Equal(Shown);

            await screen.KeepWatchPosesAsync(Drawn(Shown));
            screen.MissingWatchPoses.Should().BeEmpty();

            await screen.SendWatchPosesAsync();
            _watch.Sent.Should().ContainSingle();
            WatchPosePack.Read(_watch.Sent[0].File)!.Pictures.Keys.Should().BeEquivalentTo(Shown);

            // The list's own pictures are another matter: other files, another size, another ground.
            screen.MissingPictures.Should().Equal(Shown);
        }
        finally
        {
            AppResources.Culture = previous;
        }
    }

    [Fact]
    public async Task TheWorkoutsScreen_WithoutTheService_DrawsNothingForAWatch()
    {
        using var db = new DatabaseContext(useInMemory: true);
        var previous = AppResources.Culture;
        AppResources.Culture = new CultureInfo("uk");
        try
        {
            var screen = Screen(db, poses: null);
            await screen.LoadAsync();

            screen.MissingWatchPoses.Should().BeEmpty();
            await screen.KeepWatchPosesAsync(Drawn(Shown));
            await screen.SendWatchPosesAsync();

            _watch.Sent.Should().BeEmpty();
        }
        finally
        {
            AppResources.Culture = previous;
        }
    }

    private WorkoutsViewModel Screen(DatabaseContext db, WatchPoses? poses)
    {
        var profiles = new ProfileService(db);
        var access = new Mock<IAccessGuard>();
        access.SetupGet(a => a.CanWrite).Returns(true);
        var clock = new FakeTimeProvider(new DateTime(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc));

        return new WorkoutsViewModel(
            Catalog, new WorkoutTimelineBuilder(Catalog), new WorkoutService(db, Catalog, profiles), profiles, access.Object,
            WorkoutGuards.Open(), new Mock<INavigationService>().Object, new Mock<IDialogService>().Object,
            new ExercisePictureStore(Path.Combine(_folder, "lists"), "62"), clock, poses)
        {
            PictureStyle = "#E9E7E1/168"
        };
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
