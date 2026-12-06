using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;
using Diarion.Controls;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Services;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;

namespace Diarion.Views;

/// <summary>
/// The phase 0 harness of spec 22. Handlers live here on purpose: there is no behaviour to test,
/// only a figure to look at, and the page is deleted when the real session screen arrives.
/// </summary>
public partial class FigurePrototypePage : ContentPage
{
    public const string Route = "FigurePrototype";

    private readonly IProfileService _profiles;

    // from the page being built to the figure's first frame: the "first frame" number of R8
    private readonly Stopwatch _sinceOpened = Stopwatch.StartNew();

    public FigurePrototypePage(IProfileService profiles)
    {
        _profiles = profiles;
        InitializeComponent();
        Figure.PropertyChanged += OnFigurePropertyChanged;

        // The colours the appearance settings will offer (spec 22, D17). "auto" before each row is
        // the colour the figure comes with, the same on every theme.
        AddSwatches("skin", FigureAppearance.SkinTones, color => Figure.SkinColor = color);
        AddSwatches("hair", FigureAppearance.HairColors, color => Figure.HairColor = color);
        AddSwatches("shirt", FigureAppearance.ClothingColors, color => Figure.ShirtColor = color);
        AddSwatches("shorts", FigureAppearance.ClothingColors, color => Figure.ShortsColor = color);

        _ = ShowDefaultFigureAsync();
    }

    /// <summary>The figure a person sees before choosing one: the profile's sex decides (spec 22, D17).</summary>
    private async Task ShowDefaultFigureAsync()
    {
        var gender = GenderType.NotSpecified;
        try
        {
            gender = (await _profiles.GetUserProfileAsync()).Gender;
        }
        catch (Exception)
        {
            // a harness still has to show a figure when the profile cannot be read
        }

        Show(FigureAppearance.DefaultFigure(gender));
    }

    private void Show(ExerciseFigure figure)
    {
        Figure.Figure = figure;
        FigureButton.Text = figure == ExerciseFigure.Male ? "male" : "female";
    }

    private void OnFigurePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != ExerciseFigureView.StatusProperty.PropertyName) return;

        var status = Figure.Status.ToString().ToLowerInvariant();
        StatusLabel.Text = Figure.Status switch
        {
            ExerciseFigureStatus.Ready => $"{status} in {_sinceOpened.ElapsedMilliseconds} ms",
            ExerciseFigureStatus.Failed => $"{status}: {Figure.Failure}",
            _ => status
        };

        // The simulator run in CI has no eyes: it reads this line from the app's standard output.
        Console.WriteLine($"figure: {StatusLabel.Text}");
    }

    private void AddSwatches(string surface, IEnumerable<string> colors, Action<Color?> pick)
    {
        var row = new HorizontalStackLayout { Spacing = 8 };

        var name = new Label { Text = surface, WidthRequest = 42, FontSize = 12, VerticalTextAlignment = TextAlignment.Center };
        name.SetDynamicResource(Label.TextColorProperty, "Theme_Ocean_Dust");
        row.Children.Add(name);

        row.Children.Add(Swatch(null, () => pick(null)));
        foreach (var hex in colors)
        {
            var color = Color.FromArgb(hex);
            row.Children.Add(Swatch(color, () => pick(color)));
        }

        Swatches.Children.Add(row);
    }

    private static Border Swatch(Color? color, Action tapped)
    {
        var swatch = new Border
        {
            WidthRequest = color is null ? 44 : 30,
            HeightRequest = 30,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 15 },
            BackgroundColor = color ?? Colors.Transparent
        };
        swatch.SetDynamicResource(Border.StrokeProperty, "Theme_Ocean_Dust");

        if (color is null)
        {
            var auto = new Label
            {
                Text = "auto",
                FontSize = 11,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center
            };
            auto.SetDynamicResource(Label.TextColorProperty, "Theme_Ocean_Dust");
            swatch.Content = auto;
        }

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => tapped();
        swatch.GestureRecognizers.Add(tap);
        return swatch;
    }

    private void OnSquatClicked(object? sender, EventArgs e) => Figure.Exercise = "squat";

    private void OnPlankClicked(object? sender, EventArgs e) => Figure.Exercise = "plank";

    private void OnPlayClicked(object? sender, EventArgs e)
    {
        Figure.IsPlaying = !Figure.IsPlaying;
        PlayButton.Text = Figure.IsPlaying ? "pause" : "play";
    }

    private void OnFigureClicked(object? sender, EventArgs e) =>
        Show(Figure.Figure == ExerciseFigure.Male ? ExerciseFigure.Female : ExerciseFigure.Male);

    private async void OnCloseTapped(object? sender, TappedEventArgs e)
    {
        if (Shell.Current != null)
        {
            await Shell.Current.GoToAsync("..");
        }
    }
}
