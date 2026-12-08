using System;
using System.Linq;
using System.Text.Json.Nodes;
using Diarion.Services.Workouts;

namespace Diarion.Tests;

/// <summary>
/// The shipped catalogue with one thing changed, for tests that must not depend on which motions
/// the figure happens to have this week: a warm-up it can show, or blocks it cannot.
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
        foreach (var id in root["blocks"]![block]!.AsArray().Select(node => (string)node!))
        {
            var exercise = Exercise(root, id);
            if (animated) exercise["animated"] = true;
            else exercise.Remove("animated");
        }
    }
}
