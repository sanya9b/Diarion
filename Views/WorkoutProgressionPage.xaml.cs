using Diarion.ViewModels.Workouts;

namespace Diarion.Views;

/// <summary>
/// The screen of one program to a result (spec 22, R18). It reads the program each time it is
/// seen, so coming back from a day shows where the day left the person; the system "back" leaves
/// the way the cross does.
/// </summary>
public partial class WorkoutProgressionPage : ContentPage
{
    private readonly ProgressionViewModel _viewModel;

    public WorkoutProgressionPage(ProgressionViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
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

    private void OnCloseTapped(object? sender, TappedEventArgs e) => _viewModel.CloseCommand.Execute(null);
}
