using System.ComponentModel;
using Diarion.Controls;
using Diarion.Converters;
using Diarion.Resources.Localization;
using Diarion.Resources.Styles;
using Diarion.ViewModels.Workouts;

namespace Diarion.Views;

/// <summary>
/// The workouts module's own screen (spec 22, R11). The page's own part is the sheet that "Start"
/// brings up: how it comes and goes, how tall its list may be, the fade between the list and the
/// exercise a row was pressed for, and the figure, which shows that exercise and also draws the
/// small pictures of the list.
/// </summary>
public partial class WorkoutsPage : ContentPage
{
    /// <summary>The share of the page the list of exercises may take; the rest is the sheet's heading, its button and the page behind.</summary>
    private const double ListShare = 0.56;

    /// <summary>What the sheet needs besides the list (its heading, the pace line, the button) and a strip of the page above it.</summary>
    private const double SheetChrome = 300;

    /// <summary>The least room the exercise on show asks for: its figure, its name and the way back.</summary>
    private const double ExerciseRoom = 320;

    /// <summary>The side of a row's picture, as the markup has it.</summary>
    private const double PictureSide = 64;

    /// <summary>What the pictures stand on: the tile of a row has this colour too.</summary>
    private const string PictureSurface = "Theme_Earth_Midnight";

    /// <summary>What the figure on show stands on: the sheet.</summary>
    private const string SheetSurface = "Theme_Snow_Black";

    private readonly WorkoutsViewModel _viewModel;
    private ExerciseFigureView? _figure;
    private bool _drawing;
    private double _room;

    public WorkoutsPage(WorkoutsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
        _viewModel.PropertyChanged += OnViewModelChanged;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        // Back from a session: the list made way for it while this page was already covered.
        if (!_viewModel.IsPreviewOpen)
        {
            PreviewOverlay.IsVisible = false;
            ShowList();
        }

        // Before the load: which pictures are kept depends on what they are drawn on and how large.
        _viewModel.PictureStyle = $"{PictureColor().ToArgbHex()}/{PicturePixels()}";

        // Every time: a session that has just ended changes the streak and the list.
        await Diarion.Services.PageLoadGuard.RunAsync(this, () => _viewModel.LoadAsync());
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (height <= 0) return;

        // A list in a sheet that sizes to its content asks for its whole length; without a limit
        // a long session pushes the button under it past the bottom edge. On a short screen the
        // share alone would still be too much: the button comes first.
        _room = Math.Max(0, Math.Min(height * ListShare, height - SheetChrome));
        PreviewList.MaximumHeightRequest = _room;
        if (!_viewModel.IsExerciseShown) ExercisePanel.MinimumHeightRequest = Math.Min(ExerciseRoom, _room);
    }

