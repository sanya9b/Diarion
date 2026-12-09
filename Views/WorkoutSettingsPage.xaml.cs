using System.ComponentModel;
using Diarion.Resources.Styles;
using Diarion.ViewModels.Workouts;

namespace Diarion.Views;

/// <summary>
/// The settings of the module (spec 22, D17). The page's own part is how tall the figure stands,
/// where the knobs of the switches are, how the reminder's time comes into view, and a figure that
/// rests while nobody sees the page.
/// </summary>
public partial class WorkoutSettingsPage : ContentPage
{
    /// <summary>The share of the page the figure takes: about a quarter, as in a session.</summary>
    private const double FigureShare = 0.28;
    private const double FigureMinHeight = 180;
    private const double FigureMaxHeight = 320;

    /// <summary>How far a knob goes: the track less its outline, its padding and the knob, as the markup has them.</summary>
    private const double KnobTravel = 18;

    private readonly WorkoutSettingsViewModel _viewModel;

    /// <summary>True once the page shows what the profile holds: from then on a knob moves because of a press.</summary>
    private bool _isShown;

    public WorkoutSettingsPage(WorkoutSettingsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
        _viewModel.PropertyChanged += OnViewModelChanged;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        Figure.IsPlaying = true;

        _isShown = false;
        await Diarion.Services.PageLoadGuard.RunAsync(this, () => _viewModel.LoadAsync());
        PlaceKnobs(animated: false);
        _isShown = true;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        Figure.IsPlaying = false;
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (height > 0) Figure.HeightRequest = Math.Clamp(height * FigureShare, FigureMinHeight, FigureMaxHeight);
    }

    /// <summary>The system "back" leaves the way the cross does: after what was chosen is kept.</summary>
    protected override bool OnBackButtonPressed()
    {
        _viewModel.CloseCommand.Execute(null);
        return true;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(WorkoutSettingsViewModel.IsVoiceEnabled):
                PlaceKnob(VoiceKnob, _viewModel.IsVoiceEnabled, _isShown);
                break;
            case nameof(WorkoutSettingsViewModel.IsSoundsEnabled):
                PlaceKnob(SoundsKnob, _viewModel.IsSoundsEnabled, _isShown);
                break;
            case nameof(WorkoutSettingsViewModel.IsReminderEnabled):
                PlaceKnob(ReminderKnob, _viewModel.IsReminderEnabled, _isShown);
                RevealReminderTime();
                break;
        }
    }

    /// <summary>
    /// The time of the reminder appears under the switch that was just pressed: the card grows at
    /// once, and the row fades in so that it does not simply pop up. A fade moves nothing, so it
    /// stays with motion reduced; on the way into the page the row is simply there.
    /// </summary>
    private void RevealReminderTime()
    {
        ReminderTimeRow.CancelAnimations();
        Choices.SizeChanged -= OnChoicesGrew;
        if (!_isShown || !_viewModel.IsReminderEnabled)
        {
            ReminderTimeRow.Opacity = 1;
            return;
        }

        ReminderTimeRow.Opacity = 0;
        _ = ReminderTimeRow.FadeToAsync(1, Motion.FastMs, Motion.EaseOut);

        // The row is the last thing on the page, and the switch above it is usually pressed at
        // the bottom edge: once the page has grown by the row, it stands at its end, so that the
        // time is seen and not only made.
        Choices.SizeChanged += OnChoicesGrew;
    }

    private void OnChoicesGrew(object? sender, EventArgs e)
    {
        Choices.SizeChanged -= OnChoicesGrew;
        _ = Body.ScrollToAsync(0, Math.Max(0, Choices.Height - Body.Height), false);
    }

    private void PlaceKnobs(bool animated)
    {
        PlaceKnob(VoiceKnob, _viewModel.IsVoiceEnabled, animated);
        PlaceKnob(SoundsKnob, _viewModel.IsSoundsEnabled, animated);
        PlaceKnob(ReminderKnob, _viewModel.IsReminderEnabled, animated);
    }

    /// <summary>
    /// A knob at the end that says "on" or at the one that says "off". A switch pressed is a state
    /// that changed under the finger, so the knob travels there, quickly and without a bounce; on
    /// the way in, or with motion reduced, it is simply there.
    /// </summary>
    private static void PlaceKnob(View knob, bool on, bool animated)
    {
        var x = on ? KnobTravel : 0;
        knob.CancelAnimations();
        if (!animated || Motion.ReduceMotion)
        {
            knob.TranslationX = x;
            return;
        }

        _ = knob.TranslateToAsync(x, 0, Motion.FastMs, Motion.EaseOut);
    }

    private void OnCloseTapped(object? sender, TappedEventArgs e) => _viewModel.CloseCommand.Execute(null);
}
