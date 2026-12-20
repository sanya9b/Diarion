#if DEBUG || FIGURE_CHECK
using System;
using System.Diagnostics;
using System.Linq;
using Diarion.Controls;
using Diarion.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

namespace Diarion.Services;

/// <summary>
/// The figure check of the simulator run in CI (spec 22, R8). Nothing there can tap, and nobody
/// answers the notification alert the home screen waits behind, so with the variable set the app's
/// whole window is the settings page of the workouts module: a real screen that shows the figure
/// at once, and nothing else of the app starts. The figure's status goes to the console, where the
/// run reads it. Compiled into Debug builds and into builds made with
/// <c>-p:DiarionFigureCheck=true</c>; a store build has none of it.
/// <para>
/// The page is the window itself on purpose. An earlier version navigated to its page from the
/// Shell's Loaded event: fine on Windows, and on iOS the home screen stayed where it was.
/// </para>
/// <para>
/// With <c>workouts</c> in the variable the window is the workouts screen itself. Beside a made-up
/// watch (<c>DIARION_SANDBOX_WATCH</c>) that is how the films the watch app ships with are drawn
/// anew with no hand on the mouse: see the summary of <c>WatchShippedFilmsTests</c>. Nothing on
/// that screen leads anywhere in such a run, since there is no Shell under it.
/// </para>
/// </summary>
public static class FigureCheck
{
    public const string Variable = "DIARION_OPEN_FIGURE";

    /// <summary>What <see cref="Variable"/> says to have the workouts screen itself as the window.</summary>
    public const string TheWorkoutsScreen = "workouts";

    /// <summary>The window to show instead of the app, or null when the check was not asked for.</summary>
    public static Window? TryOpen(IServiceProvider? services)
    {
        var asked = Environment.GetEnvironmentVariable(Variable);
        if (asked == TheWorkoutsScreen && services?.GetService<WorkoutsPage>() is { } workouts)
        {
            return new Window(workouts);
        }

        if (asked != "1") return null;
        if (services?.GetService<WorkoutSettingsPage>() is not { } page) return null;

        var sinceOpened = Stopwatch.StartNew();
        var figures = page.GetVisualTreeDescendants().OfType<ExerciseFigureView>().ToList();
        if (figures.Count == 0)
        {
            // a page that lost its figure must not pass for a figure that came up
            Console.WriteLine("figure: failed: the page has no figure");
        }

        foreach (var figure in figures)
        {
            figure.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != ExerciseFigureView.StatusProperty.PropertyName) return;

                // The run has no eyes: it reads this line from the app's output.
                Console.WriteLine(figure.Status switch
                {
                    ExerciseFigureStatus.Ready => $"figure: ready in {sinceOpened.ElapsedMilliseconds} ms",
                    ExerciseFigureStatus.Failed => $"figure: failed: {figure.Failure}",
                    _ => $"figure: {figure.Status.ToString().ToLowerInvariant()}"
                });
            };
        }

        return new Window(page);
    }
}
#endif
