using System.Linq;
using Diarion.ViewModels.Workouts;

namespace Diarion.Views;

/// <summary>
/// A session of sets: here a day of a program to a result (spec 22, R18). The page reads the
/// session when it first appears and hands every way out to the view model, which knows whether
/// there is anything to ask about.
/// </summary>
public partial class WorkoutProgressionSessionPage : ContentPage
{
    private readonly SetSessionViewModel _viewModel;

    public WorkoutProgressionSessionPage(ProgressionSessionViewModel viewModel)
        : this((SetSessionViewModel)viewModel)
    {
    }

    /// <summary>The same page over any session of sets: what the sets are of is the view model's.</summary>
    protected WorkoutProgressionSessionPage(SetSessionViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        // The page appears again each time the app comes back to the front; a day that is
        // already under way is left alone by the view model.
        await Diarion.Services.PageLoadGuard.RunAsync(this, () => _viewModel.LoadAsync());
    }

    /// <summary>
    /// The page left the screen. When something was put on top of it (the lock, a dialog) it is
    /// still in the stack and the day goes on; when it is gone without the person having closed
    /// it, a link from a widget took the app elsewhere, the day ends as it stands, with the sets
    /// that were done kept.
    /// </summary>
    protected override void OnNavigatedFrom(NavigatedFromEventArgs args)
    {
        base.OnNavigatedFrom(args);

        Dispatcher.Dispatch(() =>
        {
            var modals = Shell.Current?.Navigation?.ModalStack;
            if (modals is not null && modals.Contains(this)) return;

            _ = Diarion.Services.PageLoadGuard.RunAsync(this, () => _viewModel.LeftAsync());
        });
    }

    /// <summary>The system "back" is the same way out as the cross.</summary>
    protected override bool OnBackButtonPressed()
    {
        Close();
        return true;
    }

    private void OnCloseTapped(object? sender, TappedEventArgs e) => Close();

    /// <summary>
    /// The field of the open set is touched: the whole number in it is selected, so that what is
    /// typed replaces it and does not land beside it. Done a turn later, after the platform has
    /// put its own cursor where the finger was.
    /// </summary>
    private void OnNumberFocused(object? sender, FocusEventArgs e)
    {
        if (sender is not Entry field) return;

        Dispatcher.Dispatch(() =>
        {
            if (!field.IsFocused) return;

            field.CursorPosition = 0;
            field.SelectionLength = field.Text?.Length ?? 0;
        });
    }

    private void Close()
    {
        if (_viewModel.CloseCommand.CanExecute(null))
        {
            _viewModel.CloseCommand.Execute(null);
        }
    }
}
