using System.Linq;
using Diarion.ViewModels.Workouts;

namespace Diarion.Views;

/// <summary>
/// The session screen (spec 22, R11). The page starts the session when it first appears and hands
/// every way out to the view model, which knows whether there is anything to ask about.
/// </summary>
public partial class WorkoutSessionPage : ContentPage
{
    private readonly WorkoutSessionViewModel _viewModel;

    public WorkoutSessionPage(WorkoutSessionViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        // The page appears again each time the app comes back to the front; a session that is
        // already running is left alone by the view model.
        await Diarion.Services.PageLoadGuard.RunAsync(this, () => _viewModel.StartAsync());
    }

    /// <summary>
    /// The page left the screen. When something was put on top of it (the lock, a dialog page) it
    /// is still in the stack and the session goes on; when it is gone without the person having
    /// closed it — a link from a widget took the app elsewhere — the session is broken off, or
    /// its voice would go on counting with no screen to stop it from.
    /// </summary>
    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);

        Dispatcher.Dispatch(() =>
        {
            var modals = Shell.Current?.Navigation?.ModalStack;
            if (modals is not null && modals.Contains(this)) return;

            _ = Diarion.Services.PageLoadGuard.RunAsync(this, () => _viewModel.AbandonAsync());
        });
    }

    /// <summary>The system "back" is the same way out as the ✕.</summary>
    protected override bool OnBackButtonPressed()
    {
        Close();
        return true;
    }

    private void OnCloseTapped(object? sender, TappedEventArgs e) => Close();

    private void Close()
    {
        if (_viewModel.CloseCommand.CanExecute(null))
        {
            _viewModel.CloseCommand.Execute(null);
        }
    }
}
