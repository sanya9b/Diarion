using System.ComponentModel;
using Diarion.Resources.Styles;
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

    /// <summary>How far the knob of the switch goes: the track without the knob and the padding.</summary>
    private const double KnobTravel = 18;

    /// <summary>The screen has read its program: from here on a change of the switch is the person's press.</summary>
    private bool _loaded;

    public WorkoutProgressionPage(ProgressionViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
        _viewModel.PropertyChanged += OnViewModelChanged;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _loaded = false;
        await Diarion.Services.PageLoadGuard.RunAsync(this, () => _viewModel.LoadAsync());
        PlaceKnob(animated: false);
        _loaded = true;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProgressionViewModel.IsWarmupOn)) PlaceKnob(animated: _loaded);
    }

    /// <summary>
    /// The knob of the warm-up's switch, where the answer puts it. It slides when the person has
    /// just pressed the row; it is simply there as the screen opens, and with motion reduced.
    /// </summary>
    private void PlaceKnob(bool animated)
    {
        var x = _viewModel.IsWarmupOn ? KnobTravel : 0;
        WarmupKnob.CancelAnimations();
        if (!animated || Motion.ReduceMotion || WarmupKnob.TranslationX == x)
        {
            WarmupKnob.TranslationX = x;
            return;
        }

        _ = WarmupKnob.TranslateToAsync(x, 0, Motion.FastMs, Motion.EaseOut);
    }

    protected override bool OnBackButtonPressed()
    {
        _viewModel.CloseCommand.Execute(null);
        return true;
    }

    private void OnCloseTapped(object? sender, TappedEventArgs e) => _viewModel.CloseCommand.Execute(null);
}
