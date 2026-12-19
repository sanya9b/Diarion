#if DEBUG
using System;
using System.Threading;
using System.Threading.Tasks;
using Diarion.Services.Workouts;

namespace Diarion.Services;

/// <summary>
/// A made-up Apple Health to write workouts to, for a sandbox run
/// (<see cref="DebugSandbox.FakesHealth"/>): it says yes on its "sheet" and takes every workout, so
/// that the offer after a session, the line that says what was written and the third switch of the
/// card can be looked at where there is no Health at all. <c>DIARION_SANDBOX_HEALTH_WRITE=denied</c>
/// makes its sheet say no instead, to look at the refusal. Debug builds only.
/// </summary>
internal sealed class DebugWorkoutHealthStore : IWorkoutHealthStore
{
    private readonly bool _refuses =
        string.Equals(Environment.GetEnvironmentVariable("DIARION_SANDBOX_HEALTH_WRITE"), "denied", StringComparison.OrdinalIgnoreCase);

    public bool IsAvailable => true;

    public HealthWriteAccess WriteAccess { get; private set; } = HealthWriteAccess.NotAsked;

    public Task<bool> RequestWriteAccessAsync(CancellationToken cancellationToken = default)
    {
        WriteAccess = _refuses ? HealthWriteAccess.Denied : HealthWriteAccess.Allowed;
        return Task.FromResult(true);
    }

    public Task<bool> SaveAsync(HealthWorkout workout, CancellationToken cancellationToken = default)
    {
        System.Diagnostics.Debug.WriteLine(
            $"Health (made up) took a workout: {workout.StartedAt:t} to {workout.EndedAt:t}, {workout.Pauses.Count} pauses, {workout.ActiveKilocalories} kcal");
        return Task.FromResult(WriteAccess == HealthWriteAccess.Allowed);
    }
}
#endif
