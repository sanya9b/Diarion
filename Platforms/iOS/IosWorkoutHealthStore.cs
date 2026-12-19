#if HEALTHKIT
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Diarion.Models.Workouts;
using Foundation;
using HealthKit;

namespace Diarion.Services.Workouts;

/// <summary>
/// Apple Health as the place a workout done on the iPhone goes to (spec 22, R16; the owner's word,
/// 2026-12-19). The phone has no sensor that measures a workout, so what is written is what is
/// known: the kind, the start, the end, the pauses, and an estimate of the active energy. It reads
/// nothing: the read set of the request is empty.
/// <para>
/// Compiled only with the HEALTHKIT symbol, as <c>IosHealthMetricsSource</c> is, and for the reason
/// written there.
/// </para>
/// </summary>
public sealed class IosWorkoutHealthStore : IWorkoutHealthStore
{
    private readonly Lazy<HKHealthStore> _store = new(() => new HKHealthStore());

    public bool IsAvailable => HKHealthStore.IsHealthDataAvailable;

    public HealthWriteAccess WriteAccess
    {
        get
        {
            if (!IsAvailable) return HealthWriteAccess.Denied;

            // The workout is what matters. Energy refused by itself still leaves a workout to write:
            // it then goes without the estimate.
            return AccessTo(HKObjectType.WorkoutType);
        }
    }

    public Task<bool> RequestWriteAccessAsync(CancellationToken cancellationToken = default)
    {
        if (!IsAvailable || EnergyType() is not { } energy)
        {
            return Task.FromResult(false);
        }

        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        // Two lines on the system's sheet, both about writing: the workout and its active energy.
        // "Success" is that the sheet was dealt with; the answer is read from WriteAccess.
        _store.Value.RequestAuthorizationToShare(new NSSet(HKObjectType.WorkoutType, energy), new NSSet(), (success, error) =>
        {
            if (error is not null)
            {
                System.Diagnostics.Debug.WriteLine($"Health authorization for workouts failed: {error.LocalizedDescription}");
            }

            done.TrySetResult(success);
        });

        return done.Task;
    }

    public async Task<bool> SaveAsync(HealthWorkout workout, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workout);

        if (!IsAvailable || workout.EndedAt <= workout.StartedAt || WriteAccess != HealthWriteAccess.Allowed)
        {
            return false;
        }

        var start = (NSDate)workout.StartedAt.UtcDateTime;
        var end = (NSDate)workout.EndedAt.UtcDateTime;

        // Exercises with the body's own weight, at home: what Health calls functional strength
        // training. The same words the watch app says for its own sessions (HealthSession.swift).
        var configuration = new HKWorkoutConfiguration
        {
            ActivityType = HKWorkoutActivityType.FunctionalStrengthTraining,
            LocationType = HKWorkoutSessionLocationType.Indoor,
        };

        var builder = new HKWorkoutBuilder(_store.Value, configuration, HKDevice.LocalDevice);
        try
        {
            await builder.BeginCollectionAsync(start).ConfigureAwait(false);

            // The session's own id as Health's sync identifier: the same session written again
            // takes the place of the first writing instead of standing beside it.
            using var identity = NSDictionary.FromObjectsAndKeys(
                new NSObject[] { new NSString(workout.Id.ToString("D")), NSNumber.FromInt32(1) },
                new NSObject[] { HKMetadataKey.SyncIdentifier, HKMetadataKey.SyncVersion });
            await builder.AddAsync(new HKMetadata(identity)).ConfigureAwait(false);

            if (workout.ActiveKilocalories is > 0 and var kilocalories
                && EnergyType() is { } energy
                && AccessTo(energy) == HealthWriteAccess.Allowed)
            {
                var burnt = HKQuantitySample.FromType(
                    energy, HKQuantity.FromQuantity(HKUnit.Kilocalorie, kilocalories), start, end);
                await builder.AddAsync(new HKSample[] { burnt }).ConfigureAwait(false);
            }

            var events = new List<HKWorkoutEvent>();
            foreach (var pause in workout.Pauses)
            {
                // Only a pause that lies inside the workout is one Health can be told of.
                if (pause.From < workout.StartedAt || pause.To > workout.EndedAt || pause.To <= pause.From) continue;

                events.Add(HKWorkoutEvent.Create(HKWorkoutEventType.Pause, MomentOf(pause.From), new HKMetadata()));
                events.Add(HKWorkoutEvent.Create(HKWorkoutEventType.Resume, MomentOf(pause.To), new HKMetadata()));
            }

            if (events.Count > 0)
            {
                await builder.AddAsync(events.ToArray()).ConfigureAwait(false);
            }

            await builder.EndCollectionAsync(end).ConfigureAwait(false);
            return await builder.FinishWorkoutAsync().ConfigureAwait(false) is not null;
        }
        catch (Exception ex)
        {
            // A locked phone, a permission taken back a moment ago: nothing half-made is left behind.
            System.Diagnostics.Debug.WriteLine($"The workout was not saved to Health: {ex.Message}");
            builder.DiscardWorkout();
            return false;
        }
    }

    private HealthWriteAccess AccessTo(HKObjectType type) => _store.Value.GetAuthorizationStatus(type) switch
    {
        HKAuthorizationStatus.SharingAuthorized => HealthWriteAccess.Allowed,
        HKAuthorizationStatus.SharingDenied => HealthWriteAccess.Denied,
        _ => HealthWriteAccess.NotAsked,
    };

    private static HKQuantityType? EnergyType() => HKQuantityType.Create(HKQuantityTypeIdentifier.ActiveEnergyBurned);

    /// <summary>A moment as Health takes an event: an interval of no length that begins there.</summary>
    private static NSDateInterval MomentOf(DateTimeOffset moment) => new((NSDate)moment.UtcDateTime, 0);
}
#endif
