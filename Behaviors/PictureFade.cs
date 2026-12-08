using System.ComponentModel;
using Diarion.Resources.Styles;
using Microsoft.Maui.Controls;

namespace Diarion.Behaviors;

/// <summary>
/// Attached switch for a picture that may arrive after the screen is up:
/// <c>behaviors:PictureFade.IsEnabled="True"</c> on an <see cref="Image"/>. A picture that comes
/// while its tile is already on screen fades in, on the <see cref="Motion"/> tokens, so that a
/// dozen tiles filling one after another do not blink. A picture that is there when the tile is
/// made is simply there: the first bind shows what was already true, and does not perform it.
/// Opacity only, so reduce motion has nothing to take away.
/// </summary>
public static class PictureFade
{
    public static readonly BindableProperty IsEnabledProperty = BindableProperty.CreateAttached(
        "IsEnabled", typeof(bool), typeof(PictureFade), false, propertyChanged: OnIsEnabledChanged);

    public static bool GetIsEnabled(BindableObject view) => (bool)view.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(BindableObject view, bool value) => view.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is not Image image)
            return;

        image.PropertyChanged -= OnImageChanged;
        if ((bool)newValue)
            image.PropertyChanged += OnImageChanged;
    }

    private static void OnImageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != Image.SourceProperty.PropertyName || sender is not Image image)
            return;

        image.CancelAnimations();
        if (image.Source is null || !image.IsLoaded)
        {
            image.Opacity = 1;
            return;
        }

        image.Opacity = 0;
        _ = image.FadeToAsync(1, Motion.StandardMs, Motion.EaseOut);
    }
}
