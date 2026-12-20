namespace Diarion.Models;

/// <summary>
/// How a counted habit is measured: "2000 ml a day, the + button adds 250" (spec 24, step C). A habit
/// without one is the plain yes/no habit every habit was before. A class of its own for the reason
/// <see cref="CompletionTarget"/> is one: null means "not counted", and rows stored before this existed
/// deserialize to exactly that, so nothing is migrated.
/// </summary>
public class HabitMeasure
{
    /// <summary>What is counted, as the person typed it: "мл", "pages". May be empty.</summary>
    public string Unit { get; set; } = string.Empty;

    /// <summary>The amount at which the day counts. Greater than zero.</summary>
    public double DailyGoal { get; set; }

    /// <summary>What one tap on the + button adds. Greater than zero.</summary>
    public double Step { get; set; } = 1;

    /// <summary>A day's row keeps its own copy: the goal it was counted against outlives a later edit.</summary>
    public HabitMeasure Copy() => new() { Unit = Unit, DailyGoal = DailyGoal, Step = Step };
}
