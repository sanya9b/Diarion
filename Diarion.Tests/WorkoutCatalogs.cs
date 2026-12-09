using System;
using System.Linq;
using System.Text.Json.Nodes;
using Diarion.Services.Workouts;

namespace Diarion.Tests;

/// <summary>
/// The shipped catalogue with one thing changed, for tests that must not depend on which motions
/// the figure happens to have this week: a warm-up it can show, or blocks it cannot. A block goes with
/// its whole group: the stretch after a workout is four of the six stretches, and the other two are
/// taken from the figure with them, or they would stand in the library whatever a test asked for.
/// A program that shows a move of such a group (the energy boost is half warm-up moves that are
/// in no block) leaves the offer with the motions: the catalogue offers nothing the figure cannot show.
/// </summary>
internal static class WorkoutCatalogs
{
    private static readonly string[] Blocks = ["warmup", "stretch"];

    /// <summary>The figure can show every move of the warm-up, and none of the stretch.</summary>
    public static WorkoutCatalog WithWarmup { get; } = Parse(root =>
    {
        SetAnimated(root, "warmup", true);
        SetAnimated(root, "stretch", false);
    });

    /// <summary>The figure can show every move of the warm-up and of the stretch.</summary>
    public static WorkoutCatalog WithBlocks { get; } = Parse(root =>
    {
        foreach (var block in Blocks) SetAnimated(root, block, true);
    });

    /// <summary>The figure can show neither the warm-up nor the stretch.</summary>
    public static WorkoutCatalog WithoutBlocks { get; } = Parse(root =>
    {
        foreach (var block in Blocks) SetAnimated(root, block, false);
    });

    /// <summary>The shipped file after <paramref name="change"/>, as text.</summary>
    public static string Mutate(Action<JsonNode> change)
    {
        var root = JsonNode.Parse(WorkoutCatalog.ReadEmbeddedJson())!;
        change(root);
        return root.ToJsonString();
    }

    public static WorkoutCatalog Parse(Action<JsonNode> change) => WorkoutCatalog.Parse(Mutate(change));

    public static JsonObject Exercise(JsonNode root, string id) =>
        root["exercises"]!.AsArray().Select(e => e!.AsObject()).Single(e => (string?)e["id"] == id);

    public static JsonObject Workout(JsonNode root, string id) =>
        root["workouts"]!.AsArray().Select(w => w!.AsObject()).Single(w => (string?)w["id"] == id);

    private static void SetAnimated(JsonNode root, string block, bool animated)
    {
        var chosen = root["blocks"]![block]!.AsArray().Select(node => (string)node!).ToHashSet();
        foreach (var exercise in root["exercises"]!.AsArray().Select(e => e!.AsObject()))
        {
            var ofTheGroup = string.Equals((string?)exercise["group"], block, StringComparison.OrdinalIgnoreCase);
            if (!ofTheGroup && !chosen.Contains((string)exercise["id"]!)) continue;

            if (animated) exercise["animated"] = true;
            else exercise.Remove("animated");
        }

        if (animated) return;

        var still = root["exercises"]!.AsArray().Select(e => e!.AsObject())
            .Where(e => e["animated"] is null).Select(e => (string)e["id"]!).ToHashSet();
        var featured = root["featured"]!.AsArray();
        for (var i = featured.Count - 1; i >= 0; i--)
        {
            var shown = Workout(root, (string)featured[i]!)["exercises"]!.AsArray();
            if (shown.Any(e => still.Contains((string)e!))) featured.RemoveAt(i);
        }
    }
}
