#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Diarion.Models.Workouts;
using Diarion.Services.Database;
using Diarion.Services.Workouts;

namespace Diarion.Services;

/// <summary>
/// Made-up weights for a sandbox run (<see cref="DebugSandbox.FakesLoads"/>): three weeks of the
/// exercises with dumbbells, each a little heavier from day to day, so that the card of the weight
/// can be looked at with its line where nobody has trained yet. Written once, into the sandbox's
/// own diary, and only while it has no weight of its own. Debug builds only.
/// </summary>
internal sealed class DebugWorkoutLoads : IWorkoutLoadService
{
    /// <summary>How many days ago each made-up session was.</summary>
    private static readonly int[] DaysAgo = [21, 18, 14, 11, 7, 4];

    /// <summary>The exercise, the weight of the first day and of the last.</summary>
    private static readonly (string ExerciseId, double From, double To)[] Lifted =
    [
        ("goblet-squat", 8, 12),
        ("dumbbell-row", 8, 10),
        ("dumbbell-floor-press", 8, 12),
        ("dumbbell-deadlift", 10, 16),
        ("dumbbell-shoulder-press", 5, 7),
        ("dumbbell-curl", 5, 7),
        ("dumbbell-triceps-extension", 4, 6),
        ("dumbbell-lunge", 6, 8),
        ("dumbbell-russian-twist", 4, 6)
    ];

    private readonly WorkoutLoadService _real;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _once = new(1, 1);
    private bool _made;

    public DebugWorkoutLoads(IDatabaseContext database, TimeProvider time)
    {
        _real = new WorkoutLoadService(database);
        _time = time;
    }

    public async Task<List<WorkoutLoadRecord>> GetAllAsync()
    {
        await MakeUpOnceAsync();
        return await _real.GetAllAsync();
    }

    public Task SaveAsync(WorkoutLoadRecord record) => _real.SaveAsync(record);

    private async Task MakeUpOnceAsync()
    {
        if (_made) return;

        await _once.WaitAsync();
        try
        {
            if (_made) return;
            _made = true;

            // Only a diary without a weight of its own is given made-up ones.
            if ((await _real.GetAllAsync()).Count > 0) return;

            var today = _time.GetLocalNow().Date;
            for (var day = 0; day < DaysAgo.Length; day++)
            {
                var share = day / (double)(DaysAgo.Length - 1);
                var date = today.AddDays(-DaysAgo[day]);
                await _real.SaveAsync(new WorkoutLoadRecord
                {
                    Id = Guid.NewGuid(),
                    Date = date,
                    StartedAt = date.AddHours(19),
                    WorkoutId = SetWorkouts.DumbbellFullBody,
                    Sets = Lifted
                        .SelectMany(lifted => Enumerable.Range(1, SetWorkout.SetsPerExercise).Select(number => new WorkoutLoadSet
                        {
                            ExerciseId = lifted.ExerciseId,
                            Number = number,
                            Amount = 12,
                            // To the half kilogram a dumbbell is loaded by; the last set of a
                            // day already tries the next weight.
                            WeightKg = Math.Round((lifted.From + (lifted.To - lifted.From) * share) * 2) / 2
                                       + (number == SetWorkout.SetsPerExercise && day % 2 == 1 ? WorkoutLoads.StepKg : 0)
                        }))
                        .ToList()
                });
            }
        }
        finally
        {
            _once.Release();
        }
    }
}
#endif
