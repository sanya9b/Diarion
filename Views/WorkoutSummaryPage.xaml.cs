using Diarion.ViewModels.Workouts;

namespace Diarion.Views;

/// <summary>The screen after a session (spec 22, D5).</summary>
public partial class WorkoutSummaryPage : ContentPage
{
    private readonly WorkoutSummaryViewModel _viewModel;

    public WorkoutSummaryPage(WorkoutSummaryViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;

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

    private void OnCloseTapped(object? sender, TappedEventArgs e)
    {
        if (_viewModel.DoneCommand.CanExecute(null))
        {
            _viewModel.DoneCommand.Execute(null);
        }
    }
}
