using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Views;
using Android.Widget;
using Diarion.Models.Widgets;
using Diarion.Services.Widgets;

namespace Diarion.Widgets;

/// <summary>
/// "Workouts" (spec 22, R13): one workout — the plan's that waits today, the one done today, the
/// plan's next one, or the one in hand — and the run of days under it. Which of the four it is the
/// app has already decided and worded (<see cref="WidgetWorkout"/>); the widget only lays it out.
/// </summary>
[BroadcastReceiver(Name = "org.diarion.app.widgets.WorkoutWidgetProvider", Label = "@string/widget_workout_label", Exported = true)]
[IntentFilter(new[] { AppWidgetManager.ActionAppwidgetUpdate })]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/widget_workout_info")]
public sealed class WorkoutWidgetProvider : DiarionWidgetProvider
{
    protected override int LayoutId => Resource.Layout.widget_workout;

    protected override WidgetDestination Destination => WidgetDestination.Workout;

    protected override void Render(Context context, RemoteViews views, WidgetSnapshot snapshot, WidgetPalette palette)
    {
        var workout = snapshot.Workout;
        if (workout is null)
        {
            // A file from before this widget existed (the app was updated and not opened since), or
            // a day whose workouts could not be read: the button, rather than a card with nothing on it.
            views.SetViewVisibility(Resource.Id.widget_content, ViewStates.Gone);
            views.SetViewVisibility(Resource.Id.widget_button_only, ViewStates.Visible);
            return;
        }

        var done = workout.State == WidgetWorkoutStates.Done;

        views.SetTextColor(Resource.Id.widget_workout_caption, palette.Secondary);
        views.SetTextColor(Resource.Id.widget_workout_title, palette.Text);
        // "Start" is what a tap leads to; "5:50 · Just right" is a note about what is behind.
        views.SetTextColor(Resource.Id.widget_workout_hint, done ? palette.Secondary : palette.Text);
        views.SetTextColor(Resource.Id.widget_workout_streak, palette.Text);

        views.SetTextViewText(Resource.Id.widget_workout_caption, workout.Caption);
        views.SetTextViewText(Resource.Id.widget_workout_title, workout.Title);
        views.SetTextViewText(Resource.Id.widget_workout_hint, workout.Hint);
        views.SetViewVisibility(Resource.Id.widget_workout_hint, workout.Hint.Length > 0 ? ViewStates.Visible : ViewStates.Gone);
        views.SetTextViewText(Resource.Id.widget_workout_streak, workout.StreakLabel);

        // The mark speaks of today's workout: filled once one is done, a ring while the plan's
        // waits, and absent when nothing is expected today (a day of rest, or no plan at all).
        var expected = done || workout.State == WidgetWorkoutStates.Due;
        views.SetViewVisibility(Resource.Id.widget_workout_dot, expected ? ViewStates.Visible : ViewStates.Gone);
        SetDot(views, Resource.Id.widget_workout_dot, done ? palette.Sage : null, palette);
        views.SetContentDescription(Resource.Id.widget_workout_dot, workout.Caption);
    }
}
