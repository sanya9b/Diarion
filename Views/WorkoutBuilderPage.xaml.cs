using System.Collections.Specialized;
using System.ComponentModel;
using Diarion.Resources.Styles;
using Diarion.ViewModels.Workouts;

namespace Diarion.Views;

/// <summary>
/// The builder of a workout of the person's own (spec 22). The page's own part is the sheet with
/// the library (how it comes and goes, how tall it is) and the way two rows change places.
/// </summary>
public partial class WorkoutBuilderPage : ContentPage
{
    /// <summary>The share of the page the library takes: most of it, with a strip of the workout left above.</summary>
    private const double PickerShare = 0.86;

    /// <summary>The margin of the sheet and the gap between the two tiles of a row, as the markup has them.</summary>
    private const double SheetMargin = 24;
    private const double TileGap = 12;

    private readonly WorkoutBuilderViewModel _viewModel;

    public WorkoutBuilderPage(WorkoutBuilderViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
        _viewModel.PropertyChanged += OnViewModelChanged;

        // After the binding above: the list of rows hears of a change first and has its rows in
        // their new places by the time this page is told.
        _viewModel.Rows.CollectionChanged += OnRowsChanged;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        // The same text the module's screen uses, so the pictures drawn there are found here.
        _viewModel.PictureStyle = WorkoutPictures.Style();
        await Diarion.Services.PageLoadGuard.RunAsync(this, () => _viewModel.LoadAsync());
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width > 0) Resources["TileWidth"] = Math.Floor((width - 2 * SheetMargin - TileGap) / 2);
        if (height > 0) PickerSheet.HeightRequest = height * PickerShare;
    }

    /// <summary>The system "back" closes the library first, and asks before changes are lost.</summary>
    protected override bool OnBackButtonPressed()
    {
        _viewModel.CloseCommand.Execute(null);
        return true;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkoutBuilderViewModel.IsPickerOpen))
        {
            _ = _viewModel.IsPickerOpen ? ShowPickerAsync() : HidePickerAsync();
        }
    }

    /// <summary>
    /// Two rows change places: each slides from where it was, quickly, so the eye keeps the one it
    /// moved. The list has already put them in their new places; they are set back by the distance
    /// they jumped and let go. With motion reduced they simply change places.
    /// </summary>
    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Move || Motion.ReduceMotion) return;

        var from = e.OldStartingIndex;
        var to = e.NewStartingIndex;
        var rows = RowsList.Children;
        if (from < 0 || to < 0 || from == to || rows.Count != _viewModel.Rows.Count || Math.Max(from, to) >= rows.Count) return;

        // The row that was moved is a new view in its new place; the one it passed is the view it
        // always was, now where the moved one stood.
        if (rows[to] is not View moved || rows[from] is not View passed || passed.Height <= 0) return;

        var step = (passed.Height + RowsList.Spacing) * (from - to);
        Slide(moved, step);
        Slide(passed, -step);
    }

    private static void Slide(View row, double from)
    {
        row.CancelAnimations();
        row.TranslationY = from;
        _ = row.TranslateToAsync(0, 0, Motion.PressMs, Motion.EaseInOut);
    }

    /// <summary>The scrim fades in and the library comes up from the bottom edge, from its beginning. With motion reduced it fades in where it stands.</summary>
    private async Task ShowPickerAsync()
    {
        PickerScrim.Opacity = 0;
        PickerSheet.Opacity = Motion.ReduceMotion ? 0 : 1;
        PickerSheet.TranslationY = Motion.Offset(SheetTravel());
        PickerOverlay.IsVisible = true;
        _ = PickerList.ScrollToAsync(0, 0, false);

        await Task.WhenAll(
            PickerScrim.FadeToAsync(1, Motion.OverlayMs, Motion.EaseOut),
            PickerSheet.FadeToAsync(1, Motion.OverlayMs, Motion.EaseOut),
            PickerSheet.TranslateToAsync(0, 0, Motion.OverlayMs, Motion.Sheet));
    }

    /// <summary>The way it came, and quicker. Opened again before it is gone, it stays.</summary>
    private async Task HidePickerAsync()
    {
        await Task.WhenAll(
            PickerScrim.FadeToAsync(0, Motion.StandardMs, Motion.EaseOut),
            PickerSheet.FadeToAsync(Motion.ReduceMotion ? 0 : 1, Motion.StandardMs, Motion.EaseOut),
            PickerSheet.TranslateToAsync(0, Motion.Offset(SheetTravel()), Motion.StandardMs, Motion.EaseOut));

        if (!_viewModel.IsPickerOpen) PickerOverlay.IsVisible = false;
    }

    /// <summary>How far the sheet travels: its own height, which the page gives it.</summary>
    private double SheetTravel() => PickerSheet.Height > 0 ? PickerSheet.Height : Math.Max(0, Height * PickerShare);

    private void OnCloseTapped(object? sender, TappedEventArgs e) => _viewModel.CloseCommand.Execute(null);

    private void OnPickerCloseTapped(object? sender, TappedEventArgs e) => _viewModel.ClosePickerCommand.Execute(null);
}
