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
/// Whether the tier is asked about at all. Phases B to E went to TestFlight without a paywall
/// (spec 22, "Фази"): the Plus products did not exist in App Store Connect, so there was nothing
/// to buy and nothing could be locked. Phase F turned <see cref="PlusRequired"/> on for the
/// release that has them, 1.4 (owner, 2026-12-17: Plus goes out together with the workouts).
/// </summary>
public sealed record WorkoutAccessPolicy(bool PlusRequired)
{
    public static WorkoutAccessPolicy Current { get; } = new(PlusRequired: true);
}

/// <summary>The one guard that decides whether a workout may be started (spec 22, R10).</summary>
public interface IWorkoutAccess
{
    /// <summary>True while every workout may be started: Plus, a trial, or a tier nobody asks about yet.</summary>
    bool IsOpen { get; }

    /// <param name="workout">A shipped workout or the definition of a built one; only a shipped one can be the trial workout.</param>
    WorkoutStartAccess CanStart(WorkoutDefinition workout);

    /// <summary>
    /// The mark of the showcase: only Plus starts this workout, and the person has no Plus. It says
    /// what the workout is sold with, not whether the diary may be written: a read-only diary is
    /// shown the Plus offer for it too, since Base would not open it (D14).
    /// </summary>
    bool IsPlusOnly(WorkoutDefinition workout);

    /// <summary>The same of what is not one workout: the builder, and following a plan.</summary>
    bool IsPlusNeeded { get; }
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

    public bool IsPlusOnly(WorkoutDefinition workout) => PlusOnly(_entitlements.Current, _policy, workout.Trial);

    public bool IsPlusNeeded => PlusOnly(_entitlements.Current, _policy, trial: false);

    /// <summary>
    /// The whole rule, as a function of the state (D14). A read-only diary starts nothing. Plus
    /// starts everything, and so does the introductory trial of any subscription. Where there is
    /// no store there is nothing to buy, so nothing is locked, as with writing. Everyone else who
    /// may write, Base and the free months of a 1.0 user, starts the trial workout only.
    /// </summary>
    public static WorkoutStartAccess Of(AccessState state, WorkoutAccessPolicy policy, bool trial)
    {
        if (!state.CanWrite) return WorkoutStartAccess.ReadOnly;

        return PlusOnly(state, policy, trial) ? WorkoutStartAccess.NeedsPlus : WorkoutStartAccess.Allowed;
    }

    /// <summary>
    /// The half of the rule that does not look at writing: the thing is one only Plus opens, and
    /// the person has no Plus. True of a read-only diary as well, which is how the showcase knows
    /// which of the two subscriptions to offer it.
    /// </summary>
    /// <param name="trial">The thing is the trial workout; false for the builder and the plans.</param>
    public static bool PlusOnly(AccessState state, WorkoutAccessPolicy policy, bool trial) =>
        policy.PlusRequired
        && !trial
        && !state.HasWorkouts
        && state.Source != AccessSource.Trial
        && state.Source != AccessSource.StoreUnavailable;
}
