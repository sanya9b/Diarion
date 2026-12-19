namespace Diarion.Views;

/// <summary>
/// What the small pictures of exercises are drawn on and how large: one answer for every screen
/// that shows them, so that a picture drawn for one screen is the picture another finds.
/// </summary>
internal static class WorkoutPictures
{
    /// <summary>The side of the largest tile a picture stands in (the library's), in the units of the markup.</summary>
    public const double Side = 116;

    /// <summary>What the pictures stand on: every tile that holds one has this colour too.</summary>
    public const string Surface = "Theme_Earth_Midnight";

    /// <summary>The colour and the size as one text, a part of what makes two pictures the same picture.</summary>
    public static string Style() => $"{Background().ToArgbHex()}/{Pixels()}";

    /// <summary>The colour under the pictures in the theme in force.</summary>
    public static Color Background() =>
        Application.Current is { } app && app.Resources.TryGetValue(Surface, out var value) && value is Color color
            ? color
            : Colors.White;

    /// <summary>The side of a picture in the pixels of this display, within what the page will draw.</summary>
    public static int Pixels()
    {
        var density = DeviceDisplay.Current.MainDisplayInfo.Density;
        return (int)Math.Clamp(Math.Ceiling(Side * (density > 0 ? density : 1)), 64, 384);
    }
}
