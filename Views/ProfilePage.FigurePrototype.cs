#if DEBUG || FIGURE_PROTO
using System;
using Microsoft.Maui.Controls;

namespace Diarion.Views;

/// <summary>
/// The way into the figure harness (spec 22, phase 0): one button above "Save", present only in
/// Debug builds and in builds made with <c>-p:DiarionFigureProto=true</c>. A store build compiles
/// none of this file, so the button cannot ship by accident. Delete the file with the harness.
/// </summary>
public partial class ProfilePage
{
    partial void AddDeveloperEntries()
    {
        if (SaveAnchor.Parent is not Layout host) return;

        var button = new Button
        {
            Text = "Figure prototype (dev)",
            Margin = new Thickness(0, 10, 0, 0)
        };
        button.Clicked += OnFigurePrototypeClicked;
        host.Children.Insert(host.Children.IndexOf(SaveAnchor), button);
    }

    private static async void OnFigurePrototypeClicked(object? sender, EventArgs e)
    {
        if (Shell.Current != null)
        {
            await Shell.Current.GoToAsync(FigurePrototypePage.Route);
        }
    }
}
#endif