    /// <summary>The system "back" goes from the exercise to the list, from the list to the page, and only then away.</summary>
    protected override bool OnBackButtonPressed()
    {
        if (!_viewModel.IsPreviewOpen) return base.OnBackButtonPressed();

        if (_viewModel.IsExerciseShown) _viewModel.HideExerciseCommand.Execute(null);
        else _viewModel.ClosePreviewCommand.Execute(null);
        return true;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(WorkoutsViewModel.IsPreviewOpen):
                _ = _viewModel.IsPreviewOpen ? ShowPreviewAsync() : HidePreviewAsync();
                break;

            case nameof(WorkoutsViewModel.IsExerciseShown):
                _ = ShowBodyAsync(_viewModel.IsExerciseShown);
                break;
        }
    }

    /// <summary>
    /// The scrim fades in and the sheet comes up from the bottom edge. With motion reduced the
    /// sheet does not travel and fades in where it stands. Once it stands, the pictures the list
    /// still lacks are drawn: not before, so making the figure does not stutter the way up.
    /// </summary>
    private async Task ShowPreviewAsync()
    {
        ShowList();
        PreviewScrim.Opacity = 0;
        PreviewSheet.Opacity = Motion.ReduceMotion ? 0 : 1;
        PreviewSheet.TranslationY = Motion.Offset(SheetTravel());
        PreviewOverlay.IsVisible = true;

        // From its beginning each time: where the list was left the last time is no place to start reading.
        _ = PreviewList.ScrollToAsync(0, 0, false);

        await Task.WhenAll(
            PreviewScrim.FadeToAsync(1, Motion.OverlayMs, Motion.EaseOut),
            PreviewSheet.FadeToAsync(1, Motion.OverlayMs, Motion.EaseOut),
            PreviewSheet.TranslateToAsync(0, 0, Motion.OverlayMs, Motion.Sheet));

        if (_viewModel.IsPreviewOpen) await DrawMissingPicturesAsync();
    }

    /// <summary>The way it came, and quicker. Opened again before it is gone, it stays.</summary>
    private async Task HidePreviewAsync()
    {
        await Task.WhenAll(
            PreviewScrim.FadeToAsync(0, Motion.StandardMs, Motion.EaseOut),
            PreviewSheet.FadeToAsync(Motion.ReduceMotion ? 0 : 1, Motion.StandardMs, Motion.EaseOut),
            PreviewSheet.TranslateToAsync(0, Motion.Offset(SheetTravel()), Motion.StandardMs, Motion.EaseOut));

        if (_viewModel.IsPreviewOpen) return;

        PreviewOverlay.IsVisible = false;
        ShowList();
    }

    /// <summary>
    /// How far the sheet travels: its own height. Before its first layout it has none, and what it
    /// would take on this page is asked of it instead.
    /// </summary>
    private double SheetTravel()
    {
        if (PreviewSheet.Height > 0) return PreviewSheet.Height;

        return Width > 0 && Height > 0 ? PreviewSheet.Measure(Width, Height).Height : 0;
    }

    /// <summary>
    /// The list gives way to the exercise a row was pressed for, or comes back: a quick fade
    /// between the two, a thing done many times in a row. The list lies over the exercise and
    /// takes the presses while it is there, so it is hidden once it has faded, and the exercise
    /// keeps the room the list had: the sheet does not change its height on the way. A sheet on
    /// its way out is left alone: it leaves as it is and is put right once it is gone.
    /// </summary>
    private async Task ShowBodyAsync(bool exercise)
    {
        if (!_viewModel.IsPreviewOpen) return;

        if (exercise)
        {
            EnsureFigure();
            ExercisePanel.MinimumHeightRequest = Math.Max(Math.Min(ExerciseRoom, _room), PreviewList.Height);
        }
        else
        {
            PreviewList.IsVisible = true;
        }

        await Task.WhenAll(
            PreviewList.FadeToAsync(exercise ? 0 : 1, Motion.FastMs, Motion.EaseOut),
            ExercisePanel.FadeToAsync(exercise ? 1 : 0, Motion.FastMs, Motion.EaseOut));

        // Pressed again meanwhile: the later press has the last word.
        if (exercise && _viewModel.IsExerciseShown && _viewModel.IsPreviewOpen) PreviewList.IsVisible = false;
    }

    /// <summary>The sheet as it opens: the list, with no fade.</summary>
    private void ShowList()
    {
        PreviewList.CancelAnimations();
        ExercisePanel.CancelAnimations();
        PreviewList.IsVisible = true;
        PreviewList.Opacity = 1;
        ExercisePanel.Opacity = 0;
        ExercisePanel.MinimumHeightRequest = Math.Min(ExerciseRoom, _room);
    }

    /// <summary>
    /// The pictures of the rows that have none yet: asked of the figure, which draws the person's
    /// own figure in the person's own colours, and handed to the view model to be kept. With every
    /// picture already kept the figure is not even made.
    /// </summary>
    private async Task DrawMissingPicturesAsync()
    {
        if (_drawing) return;

        var missing = _viewModel.MissingPictures;
        if (missing.Count == 0) return;

        _drawing = true;
        try
        {
            var pictures = await EnsureFigure().ShootAsync(missing, PicturePixels(), PictureColor());
            await _viewModel.KeepPicturesAsync(pictures);
        }
        finally
        {
            _drawing = false;
        }
    }

    /// <summary>
    /// The figure of the sheet, made the first time it is needed: a web view with a 3D scene is
    /// not what a person who only came to look at the streak should pay for.
    /// </summary>
    private ExerciseFigureView EnsureFigure()
    {
        if (_figure is not null) return _figure;

        var unavailable = new Label
        {
            Text = AppResources.WorkoutPreviewFigureUnavailable,
            FontSize = 12,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            HorizontalTextAlignment = TextAlignment.Center
        };
        unavailable.SetDynamicResource(Label.TextColorProperty, "Theme_Ocean_Dust");

        var color = new HexColorConverter();
        var figure = new ExerciseFigureView { Fallback = unavailable };
        figure.SetDynamicResource(ExerciseFigureView.SurfaceColorProperty, SheetSurface);
        figure.SetBinding(ExerciseFigureView.FigureProperty, static (WorkoutsViewModel vm) => vm.Figure);
        figure.SetBinding(ExerciseFigureView.ExerciseProperty, static (WorkoutsViewModel vm) => vm.ShownExerciseId);
        figure.SetBinding(ExerciseFigureView.IsPlayingProperty, static (WorkoutsViewModel vm) => vm.IsExerciseShown);
        figure.SetBinding(ExerciseFigureView.SkinColorProperty, static (WorkoutsViewModel vm) => vm.SkinColor, converter: color);
        figure.SetBinding(ExerciseFigureView.HairColorProperty, static (WorkoutsViewModel vm) => vm.HairColor, converter: color);
        figure.SetBinding(ExerciseFigureView.ShirtColorProperty, static (WorkoutsViewModel vm) => vm.ShirtColor, converter: color);
        figure.SetBinding(ExerciseFigureView.ShortsColorProperty, static (WorkoutsViewModel vm) => vm.ShortsColor, converter: color);

        FigureHost.Content = figure;
        _figure = figure;
        return figure;
    }

    /// <summary>The colour under the pictures in the theme in force.</summary>
    private static Color PictureColor() =>
        Application.Current is { } app && app.Resources.TryGetValue(PictureSurface, out var value) && value is Color color
            ? color
            : Colors.White;

    /// <summary>The side of a picture in the pixels of this display, within what the page will draw.</summary>
    private static int PicturePixels()
    {
        var density = DeviceDisplay.Current.MainDisplayInfo.Density;
        return (int)Math.Clamp(Math.Ceiling(PictureSide * (density > 0 ? density : 1)), 64, 384);
    }

    private void OnPreviewCloseTapped(object? sender, TappedEventArgs e) => _viewModel.ClosePreviewCommand.Execute(null);

    private async void OnCloseTapped(object? sender, TappedEventArgs e)
    {
        if (Shell.Current != null)
        {
            await Shell.Current.GoToAsync("..");
        }
    }
}
