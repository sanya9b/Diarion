using System.ComponentModel;
using Diarion.Resources.Styles;
using Diarion.ViewModels.Workouts;

namespace Diarion.Views;

/// <summary>The screen after a session (spec 22, D5).</summary>
public partial class WorkoutSummaryPage : ContentPage
{
    /// <summary>How much smaller the card of a new mark is when it starts to come in.</summary>
    private const double MarkEntranceScale = 0.96;

    private readonly WorkoutSummaryViewModel _viewModel;

    public WorkoutSummaryPage(WorkoutSummaryViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;

        // The two bubbles of the mood block are layers of this page. Each asks the block where its
        // button is at the moment it opens, and the row of faces stays live under the precise
        // states, exactly as on the home screen (MainPage.xaml.cs).
        RefinePopover.AnchorResolver = MoodBlock.GetRefineAnchor;
        RefinePopover.PassThroughResolver = MoodBlock.GetFacesRowBounds;
        HourPopover.AnchorResolver = MoodBlock.GetHourChipAnchor;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await Diarion.Services.PageLoadGuard.RunAsync(this, () => _viewModel.LoadAsync());
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkoutSummaryViewModel.HasNewMarks) && _viewModel.HasNewMarks)
        {
            _ = ShowNewMarksAsync();
        }
    }

    /// <summary>
    /// A session that earns a mark is rare, so its card may come in: from a little smaller and from
    /// nothing, once. With motion reduced it only fades. Whatever happens on the way, the card ends
    /// up fully there.
    /// </summary>
    private async Task ShowNewMarksAsync()
    {
        try
        {
            NewMarksCard.Opacity = 0;
            NewMarksCard.Scale = Motion.Scale(MarkEntranceScale);
            await Task.WhenAll(
                NewMarksCard.FadeToAsync(1, Motion.StandardMs, Motion.EaseOut),
                NewMarksCard.ScaleToAsync(1, Motion.StandardMs, Motion.EaseOut));
        }
        finally
        {
            NewMarksCard.Opacity = 1;
            NewMarksCard.Scale = 1;
        }
    }

    private void OnCloseTapped(object? sender, TappedEventArgs e)
    {
        if (_viewModel.DoneCommand.CanExecute(null))
        {
            _viewModel.DoneCommand.Execute(null);
        }
    }
}
