using System;
using System.Collections.Generic;

namespace Diarion.Models.Widgets;

/// <summary>
/// Everything a home-screen widget is allowed to draw, written by the app as one small JSON file and
/// read by the widget process on both platforms (spec 20, R1). The shape is a contract with code that
/// is not C# — the iOS widget decodes it in Swift — so: additive changes only, bump
/// <see cref="CurrentSchemaVersion"/> when a reader could misread an old file, and keep the labels in
/// here already localised, so the widgets carry no dictionary of their own (D4).
/// <para>
/// Sections are null when the privacy level does not allow them. A reader that finds a null section
/// draws its placeholder; a reader that finds every section null is looking at the button-only level.
/// </para>
/// </summary>
public sealed record WidgetSnapshot
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>The day the counts are about, as yyyy-MM-dd. A widget that wakes up on a later day
    /// knows the numbers are stale and says so rather than showing yesterday as today.</summary>
    public required string Date { get; init; }

    public required DateTimeOffset GeneratedAt { get; init; }

    /// <summary>Two-letter language the labels are in ("uk", "en").</summary>
    public required string Locale { get; init; }

    public required WidgetPrivacyLevel PrivacyLevel { get; init; }

    public required WidgetLabels Labels { get; init; }

    /// <summary>The app's theme as colours, at every level: a button-only widget is still the app's colour.</summary>
    public WidgetTheme? Theme { get; init; }

    public WidgetStreak? Streak { get; init; }

    public WidgetMood? Mood { get; init; }

    public WidgetTasks? Tasks { get; init; }

    public WidgetHabits? Habits { get; init; }

    /// <summary>
    /// The workout module's section (spec 22, R13). An addition to schema 1: a reader that does not
    /// know it ignores it, and a file without it leaves the workout widget on its button.
    /// </summary>
    public WidgetWorkout? Workout { get; init; }
}

/// <summary>Strings every level carries, so even the button-only widget reads in the app's language.</summary>
public sealed record WidgetLabels
{
    public required string AppName { get; init; }

    /// <summary>"Open diary" — the button on the button-only widget and the fallback tap hint elsewhere.</summary>
    public required string Open { get; init; }

    /// <summary>The day in the user's own calendar words ("Wed, 5 Nov").</summary>
    public required string DateShort { get; init; }

    /// <summary>"Updated 14:02" — honest about how fresh the numbers are, since iOS throttles refreshes.</summary>
    public required string Updated { get; init; }
}

/// <summary>
/// The active app theme as #RRGGBB strings (spec 20, D7). The app picks Light, Dark or Pink by hand,
/// so the widgets follow that pick instead of the system appearance. Surfaces and text come from the
/// theme's card keys; the accents too, because the Pink theme recolours them.
/// </summary>
public sealed record WidgetTheme
{
    /// <summary>"Light", "Dark" or "Pink" — the Android provider picks the rounded background by it.</summary>
    public required string Name { get; init; }

    public required string Background { get; init; }

    public required string Text { get; init; }

    public required string Secondary { get; init; }

    /// <summary>Progress track and the empty ring.</summary>
    public required string Track { get; init; }

    /// <summary>Coral in the brand themes: high priority, the pleasant-energetic mood, the bookmark.</summary>
    public required string Accent { get; init; }

    public required string Sage { get; init; }

    public required string Amber { get; init; }

    public required string Ocean { get; init; }
}

public sealed record WidgetStreak
{
    public required int Days { get; init; }

    public required bool HeldByGrace { get; init; }

    /// <summary>"12 days in a row" in the right plural form, or the nudge to start one.</summary>
    public required string Label { get; init; }
}

public sealed record WidgetMood
{
    /// <summary>An <see cref="EmotionQuadrant"/> name, or null when nothing is recorded for the day.</summary>
    public string? Quadrant { get; init; }

    public required string Label { get; init; }
}

public sealed record WidgetTasks
{
    public required int Done { get; init; }

    public required int Total { get; init; }

    /// <summary>"2 of 5 tasks" or "No tasks today".</summary>
    public required string Label { get; init; }

    /// <summary>Only at <see cref="WidgetPrivacyLevel.WithText"/>; null otherwise.</summary>
    public IReadOnlyList<WidgetTaskItem>? Items { get; init; }
}

public sealed record WidgetTaskItem
{
    public required string Title { get; init; }

    /// <summary>"14:00" for a timed task, null for an all-day one.</summary>
    public string? Time { get; init; }

    public required bool Done { get; init; }

    /// <summary>A <see cref="TodoPriority"/> name, so the widget can colour the dot the way the planner does.</summary>
    public required string Priority { get; init; }
}

public sealed record WidgetHabits
{
    public required int Done { get; init; }

    public required int Total { get; init; }

    /// <summary>"3 of 4 habits" or "No habits today".</summary>
    public required string Label { get; init; }

    /// <summary>Only at <see cref="WidgetPrivacyLevel.WithText"/>; null otherwise.</summary>
    public IReadOnlyList<WidgetHabitItem>? Items { get; init; }
}

public sealed record WidgetHabitItem
{
    public required string Name { get; init; }

    public required bool Done { get; init; }
}

/// <summary>
/// What the "Workouts" widget says today (spec 22, R13): one workout and the streak. The words are
/// the app's own at both data levels, with one exception the writer takes care of: the name a
/// person gave a workout they built travels only at <see cref="WidgetPrivacyLevel.WithText"/>.
/// </summary>
public sealed record WidgetWorkout
{
    /// <summary>One of <see cref="WidgetWorkoutStates"/>: what the day holds, so the widget can mark a workout done.</summary>
    public required string State { get; init; }

    /// <summary>The small line over the name: "Today by the plan", "Done today", "Next: Friday", "Selected workout".</summary>
    public required string Caption { get; init; }

    /// <summary>The workout's name.</summary>
    public required string Title { get; init; }

    /// <summary>
    /// True when <see cref="Title"/> is a name the person gave a workout they built, which only the
    /// top privacy level carries. iOS hides such a name on a locked screen, as it does a task's.
    /// </summary>
    public bool OwnTitle { get; init; }

    /// <summary>Under the name: "Start" while there is something to begin, the time and the feel of a workout done, empty on a day of rest.</summary>
    public required string Hint { get; init; }

    public required int StreakDays { get; init; }

    /// <summary>"3 days in a row" in the right plural form, or the words for no streak yet.</summary>
    public required string StreakLabel { get; init; }
}

/// <summary>The values of <see cref="WidgetWorkout.State"/>. Strings, like every enum the Swift side reads.</summary>
public static class WidgetWorkoutStates
{
    /// <summary>No plan, nothing done today: the workout in hand.</summary>
    public const string Idle = "Idle";

    /// <summary>A workout of the plan waits today.</summary>
    public const string Due = "Due";

    /// <summary>A workout was done today, and nothing of the plan waits.</summary>
    public const string Done = "Done";

    /// <summary>A plan is being followed and today is a day of rest.</summary>
    public const string Rest = "Rest";
}
