using Diarion.ViewModels.Workouts;

namespace Diarion.Views;

/// <summary>The workouts module's own screen (spec 22, R11).</summary>
public partial class WorkoutsPage : ContentPage
{
    private readonly WorkoutsViewModel _viewModel;

    public WorkoutsPage(WorkoutsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        // Every time: a session that has just ended changes the streak and the list.
        await Diarion.Services.PageLoadGuard.RunAsync(this, () => _viewModel.LoadAsync());
    }

    private async void OnCloseTapped(object? sender, TappedEventArgs e)
    {
        if (Shell.Current != null)
        {
            await Shell.Current.GoToAsync("..");
        }
    }
}
