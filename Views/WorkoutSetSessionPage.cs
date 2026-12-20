using Diarion.ViewModels.Workouts;

namespace Diarion.Views;

/// <summary>
/// A workout by sets under way (spec 22, R19): the screen of sets, the very page a day of a
/// program to a result is done on, over the view model of a workout by sets.
/// </summary>
public sealed class WorkoutSetSessionPage : WorkoutProgressionSessionPage
{
    public WorkoutSetSessionPage(SetWorkoutSessionViewModel viewModel)
        : base(viewModel)
    {
    }
}
