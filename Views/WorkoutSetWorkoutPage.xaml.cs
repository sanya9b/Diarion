using System.ComponentModel;
using Diarion.Resources.Styles;
using Diarion.ViewModels.Workouts;

namespace Diarion.Views;

/// <summary>
/// The screen of one workout by sets (spec 22, R19), before its start. It reads the workout each
/// time it is seen; the system "back" leaves the way the cross does.
/// </summary>
public partial class WorkoutSetWorkoutPage : ContentPage
{
    private readonly SetWorkoutViewModel _viewModel;

    /// <summary>How far the knob of a switch goes: the track without the knob and the padding.</summary>
    private const double KnobTravel = 18;

    /// <summary>The screen has read its workout: from here on a change of a switch is the person's press.</summary>
    private bool _loaded;

    public WorkoutSetWorkoutPage(SetWorkoutViewModel viewModel)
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
        PlaceKnob(WarmupKnob, _viewModel.IsWarmupOn, animated: false);
        PlaceKnob(StretchKnob, _viewModel.IsStretchOn, animated: false);
        _loaded = true;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SetWorkoutViewModel.IsWarmupOn)) PlaceKnob(WarmupKnob, _viewModel.IsWarmupOn, animated: _loaded);
        if (e.PropertyName == nameof(SetWorkoutViewModel.IsStretchOn)) PlaceKnob(StretchKnob, _viewModel.IsStretchOn, animated: _loaded);
    }

    /// <summary>
    /// The knob of a switch, where the answer puts it. It slides when the person has just pressed
    /// the row; it is simply there as the screen opens, and with motion reduced.
    /// </summary>
    private static void PlaceKnob(Border knob, bool on, bool animated)
    {
        var x = on ? KnobTravel : 0;
        knob.CancelAnimations();
        if (!animated || Motion.ReduceMotion || knob.TranslationX == x)
        {
            knob.TranslationX = x;
            return;
        }

        _ = knob.TranslateToAsync(x, 0, Motion.FastMs, Motion.EaseOut);
    }

    protected override bool OnBackButtonPressed()
    {
        _viewModel.CloseCommand.Execute(null);
        return true;
    }

    private void OnCloseTapped(object? sender, TappedEventArgs e) => _viewModel.CloseCommand.Execute(null);
}
