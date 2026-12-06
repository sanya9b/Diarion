using System.Collections.Generic;

namespace Diarion.Models.Workouts;

/// <summary>
/// What a person may choose about the exercise figure, and what they get before they choose
/// (spec 22, D17). The figure looks the same on every theme: nothing here follows the app's colours.
/// </summary>
public static class FigureAppearance
{
    /// <summary>The tone both figures are built with, so "not chosen" is one of the tones on offer.</summary>
    public const string DefaultSkinTone = "#D9A27F";

    /// <summary>The skin tones on offer, from the darkest to the lightest.</summary>
    public static IReadOnlyList<string> SkinTones { get; } =
        ["#5C3A27", "#8D5A3B", "#B97F5B", DefaultSkinTone, "#EBBE9F", "#F6D7C3"];

    /// <summary>The hair colours on offer, beside the one the figure comes with.</summary>
    public static IReadOnlyList<string> HairColors { get; } =
        ["#1E1A19", "#3A2D27", "#6B4A2F", "#A6753F", "#D9B36B", "#B5482E"];

    /// <summary>
    /// The colours on offer for the T-shirt and, chosen separately, for the shorts. The first two
    /// are what the figures wear before anyone chooses.
    /// </summary>
    public static IReadOnlyList<string> ClothingColors { get; } =
        ["#929FA7", "#4E5A63", "#FFFFFF", "#C26D53", "#8FA083", "#A87C8E"];

    /// <summary>
    /// The figure shown until the person picks one. Only a profile that says "male" gets the male
    /// figure; "female", "other" and a profile that says nothing get the female one.
    /// </summary>
    public static ExerciseFigure DefaultFigure(GenderType gender) =>
        gender == GenderType.Male ? ExerciseFigure.Male : ExerciseFigure.Female;
}
