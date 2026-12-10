using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Diarion.Models.Workouts;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The exercise figures as the app ships them (spec 22, R7–R9): the files of <c>Resources/Raw/figure</c>,
/// read where they lie in the repository. The models are built by a script outside CI, so these are
/// the checks that a rebuilt model still has what the page and the catalogue expect, still fits the
/// budget, that the page still asks for nothing outside the package and still offers what the
/// control calls.
/// </summary>
public class FigureAssetsTests
{
    private static readonly string Assets = FindAssets();
    private static readonly string ControlSource =
        Path.Combine(Assets, "..", "..", "..", "Controls", "ExerciseFigureView.cs");

    /// <summary>
    /// Budget of R8. A figure's file is its body (mesh, skeleton, surfaces: under half a megabyte)
    /// and the keys of every movement it knows (about 25 KB each). So the file is allowed a part
    /// for the body and a part for each movement it carries: a figure that learns more exercises
    /// may grow with them, a body or a movement that bloats is caught. Until 2026-12-08 this was a
    /// flat 1.5 MB, an estimate from the days of a 38-exercise catalogue; no platform asks for it,
    /// and it would have stopped the catalogue from growing.
    /// </summary>
    private const int MaxTriangles = 15_000;
    private const long BodyBytes = 600_000;
    private const long BytesPerMovement = 30_000;

    /// <summary>
    /// The least contrast (as WCAG counts it) between a garment and the background of a theme. Low
    /// on purpose: shading shapes the figure, this only keeps a garment from being the background.
    /// </summary>
    private const double MinContrast = 1.8;

    /// <summary>
    /// What the catalogue says the figure can show (<c>animated</c>) is exactly what both figures
    /// have a movement for. The page shows an exercise without a movement as a person standing
    /// still, and the owner saw exactly that on the first walk through the session; so the app
    /// offers an exercise - in a workout, in the library, in the builder, in the warm-up - only
    /// by that flag. The other way round, a movement the catalogue does not own up to is work
    /// nobody is offered: the flag was forgotten.
    /// </summary>
    [Theory]
    [InlineData("a")]
    [InlineData("b")]
    public void Model_MovesThroughExactlyTheExercisesTheCatalogueSaysItCanShow(string figure)
    {
        var catalog = WorkoutCatalog.LoadEmbedded();
        var clips = catalog.Exercises.Where(exercise => exercise.Animated).Select(exercise => exercise.Clip).ToList();
        clips.Should().HaveCountGreaterThanOrEqualTo(16, "the classic circuit with its variants, and the two movements of the core set");

        using var model = ReadGlb($"figure-{figure}.glb");

        Names(model, "animations").Should().BeEquivalentTo(clips);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("b")]
    public void Model_NamesEverySurfaceThePagePaints(string figure)
    {
        using var model = ReadGlb($"figure-{figure}.glb");

        // The app may choose the colour of skin, hair, shirt, shorts and accent (spec 22, D17), so
        // each has to be a surface of its own; the eyes always keep the colour the model brings.
        Names(model, "materials").Should().Contain(new[] { "skin", "hair", "eye", "iris", "shirt", "shorts", "accent" });
    }

    [Theory]
    [InlineData("a")]
    [InlineData("b")]
    public void Model_StaysWithinTheFigureBudget(string figure)
    {
        using var model = ReadGlb($"figure-{figure}.glb");
        var accessors = model.RootElement.GetProperty("accessors");

        var triangles = model.RootElement.GetProperty("meshes").EnumerateArray()
            .SelectMany(mesh => mesh.GetProperty("primitives").EnumerateArray())
            .Sum(primitive => accessors[primitive.GetProperty("indices").GetInt32()].GetProperty("count").GetInt32() / 3);

        triangles.Should().BeInRange(1, MaxTriangles);

        var movements = model.RootElement.GetProperty("animations").GetArrayLength();
        new FileInfo(Path.Combine(Assets, $"figure-{figure}.glb")).Length.Should().BeLessThanOrEqualTo(
            BodyBytes + movements * BytesPerMovement,
            "the body takes under half a megabyte and each of the {0} movements about 25 KB", movements);
    }

