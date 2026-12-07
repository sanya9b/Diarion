using System.ComponentModel;
using Diarion.Resources.Styles;
using Diarion.ViewModels.Workouts;

namespace Diarion.Views;

/// <summary>
/// The workouts module's own screen (spec 22, R11). The page's own part is the list of exercises
/// that "Start" brings up: how it comes and goes, and how tall it may be.
/// </summary>
public partial class WorkoutsPage : ContentPage
{
    /// <summary>The share of the page the list of exercises may take: the twelve rows of a full circle fit a phone without scrolling.</summary>
    private const double ListShare = 0.56;

    /// <summary>What the sheet needs besides the list (its heading, the pace line, the button) and a strip of the page above it.</summary>
    private const double SheetChrome = 300;

    private readonly WorkoutsViewModel _viewModel;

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
        if (!_viewModel.IsPreviewOpen) PreviewOverlay.IsVisible = false;

        // Every time: a session that has just ended changes the streak and the list.
        await Diarion.Services.PageLoadGuard.RunAsync(this, () => _viewModel.LoadAsync());
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);

        // A list in a sheet that sizes to its content asks for its whole length; without a limit
        // a long session pushes the button under it past the bottom edge.
        // On a short screen the share alone would still be too much: the button comes first.
        if (height > 0) PreviewList.MaximumHeightRequest = Math.Max(0, Math.Min(height * ListShare, height - SheetChrome));
    }

    /// <summary>The system "back" closes the list first, and the page only when there is no list.</summary>
    protected override bool OnBackButtonPressed()
    {
        if (!_viewModel.IsPreviewOpen) return base.OnBackButtonPressed();

        _viewModel.ClosePreviewCommand.Execute(null);
        return true;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(WorkoutsViewModel.IsPreviewOpen)) return;

        _ = _viewModel.IsPreviewOpen ? ShowPreviewAsync() : HidePreviewAsync();
    }

    /// <summary>
    /// The scrim fades in and the sheet comes up from the bottom edge. With motion reduced the
    /// sheet does not travel and fades in where it stands.
    /// </summary>
    private async Task ShowPreviewAsync()
    {
        PreviewScrim.Opacity = 0;
        PreviewSheet.Opacity = Motion.ReduceMotion ? 0 : 1;
        PreviewSheet.TranslationY = Motion.Offset(SheetTravel());
        PreviewOverlay.IsVisible = true;

        await Task.WhenAll(
            PreviewScrim.FadeToAsync(1, Motion.OverlayMs, Motion.EaseOut),
            PreviewSheet.FadeToAsync(1, Motion.OverlayMs, Motion.EaseOut),
            PreviewSheet.TranslateToAsync(0, 0, Motion.OverlayMs, Motion.Sheet));
    }

    /// <summary>The way it came, and quicker. Opened again before it is gone, it stays.</summary>
    private async Task HidePreviewAsync()
    {
        await Task.WhenAll(
            PreviewScrim.FadeToAsync(0, Motion.StandardMs, Motion.EaseOut),
            PreviewSheet.FadeToAsync(Motion.ReduceMotion ? 0 : 1, Motion.StandardMs, Motion.EaseOut),
            PreviewSheet.TranslateToAsync(0, Motion.Offset(SheetTravel()), Motion.StandardMs, Motion.EaseOut));

        if (!_viewModel.IsPreviewOpen) PreviewOverlay.IsVisible = false;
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

    private void OnPreviewCloseTapped(object? sender, TappedEventArgs e) => _viewModel.ClosePreviewCommand.Execute(null);

    private async void OnCloseTapped(object? sender, TappedEventArgs e)
    {
        if (Shell.Current != null)
        {
            await Shell.Current.GoToAsync("..");
        }
    }
}
