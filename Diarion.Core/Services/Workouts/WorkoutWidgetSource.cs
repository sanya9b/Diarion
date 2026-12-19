using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models.Widgets;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services.Widgets;

namespace Diarion.Services.Workouts;

/// <summary>The workout section of the widget snapshot (spec 22, R13), worked out from the diary.</summary>
public interface IWorkoutWidgetSource
{
    /// <summary>
    /// What the "Workouts" widget says on <paramref name="today"/>. <paramref name="withText"/> is the
    /// top privacy level (spec 20, D2): only there may the name a person gave a workout they built
    /// appear; below it such a workout is "your own workout".
    /// </summary>
    Task<WidgetWorkout> BuildAsync(DateTime today, bool withText);
}

/// <inheritdoc />
/// <remarks>
/// One thing at a time, the first of these that holds:
/// <list type="number">
/// <item>a workout of the plan waits today: its name, and "Start";</item>
/// <item>a workout was done today: the last one, its time and how it felt;</item>
/// <item>a plan is being followed and today is a day of rest: the day the next workout falls on, and its name;</item>
/// <item>otherwise the workout in hand, the one the module's screen would open with, and "Start".</item>
/// </list>
/// The same reads the module's screen and the day's block make, so the widget cannot disagree with them.
/// </remarks>
public sealed class WorkoutWidgetSource : IWorkoutWidgetSource
{
    private readonly IWorkoutService _workouts;
    private readonly IProfileService _profiles;
    private readonly IWorkoutCatalog _catalog;

    public WorkoutWidgetSource(IWorkoutService workouts, IProfileService profiles, IWorkoutCatalog catalog)
    {
        _workouts = workouts;
        _profiles = profiles;
        _catalog = catalog;
    }

    public async Task<WidgetWorkout> BuildAsync(DateTime today, bool withText)
    {
        var day = today.Date;
        var culture = AppResources.Culture ?? CultureInfo.CurrentUICulture;
        var overview = await _workouts.GetOverviewAsync(day);
        var plan = overview.ActivePlan;
        var streak = overview.Streak.Length;

        WidgetWorkout Section(string state, string caption, Name name, string hint) => new()
        {
            State = state,
            Caption = caption,
            Title = name.Text,
            OwnTitle = name.IsOwn,
            Hint = hint,
            StreakDays = streak,
            StreakLabel = streak == 0
                ? AppResources.WidgetWorkoutStreakNone
                : string.Format(culture, WidgetSnapshotService.PluralDays(streak), streak)
        };

        if (plan is not null && plan.IsDueOn(day) && plan.NextDay is { } due)
        {
            // A plan is a schedule of shipped programs: the name is the app's, not the person's.
            return Section(
                WidgetWorkoutStates.Due, AppResources.WorkoutDayPlanCaption,
                Shipped(due.Workout), AppResources.WorkoutStartButton);
        }

        var done = (await _workouts.GetSessionsAsync(day, day)).Where(session => session.Counts).LastOrDefault();
        if (done is not null)
        {
            var name = done.IsCustom ? Own(WorkoutText.SessionName(done), withText) : new Name(WorkoutText.SessionName(done), false);
            return Section(WidgetWorkoutStates.Done, AppResources.WidgetWorkoutDone, name, WorkoutText.SessionDetail(done));
        }

        if (plan?.NextDay is { } next && plan.NextTrainingDate(day) is { } date)
        {
            var when = date == day.AddDays(1)
                ? AppResources.WorkoutPlanTomorrow
                : culture.DateTimeFormat.GetDayName(date.DayOfWeek);
            return Section(
                WidgetWorkoutStates.Rest, string.Format(culture, AppResources.WidgetWorkoutNextFormat, when),
                Shipped(next.Workout), string.Empty);
        }

        return Section(
            WidgetWorkoutStates.Idle, AppResources.WidgetWorkoutIdle,
            await InHandAsync(withText), AppResources.WorkoutStartButton);
    }

    /// <summary>A workout's name, and whether the person wrote it.</summary>
    private readonly record struct Name(string Text, bool IsOwn);

    private static Name Shipped(string workoutId) => new(WorkoutText.WorkoutName(workoutId), false);

    /// <summary>The name of a workout the person built: theirs at the top level, "your own workout" below it.</summary>
    private static Name Own(string name, bool withText) =>
        withText ? new Name(name, true) : new Name(AppResources.WidgetWorkoutOwn, false);

    /// <summary>
    /// The name of the workout the module's screen opens with: the one the profile remembers when the
    /// screen still offers it, otherwise the first on offer, exactly as the screen itself decides.
    /// </summary>
    private async Task<Name> InHandAsync(bool withText)
    {
        var chosen = (await _profiles.GetUserProfileAsync()).WorkoutId;

        if (chosen is not null && chosen.StartsWith(CustomWorkout.DefinitionIdPrefix, StringComparison.Ordinal))
        {
            var built = (await _workouts.GetCustomWorkoutsAsync()).FirstOrDefault(custom =>
                custom.DefinitionId == chosen
                && custom.Exercises.Count > 0
                && custom.Exercises.All(id => _catalog.FindExercise(id) is not null));
            if (built is not null) return Own(built.Name, withText);
        }

        var shipped = _catalog.FeaturedWorkouts.FirstOrDefault(workout => workout.Id == chosen)
            ?? _catalog.FeaturedWorkouts[0];
        return Shipped(shipped.Id);
    }
}
