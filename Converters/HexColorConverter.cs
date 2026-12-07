using System;
using System.Globalization;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace Diarion.Converters;

/// <summary>
/// A colour kept as "#RRGGBB" text, the way the profile keeps the figure's colours, turned into a
/// <see cref="Color"/> for a control. Nothing, or text that is not a colour, stays nothing: the
/// control then keeps the colour it has of its own.
/// </summary>
public sealed class HexColorConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string text && Color.TryParse(text, out var color) ? color : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        (value as Color)?.ToHex();
}