    /// <summary>
    /// "Not chosen" has to be one of the six tones a person is offered, or the settings could not
    /// mark it. Both figures are built with the same one.
    /// </summary>
    [Theory]
    [InlineData("a")]
    [InlineData("b")]
    public void Model_IsBuiltWithTheDefaultSkinTone(string figure)
    {
        using var model = ReadGlb($"figure-{figure}.glb");

        Hex(OwnColor(model, "skin")).Should().Be(FigureAppearance.DefaultSkinTone);
    }

    /// <summary>
    /// What the figures wear before anyone chooses has to be among the colours on offer, or the
    /// settings could not mark it.
    /// </summary>
    [Theory]
    [InlineData("a", "shirt")]
    [InlineData("a", "shorts")]
    [InlineData("b", "shirt")]
    [InlineData("b", "shorts")]
    public void Model_OwnClothesAreAmongTheColoursOnOffer(string figure, string surface)
    {
        using var model = ReadGlb($"figure-{figure}.glb");

        FigureAppearance.ClothingColors.Should().Contain(Hex(OwnColor(model, surface)));
    }

    /// <summary>
    /// The figure does not follow the theme (spec 22, D17), so the clothes it comes with have to
    /// read on the background of every theme: shorts of the dark theme's own colour would vanish.
    /// </summary>
    [Theory]
    [InlineData("a", "shirt")]
    [InlineData("a", "shorts")]
    [InlineData("b", "shirt")]
    [InlineData("b", "shorts")]
    public void Model_OwnClothesStandOutOnEveryTheme(string figure, string surface)
    {
        using var model = ReadGlb($"figure-{figure}.glb");
        var cloth = Luminance(OwnColor(model, surface));

        foreach (var theme in new[] { "Light", "Dark", "Pink" })
        {
            var xaml = File.ReadAllText(Path.Combine(Assets, "..", "..", "Themes", $"{theme}Theme.xaml"));
            var hex = Regex.Match(xaml, @"x:Key=""Theme_Earth_Midnight"">#([0-9A-Fa-f]{6})<").Groups[1].Value;
            hex.Should().NotBeEmpty($"the {theme} theme names the colour pages stand on");
            var background = Luminance(Enumerable.Range(0, 3)
                .Select(i => Linear(Convert.ToInt32(hex.Substring(2 * i, 2), 16) / 255.0)).ToArray());

            var contrast = (Math.Max(cloth, background) + 0.05) / (Math.Min(cloth, background) + 0.05);
            contrast.Should().BeGreaterThan(MinContrast, $"the {surface} of figure {figure} on the {theme} theme");
        }
    }

    [Theory]
    [InlineData("index.html")]
    [InlineData("figure.css")]
    [InlineData("figure.js")]
    public void Page_NamesNoAddressOutsideThePackage(string file)
    {
        var text = File.ReadAllText(Path.Combine(Assets, file));

        var addresses = Regex.Matches(text, @"(?:https?|wss?|ftp):\/\/[^\s""'`<>)\\]+")
            .Select(match => match.Value)
            // XML namespaces three.js compares element names against; nothing is fetched from them
            .Where(address => !address.StartsWith("http://www.w3.org/", StringComparison.Ordinal))
            .Distinct();

        addresses.Should().BeEmpty();
    }

    [Fact]
    public void Page_ContentPolicyAllowsOwnFilesOnly()
    {
        var html = File.ReadAllText(Path.Combine(Assets, "index.html"));

        var policy = Regex.Match(html, @"Content-Security-Policy""\s+content=""([^""]+)""").Groups[1].Value;

        policy.Should().Contain("default-src 'none'");
        policy.Should().NotContain("http").And.NotContain("*").And.NotContain("unsafe");
    }

    /// <summary>
    /// The control names the page's calls as text (<c>Call("setColors", …)</c>). A page bundle that
    /// was not rebuilt after the page's source changed, or a renamed call, would fail in silence.
    /// </summary>
    [Fact]
    public void Page_OffersEveryCallTheControlMakes()
    {
        var control = File.ReadAllText(ControlSource);
        var page = File.ReadAllText(Path.Combine(Assets, "figure.js"));

        var calls = Regex.Matches(control, @"Call\(\s*""([a-z][A-Za-z]+)""")
            .Select(match => match.Groups[1].Value)
            .Distinct()
            .ToList();

        calls.Should().Contain(new[] { "setExercise", "setFigure", "setColors", "shoot", "film" });
        calls.Should().OnlyContain(call => page.Contains(call + "(", StringComparison.Ordinal));
    }

