using Diarion.Models.Workouts;
using Diarion.Services.Store;

namespace Diarion.Services.Workouts;

/// <summary>What the guard says about starting one workout (spec 22, R10).</summary>
public enum WorkoutStartAccess
{
    /// <summary>The session may start.</summary>
    Allowed,

    /// <summary>The showcase: the workout is seen, and starting it leads to the Plus screen (D14).</summary>
    NeedsPlus,

    /// <summary>A read-only diary starts nothing: spec 15's rule has no exception here (D14).</summary>
    ReadOnly
}

/// <summary>
/// Whether the tier is asked about at all. Phases B to E go to TestFlight without a paywall
/// (spec 22, "Фази"): the Plus products do not exist in App Store Connect yet, so there is nothing
/// to buy and nothing may be locked. Phase F turns <see cref="PlusRequired"/> on in the release
/// that has them.
/// </summary>
public sealed record WorkoutAccessPolicy(bool PlusRequired)
{
    public static WorkoutAccessPolicy Current { get; } = new(PlusRequired: false);
}

/// <summary>The one guard that decides whether a workout may be started (spec 22, R10).</summary>
public interface IWorkoutAccess
{
    /// <summary>True while every workout may be started: Plus, a trial, or a tier nobody asks about yet.</summary>
    bool IsOpen { get; }

    /// <param name="workout">A shipped workout or the definition of a built one; only a shipped one can be the trial workout.</param>
    WorkoutStartAccess CanStart(WorkoutDefinition workout);
}

public sealed class WorkoutAccess : IWorkoutAccess
{
    private readonly IEntitlementService _entitlements;
    private readonly WorkoutAccessPolicy _policy;

    public WorkoutAccess(IEntitlementService entitlements, WorkoutAccessPolicy policy)
    {
        _entitlements = entitlements;
        _policy = policy;
    }

    public bool IsOpen => Of(_entitlements.Current, _policy, trial: false) == WorkoutStartAccess.Allowed;

    public WorkoutStartAccess CanStart(WorkoutDefinition workout) => Of(_entitlements.Current, _policy, workout.Trial);

    /// <summary>
    /// The whole rule, as a function of the state (D14). A read-only diary starts nothing. Plus
    /// starts everything, and so does the introductory trial of any subscription. Where there is
    /// no store there is nothing to buy, so nothing is locked, as with writing. Everyone else who
    /// may write, Base and the free months of a 1.0 user, starts the trial workout only.
    /// </summary>
    public static WorkoutStartAccess Of(AccessState state, WorkoutAccessPolicy policy, bool trial)
    {
        if (!state.CanWrite) return WorkoutStartAccess.ReadOnly;
        if (!policy.PlusRequired) return WorkoutStartAccess.Allowed;

        if (state.HasWorkouts
            || state.Source == AccessSource.Trial
            || state.Source == AccessSource.StoreUnavailable)
        {
            return WorkoutStartAccess.Allowed;
        }

        return trial ? WorkoutStartAccess.Allowed : WorkoutStartAccess.NeedsPlus;
    }
}
