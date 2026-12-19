using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Diarion.Models.Workouts;

namespace Diarion.Services.Workouts;

/// <summary>
/// What the system says about writing workouts to Health. Unlike reading (spec 23, D4), writing is
/// something an app is told about.
/// </summary>
public enum HealthWriteAccess
{
    /// <summary>The system's sheet has not been shown for it yet.</summary>
    NotAsked,
    Allowed,
    Denied
}

/// <summary>A session as Health is given it: no names, no exercises, only when, how long and how much.</summary>
public sealed record HealthWorkout
{
    /// <summary>The id of the session's record in the diary: one session is one workout in Health, written twice or not.</summary>
    public required Guid Id { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public required DateTimeOffset EndedAt { get; init; }

    /// <summary>The stretches the session stood still at the person's word: not counted into its length.</summary>
    public IReadOnlyList<WorkoutPause> Pauses { get; init; } = [];

    /// <summary>Active energy, estimated (<see cref="WorkoutEnergy"/>); null writes the workout without it.</summary>
    public double? ActiveKilocalories { get; init; }
}

/// <summary>
/// Apple Health as a place to put a workout done on the phone (spec 22, R16). The other end of
/// <see cref="IWorkoutHealthWriter"/>: HealthKit on an iPhone, nothing elsewhere. No HealthKit type
/// on this side, and nothing here is called before the person said yes.
/// </summary>
public interface IWorkoutHealthStore
{
    /// <summary>False where there is no Health at all: Android, Windows.</summary>
    bool IsAvailable { get; }

    /// <summary>Whether the system lets the app write workouts, as of now: it can be changed in Settings at any time.</summary>
    HealthWriteAccess WriteAccess { get; }

    /// <summary>
    /// Shows the system's sheet for writing workouts and their active energy. True when the sheet
    /// has been dealt with; what was answered is then in <see cref="WriteAccess"/>.
    /// </summary>
    Task<bool> RequestWriteAccessAsync(CancellationToken cancellationToken = default);

    /// <summary>Saves the workout. False when Health did not take it.</summary>
    Task<bool> SaveAsync(HealthWorkout workout, CancellationToken cancellationToken = default);
}

/// <summary>Where there is no Health: Android, Windows.</summary>
public sealed class NullWorkoutHealthStore : IWorkoutHealthStore
{
    public bool IsAvailable => false;

    public HealthWriteAccess WriteAccess => HealthWriteAccess.Denied;

    public Task<bool> RequestWriteAccessAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);

    public Task<bool> SaveAsync(HealthWorkout workout, CancellationToken cancellationToken = default) => Task.FromResult(false);
}