    /// <summary>
    /// On iOS and Windows a HybridWebView runs evaluated script through <c>eval()</c>, and the
    /// page's content policy forbids <c>eval()</c>: on an iPhone every such call was dropped without
    /// an error and the figure never appeared (build 31). So the control sends raw messages, and the
    /// page has to be listening for them.
    /// </summary>
    [Fact]
    public void Control_SendsMessagesAndNeverScript()
    {
        var control = File.ReadAllText(ControlSource);
        var page = File.ReadAllText(Path.Combine(Assets, "figure.js"));

        control.Should().Contain("SendRawMessage(");
        control.Should().NotContain("EvaluateJavaScriptAsync(").And.NotContain("InvokeJavaScriptAsync");
        page.Should().Contain("HybridWebViewMessageReceived");
    }

    /// <summary>
    /// An exercise done one side at a time has one side in the model, and the page mirrors it for
    /// the other. The session screen is where the two meet: without this binding the figure stays
    /// on the first side while the voice says "switch sides".
    /// </summary>
    [Fact]
    public void SessionScreen_ShowsTheSecondSideMirrored()
    {
        var screen = File.ReadAllText(Path.Combine(Assets, "..", "..", "..", "Views", "WorkoutSessionPage.xaml"));
        var page = File.ReadAllText(Path.Combine(Assets, "figure.js"));

        screen.Should().MatchRegex(@"<controls:ExerciseFigureView[^>]*IsMirrored=""\{Binding IsSecondSide\}""");
        page.Should().Contain("setMirrored(");
    }

    /// <summary>The test project copies nothing from the app: walk up to the solution and look there.</summary>
    private static string FindAssets()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        {
            var figure = Path.Combine(folder.FullName, "Resources", "Raw", "figure");
            if (File.Exists(Path.Combine(folder.FullName, "Diarion.sln")) && Directory.Exists(figure)) return figure;
        }

        throw new DirectoryNotFoundException("Resources/Raw/figure was not found above the test folder.");
    }

    private static IEnumerable<string?> Names(JsonDocument model, string collection) =>
        model.RootElement.GetProperty(collection).EnumerateArray().Select(item => item.GetProperty("name").GetString());

    /// <summary>The colour a surface comes with, as glTF stores it: linear red, green and blue.</summary>
    private static double[] OwnColor(JsonDocument model, string surface)
    {
        var material = model.RootElement.GetProperty("materials").EnumerateArray()
            .Single(item => item.GetProperty("name").GetString() == surface);
        return material.GetProperty("pbrMetallicRoughness").GetProperty("baseColorFactor").EnumerateArray()
            .Take(3).Select(channel => channel.GetDouble()).ToArray();
    }

    private static double Luminance(double[] linear) => 0.2126 * linear[0] + 0.7152 * linear[1] + 0.0722 * linear[2];

    private static double Linear(double srgb) => srgb <= 0.04045 ? srgb / 12.92 : Math.Pow((srgb + 0.055) / 1.055, 2.4);

    private static string Hex(double[] linear) => "#" + string.Concat(linear.Select(channel =>
    {
        var srgb = channel <= 0.0031308 ? channel * 12.92 : 1.055 * Math.Pow(channel, 1 / 2.4) - 0.055;
        return ((int)Math.Round(srgb * 255)).ToString("X2", CultureInfo.InvariantCulture);
    }));

    /// <summary>A .glb is a 12-byte header and chunks; the first chunk is the glTF JSON.</summary>
    private static JsonDocument ReadGlb(string file)
    {
        var bytes = File.ReadAllBytes(Path.Combine(Assets, file));
        Encoding.ASCII.GetString(bytes, 0, 4).Should().Be("glTF");
        var length = BitConverter.ToInt32(bytes, 12);
        Encoding.ASCII.GetString(bytes, 16, 4).Should().Be("JSON");
        return JsonDocument.Parse(bytes.AsMemory(20, length));
    }
}
