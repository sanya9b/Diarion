using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Helpers;
using Diarion.Messages;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services.Store;

namespace Diarion.Services.Workouts;

/// <summary>Where the state for the watch goes: the line to the Apple Watch app on iOS, nowhere elsewhere.</summary>
public interface IWatchStateSink
{
    /// <summary>False where there is no watch to talk to: nothing is read or built for it then.</summary>
    bool IsSupported { get; }

    /// <summary>
    /// Takes the latest state. It reaches the watch when the watch is there to take it; a state
    /// that says what the last one said is not sent again.
    /// </summary>
    void Send(string json);
}

/// <summary>The sink of a platform without a watch.</summary>
public sealed class NullWatchStateSink : IWatchStateSink
{
    public bool IsSupported => false;

    public void Send(string json)
    {
    }
}

/// <summary>Reads, from the diary and the subscription, what the watch follows the phone in.</summary>
public sealed class WatchStateSource
{
    private readonly IProfileService _profiles;
    private readonly IWorkoutService _workouts;
    private readonly IWorkoutAccess _access;
    private readonly IAccessGuard _guard;
    private readonly TimeProvider _clock;

    public WatchStateSource(
        IProfileService profiles,
        IWorkoutService workouts,
        IWorkoutAccess access,
        IAccessGuard guard,
        TimeProvider? clock = null)
    {
        _profiles = profiles;
        _workouts = workouts;
        _access = access;
        _guard = guard;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<WatchState> ReadAsync()
    {
        var profile = await _profiles.GetUserProfileAsync();
        var built = await _workouts.GetCustomWorkoutsAsync();
        var plan = await _workouts.GetActivePlanAsync();
        return new WatchState
        {
            Level = profile.WorkoutLevel,
            Language = LanguageOf(AppResources.Culture ?? CultureInfo.CurrentUICulture),
            // The phone's own rule (WorkoutAccess.Of), said in the three words the watch knows.
            Access = !_guard.CanWrite ? WatchWorkoutAccess.ReadOnly
                : _access.IsOpen ? WatchWorkoutAccess.Open
                : WatchWorkoutAccess.TrialOnly,
            CustomWorkouts = built
                .Select(workout => new WatchCustomWorkout
                {
                    Id = workout.Id,
                    DefinitionId = workout.DefinitionId,
                    Name = workout.Name,
                    Exercises = workout.Exercises.ToList(),
                    WorkSeconds = workout.WorkSeconds,
                    RestSeconds = workout.RestSeconds
                })
                .ToList(),
            Plan = NextDayOf(plan, _clock.GetLocalNow().Date)
        };
    }

    /// <summary>
    /// The plan's next training day and the calendar day it waits from. The plan goes by sessions,
    /// not by the calendar: a day that was missed stays the next one until it is done, so the watch
    /// needs no more than the day to begin offering it on.
    /// </summary>
    private static WatchPlanDay? NextDayOf(WorkoutPlanStatus? plan, DateTime today)
    {
        if (plan is not { IsActive: true, NextDayIndex: { } index, NextDay: { } next }) return null;
        if (plan.NextTrainingDate(today) is not { } due) return null;

        return new WatchPlanDay { RunId = plan.Run.Id, DayIndex = index, WorkoutId = next.Workout, DueFrom = due };
    }

    /// <summary>The app speaks Ukrainian or English; any other language of the device is English, as in the app.</summary>
    public static string LanguageOf(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return culture.TwoLetterISOLanguageName == "uk" ? "uk" : "en";
    }
}

/// <summary>
/// Keeps the Apple Watch app in step with the phone (spec 22, R15): the level, the app's language,
/// which workouts may be started, the workouts from the builder and the plan's next day. Sends the
/// state once at the start, a couple of seconds after
/// a change that announces itself (a write of the workout module, the subscription, the language),
/// and whenever the app leaves the screen: the level is saved with the profile, which announces
/// nothing, and the moment the phone is put down is the moment the watch is picked up.
/// <para>
/// Nothing here may throw into the app: a watch that is a step behind is a nuisance, a crash on
/// saving a workout is not.
/// </para>
/// </summary>
public sealed class WatchStateCoordinator
{
    public static readonly TimeSpan DefaultDebounce = TimeSpan.FromSeconds(2);

    private readonly WatchStateSource _source;
    private readonly IWatchStateSink _sink;
    private readonly IEntitlementService _entitlements;
    private readonly AsyncDebouncer _debouncer;
    private bool _started;

    public WatchStateCoordinator(
        WatchStateSource source,
        IWatchStateSink sink,
        IEntitlementService entitlements,
        TimeSpan? debounce = null)
    {
        _source = source;
        _sink = sink;
        _entitlements = entitlements;
        _debouncer = new AsyncDebouncer(debounce ?? DefaultDebounce);
    }

    /// <summary>Subscribes and sends once. A no-op on platforms without a watch, and on a second call.</summary>
    public void Start()
    {
        if (_started || !_sink.IsSupported) return;
        _started = true;

        var messenger = WeakReferenceMessenger.Default;
        messenger.Register<WatchStateCoordinator, WorkoutStoreChangedMessage>(this, static (self, _) => self.RequestRefresh());
        // The language is announced with this one (ProfileViewModel).
        messenger.Register<WatchStateCoordinator, WidgetRefreshRequestedMessage>(this, static (self, _) => self.RequestRefresh());
        _entitlements.Changed += _ => RequestRefresh();

        RequestRefresh();
    }

    /// <summary>Sends after the debounce window. Safe to call from any thread, any number of times.</summary>
    public void RequestRefresh()
    {
        if (!_sink.IsSupported) return;
        _debouncer.Debounce(RefreshAsync);
    }

    /// <summary>Reads the state and hands it to the sink now. The app calls this on its way to the background.</summary>
    public async Task RefreshAsync()
    {
        if (!_sink.IsSupported) return;
        try
        {
            _sink.Send(WatchStateMessage.Write(await _source.ReadAsync()));
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"The state for the watch was not sent: {ex}");
        }
    }
}
