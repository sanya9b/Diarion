using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The small pictures of exercises as files (spec 22, R11): kept by look and by build, found again,
/// and never more than one look's worth. The folder is real and goes away with the test.
/// </summary>
public class ExercisePictureStoreTests : IDisposable
{
    private const string Look = "Female|#D9A27F|||#22282C|#E9E7E1/168";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "diarion-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private ExercisePictureStore Store(string stamp = "35") => new(_folder, stamp);

    private static Dictionary<string, byte[]> Pictures(params string[] ids) =>
        ids.ToDictionary(id => id, id => new byte[] { 1, 2, 3, (byte)id.Length });

    [Fact]
    public void WithNothingKept_NothingIsFound_AndNoFolderIsMade()
    {
        Store().Find(Look, new[] { "squat", "plank" }).Should().BeEmpty();

        Directory.Exists(_folder).Should().BeFalse("looking is not a reason to write");
    }

    [Fact]
    public async Task APictureKept_IsFoundByItsExercise_WithWhatWasWritten()
    {
        var store = Store();

        var saved = await store.SaveAsync(Look, Pictures("squat", "push-up"));

        saved.Keys.Should().BeEquivalentTo(new[] { "squat", "push-up" });
        var found = store.Find(Look, new[] { "squat", "push-up", "plank" });
        found.Should().BeEquivalentTo(saved, "an exercise without a picture is not in the answer");
        File.ReadAllBytes(found["push-up"]).Should().Equal(1, 2, 3, 7);
        Directory.EnumerateFiles(Path.GetDirectoryName(found["squat"])!).Should().HaveCount(2, "no drafts are left behind");
    }

    [Fact]
    public async Task PicturesOfOneLook_AreAddedTo_NotReplaced()
    {
        var store = Store();
        await store.SaveAsync(Look, Pictures("squat"));

        await store.SaveAsync(Look, Pictures("jump-squat"));

        store.Find(Look, new[] { "squat", "jump-squat" }).Should().HaveCount(2);
    }

    [Fact]
    public async Task AnotherLook_IsKeptApart_AndTheOldOneGoes()
    {
        var store = Store();
        var old = await store.SaveAsync(Look, Pictures("squat"));

        var now = await store.SaveAsync(Look + "!", Pictures("squat"));

        now["squat"].Should().NotBe(old["squat"]);
        store.Find(Look, new[] { "squat" }).Should().BeEmpty();
        File.Exists(old["squat"]).Should().BeFalse();
        store.Find(Look + "!", new[] { "squat" }).Should().ContainKey("squat");
    }

    [Fact]
    public async Task PicturesOfAnotherBuild_AreNotFound_AndGoWithTheFirstOnesOfThisBuild()
    {
        var old = await Store("34").SaveAsync(Look, Pictures("mountain-climbers"));

        Store("35").Find(Look, new[] { "mountain-climbers" }).Should().BeEmpty("the movement may have changed with the build");

        await Store("35").SaveAsync(Look, Pictures("squat"));

        File.Exists(old["mountain-climbers"]).Should().BeFalse();
        Directory.EnumerateDirectories(_folder).Should().ContainSingle();
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("")]
    [InlineData("with space")]
    public async Task ANameThatIsNotAnExerciseId_IsNeitherWrittenNorLookedFor(string id)
    {
        var store = Store();

        var saved = await store.SaveAsync(Look, new Dictionary<string, byte[]> { [id] = new byte[] { 1 }, ["squat"] = new byte[] { 1 } });

        saved.Keys.Should().Equal("squat");
        store.Find(Look, new[] { id }).Should().BeEmpty();
        Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories).Should().ContainSingle();
    }

    [Fact]
    public async Task AnEmptyPicture_IsNotKept()
    {
        var store = Store();

        var saved = await store.SaveAsync(Look, new Dictionary<string, byte[]> { ["squat"] = Array.Empty<byte>() });

        saved.Should().BeEmpty();
        store.Find(Look, new[] { "squat" }).Should().BeEmpty();
    }

    [Fact]
    public void AStampThatIsNotAName_DoesNotLeaveTheFolder()
    {
        var store = new ExercisePictureStore(_folder, "../..");

        store.Find(Look, new[] { "squat" }).Should().BeEmpty();
        store.Invoking(s => s.SaveAsync(Look, Pictures("squat")).GetAwaiter().GetResult()).Should().NotThrow();
        Directory.EnumerateFiles(_folder, "squat.png", SearchOption.AllDirectories).Should().ContainSingle();
    }
}
