using System;

namespace Diarion.Models;

public class HabitItem
{
    public Guid HabitId { get; set; }

    public string Name { get; set; } = string.Empty;

    public bool IsCompleted { get; set; }

    /// <summary>What was counted that day for a counted habit (spec 24, step C). Null: nothing was.</summary>
    public double? Amount { get; set; }

    /// <summary>
    /// The measure this day is counted against: a copy of the habit's own, taken when the day is opened.
    /// Null for a yes/no habit. Kept with the day so that a day already counted goes on showing the goal
    /// it was counted against after the habit is edited.
    /// </summary>
    public HabitMeasure? Measure { get; set; }
}
