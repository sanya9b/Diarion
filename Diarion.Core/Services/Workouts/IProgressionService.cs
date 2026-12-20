using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Diarion.Models.Workouts;

namespace Diarion.Services.Workouts;

/// <summary>What writing a day gave: where the run stands, and the day as written (null when nothing was).</summary>
public sealed record ProgressionDayResult(ProgressionStatus Status, ProgressionDayRecord? Day);

/// <summary>
/// The runs of the programs to a result and their days (spec 22, R18): the collections
/// <c>progression_runs</c> and <c>progression_days</c>. Where a person stands is worked out from
/// them on every read (<see cref="ProgressionStatus"/>).
/// </summary>
public interface IProgressionService
{
    /// <summary>Every program the app has with where the person stands in it, in the app's order.</summary>
    Task<List<ProgressionStatus>> GetStatusesAsync();

    /// <summary>One program by its id; null when this build has no such program.</summary>
    Task<ProgressionStatus?> GetStatusAsync(string programId);

    /// <summary>
    /// Begins a run of the program on <paramref name="today"/>. A run of it that is on is left on
    /// that day: beginning anew is how a person starts over.
    /// </summary>
    Task<ProgressionStatus> StartAsync(string programId, DateTime today);

    /// <summary>
    /// Sets the person's own goal for the program: so many in one go, or so many seconds held.
    /// The steps on the way are laid anew and what was reached stays reached. A program that is
    /// not being followed is begun with the goal; beginning it anew keeps the goal. The program's
    /// own goal takes the person's away.
    /// </summary>
    Task<ProgressionStatus> SetGoalAsync(string programId, int goal, DateTime today);

    /// <summary>
    /// Writes a day as it was done and returns where the run stands after it.
    /// <paramref name="done"/> holds one number per set that was done, in order. Nothing is
    /// written, and <see cref="ProgressionDayResult.Day"/> is null, when no set was done, when the
    /// run is no longer on, or when the plan is not of the step the run stands on.
    /// </summary>
    Task<ProgressionDayResult> RecordDayAsync(
        Guid runId,
        ProgressionDayPlan plan,
        IReadOnlyList<int> done,
        DateTimeOffset startedAt,
        DateTimeOffset endedAt);

    /// <summary>Ties a day to the session it left among the diary's workouts.</summary>
    Task<bool> LinkSessionAsync(Guid dayId, Guid sessionId);

    /// <summary>Leaves the program on <paramref name="today"/>; what was done stays.</summary>
    Task StopAsync(string programId, DateTime today);
}
