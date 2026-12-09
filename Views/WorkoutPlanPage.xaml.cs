using System.ComponentModel;
using Diarion.ViewModels.Workouts;

namespace Diarion.Views;

/// <summary>
/// The page of the training plan (spec 22, phase D). It reads the plan each time it is seen, and
/// the system "back" leaves the way the cross does. The page's own part is one thing: where it is
/// read from once a plan is left.
/// </summary>
public partial class WorkoutPlanPage : ContentPage
{
    private readonly WorkoutPlanViewModel _viewModel;

    public WorkoutPlanPage(WorkoutPlanViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
        _viewModel.PropertyChanged += OnViewModelChanged;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await Diarion.Services.PageLoadGuard.RunAsync(this, () => _viewModel.LoadAsync());
    }

    protected override bool OnBackButtonPressed()
    {
        _viewModel.CloseCommand.Execute(null);
        return true;
    }

    /// <summary>
    /// A plan left at the bottom of its page turns the page into the choice of a plan: everything
    /// on it is other than it was, so it is read from its top, not from where the button stood.
    /// </summary>
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkoutPlanViewModel.IsFollowing)) _ = Body.ScrollToAsync(0, 0, false);
    }

    private void OnCloseTapped(object? sender, TappedEventArgs e) => _viewModel.CloseCommand.Execute(null);
}
