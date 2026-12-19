using System;
using Diarion.Models.Workouts;

namespace Diarion.Services.Workouts;

/// <summary>
/// The active energy of a session nobody measured: one done on the phone with no watch on the wrist
/// (spec 22, R16; the owner's word, 2026-12-20: such a session goes to Health with approximate
/// calories too). An estimate from the body's weight, the time spent and the pace of the level, by
/// the usual rule of energy cost: so many times the resting rate, for so long. A watch that measured
/// the session always wins over this number.
/// </summary>
public static class WorkoutEnergy
{
    /// <summary>The weight counted with when the profile has none: an estimate is asked for either way.</summary>
    public const double TypicalWeightKg = 70;

    /// <summary>A weight outside these is a slip of the finger in the profile, not a body.</summary>
    public const double MinWeightKg = 25;

    public const double MaxWeightKg = 300;

    /// <summary>
    /// How many times the resting rate a session costs, averaged over all of it: the exercises, the
    /// rests between them, the warm-up and the stretch. The level is the pace (20 seconds of work to
    /// 20 of rest, 30 to 10, 40 to 10), so it is also the share of the time that is effort.
    /// </summary>
    public static double EffortOf(WorkoutLevel level) => level switch
    {
        WorkoutLevel.Beginner => 3.5,
        WorkoutLevel.Intermediate => 5.5,
        WorkoutLevel.Advanced => 7.0,
        _ => 3.5
    };

    /// <summary>
    /// Kilocalories of activity, whole: what the session burnt above lying still for the same time,
    /// which is what Health calls active energy. Null when no time was spent.
    /// </summary>
    public static double? Estimate(double? weightKg, WorkoutLevel level, int activeSeconds)
    {
        if (activeSeconds <= 0) return null;

        var weight = weightKg is { } given && given >= MinWeightKg && given <= MaxWeightKg ? given : TypicalWeightKg;

        // One resting rate is about a kilocalorie per kilogram per hour; the resting part is not activity.
        var kilocalories = Math.Round((EffortOf(level) - 1) * weight * activeSeconds / 3600.0);
        return kilocalories > 0 ? kilocalories : null;
    }
}
