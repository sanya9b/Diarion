using System.ComponentModel;
using Diarion.Resources.Styles;
using Diarion.ViewModels.Workouts;

namespace Diarion.Views;

/// <summary>
/// The page of the training plan (spec 22, phase D). It reads the plan each time it is seen, and
/// the system "back" leaves the way the cross does. The page's own part is where it is read from
/// once a plan is left, and how what stands under a choice comes when the choice is another one.
/// </summary>
public partial class WorkoutPlanPage : ContentPage
{
    /// <summary>How far the weeks rise into place when another plan comes into hand.</summary>
    private const double WeeksRise = 6;

    private readonly WorkoutPlanViewModel _viewModel;

    /// <summary>True once the page has shown what it read: what changes before that is not a change to see.</summary>
    private bool _shown;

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
        _shown = true;
    }

    protected override void OnDisappearing()
    {
        _shown = false;
        base.OnDisappearing();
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
        switch (e.PropertyName)
        {
            case nameof(WorkoutPlanViewModel.IsFollowing):
                _ = Body.ScrollToAsync(0, 0, false);
                break;
            case nameof(WorkoutPlanViewModel.PlanId) when _shown && _viewModel.IsChoosing:
                _ = ShowWeeksAnewAsync();
                break;
            case nameof(WorkoutPlanViewModel.GoalAbout) when _shown:
                _ = ShowGoalNoteAsync();
                break;
        }
    }

    /// <summary>
    /// Another plan in hand: every week under the choice is another week, all at once. A quick
    /// fade from half there, with a small rise, says that they changed. A day added or taken away
    /// does not do this: the weeks stay the same weeks. With motion reduced they do not rise.
    /// </summary>
    private async Task ShowWeeksAnewAsync()
    {
        WeeksList.CancelAnimations();
        WeeksList.Opacity = 0.4;
        WeeksList.TranslationY = Motion.Offset(WeeksRise);
        await Task.WhenAll(
            WeeksList.FadeToAsync(1, Motion.FastMs, Motion.EaseOut),
            WeeksList.TranslateToAsync(0, 0, Motion.FastMs, Motion.EaseOut));
    }

    /// <summary>Another goal has another line under the goals: it fades in where it stands.</summary>
    private async Task ShowGoalNoteAsync()
    {
        GoalNote.CancelAnimations();
        GoalNote.Opacity = 0;
        await GoalNote.FadeToAsync(1, Motion.FastMs, Motion.EaseOut);
    }

    private void OnCloseTapped(object? sender, TappedEventArgs e) => _viewModel.CloseCommand.Execute(null);
}
