using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Services.Widgets;
using Diarion.Services.Workouts;
using Diarion.ViewModels.Workouts;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;

namespace Diarion.Services;

/// <inheritdoc />
/// <remarks>
/// One pending link at a time: a second tap before the first is played replaces it, since the user
/// evidently changed their mind. "Ready" means the window's root is the Shell and neither the lock nor
/// onboarding is on top of it — the lock in particular must never be skipped by a link (spec 20, D3),
/// and <c>App</c> calls <see cref="FlushPending"/> the moment it comes down.
/// </remarks>
public sealed class MauiDeepLinkService : IDeepLinkService
{
    /// <summary>How often the page in front is looked at while a modal page waits to be presented.</summary>
    private const int FrontStepMs = 50;

    /// <summary>How long the page in front must have been on the screen with the input, without a break.</summary>
    private const int FrontSteadyMs = 300;

    /// <summary>After this long the link is dropped: nobody is looking at the app any more.</summary>
    private const int FrontLimitMs = 10_000;

    private static int _workoutTurn;
    private string? _pending;

    public void Open(string link)
    {
        if (!WidgetDeepLink.TryParse(link, out _)) return;
        _pending = link;
        FlushPending();
    }

    public void FlushPending()
    {
        if (_pending is null) return;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            var link = _pending;
            if (link is null || !IsReady()) return;
            _pending = null;
            try
            {
                await NavigateAsync(link);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Deep link {link} not followed: {ex}");
            }
        });
    }

    private static bool IsReady()
    {
        var window = Application.Current?.Windows.FirstOrDefault();
        if (window?.Page is not Shell shell) return false;
        var top = shell.Navigation?.ModalStack?.LastOrDefault();
        return top is not (Views.LockPage or Views.OnboardingPage);
    }

    private static async Task NavigateAsync(string link)
    {
        if (!WidgetDeepLink.TryParse(link, out var destination)) return;
        var shell = Shell.Current;
        if (shell is null) return;

        if (destination == WidgetDestination.Workout)
        {
            await OpenWorkoutsAsync(shell);
            return;
        }

        // Every destination starts from the home tab; that also pops whatever detail page was open.
        await shell.GoToAsync("//MainPage");

        // The day's habits are a block of the diary page, not the "HabitTracker" route — that one is
        // the quit tracker. So Today and Habits both land on the diary half, Tasks on the planner half.
        WeakReferenceMessenger.Default.Send(new NavigateToDateMessage(DateTime.Today));
        WeakReferenceMessenger.Default.Send(new HomeSectionRequestedMessage(
            destination == WidgetDestination.Tasks ? HomeSection.Planner : HomeSection.Diary));
    }

    /// <summary>
    /// The "Workouts" widget (spec 22, R13): the module's screen, and over it the list of the plan's
    /// workout when one waits today. Nothing is started: "Start" stays the person's own press there.
    /// <para>
    /// Unlike the other links this one presents a modal page, and that is what its rules are for.
    /// It does not go by the home tab and never closes a page of the module to open it again: the
    /// module's screen in front is handed the intent where it stands; another page of the module
    /// in front (a running session, its summary, the builder, the plan, the settings) is left
    /// alone, since the person is in the middle of something there and leaving a session would
    /// write it down as broken off; otherwise the module comes up over whatever is on the screen,
    /// and closing it returns there.
    /// </para>
    /// <para>
    /// The module is presented only once the page under it is on the screen with the input: a
    /// link can arrive while the app is still starting, or while a window of the system is over
    /// it. This is a precaution and not a known cure. On the Android emulator the app was left
    /// behind a black screen three times after this link (2026-12-09), each time with
    /// notifications refused, so that the system's permission window flashed as the home page
    /// appeared; the last of the three happened with this wait already in place. The black screen
    /// was the system's splash layer left over the app: it outlived the process, went only with a
    /// restart of the emulator, and did not come back in twenty-four cold starts after one. The
    /// spec (22, the widget's entry) has what is known.
    /// </para>
    /// </summary>
    private static async Task OpenWorkoutsAsync(Shell shell)
    {
        // A later tap takes the place of one still waiting: the module is presented once.
        var turn = ++_workoutTurn;
        if (!await WhenInFrontAsync(shell) || turn != _workoutTurn || !IsReady()) return;

        var open = shell.Navigation?.ModalStack;

        if (open?.LastOrDefault() is Views.WorkoutsPage { BindingContext: WorkoutsViewModel module })
        {
            module.Intent = WorkoutRoutes.NewPlanDayIntent();
            await module.LoadAsync();
            return;
        }

        if (open is not null && open.Any(page => page is Views.WorkoutsPage or Views.WorkoutSessionPage or Views.WorkoutSummaryPage)) return;

        await shell.GoToAsync(WorkoutRoutes.Module, new Dictionary<string, object>
        {
            [WorkoutRoutes.IntentParameter] = WorkoutRoutes.NewPlanDayIntent()
        });
    }

    /// <summary>
    /// Waits until the page in front has been on the screen, with the input, for a moment without
    /// a break. False when that did not come within the limit: the link is then dropped, which is
    /// better than a page presented where nobody can reach it.
    /// </summary>
    private static async Task<bool> WhenInFrontAsync(Shell shell)
    {
        var steady = 0;
        for (var waited = 0; waited < FrontLimitMs; waited += FrontStepMs)
        {
            steady = IsInFront(shell) ? steady + FrontStepMs : 0;
            if (steady >= FrontSteadyMs) return true;

            await Task.Delay(FrontStepMs);
        }

        return false;
    }

    private static bool IsInFront(Shell shell)
    {
        var page = shell.Navigation?.ModalStack?.LastOrDefault() ?? shell.CurrentPage;
        if (page is not { IsLoaded: true }) return false;

#if ANDROID
        // The window the page is drawn in: the activity's for a page of the Shell, the dialog's for a modal one.
        return page.Handler?.PlatformView is global::Android.Views.View { HasWindowFocus: true };
#else
        return true;
#endif
    }
}
