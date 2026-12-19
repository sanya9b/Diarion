using System;
using System.Collections.Generic;
using System.Linq;
using Diarion.Models.Workouts;

namespace Diarion.Services.Workouts;

/// <summary>What the app may offer about the level after a session. It is always an offer.</summary>
public enum WorkoutLevelAdvice
{
    None,
    Raise,
    Lower
}

/// <summary>
/// Reads the ratings and offers a change of level (spec 22, D5, AC6): two "easy" in a row at the
/// current level offer the next one up, two "hard" the next one down. Pure, and nothing is stored
/// about an offer that was declined: the offer comes back only after two more ratings say the same,
/// which is the fourth in a row, then the sixth.
/// </summary>
public static class WorkoutLevelAdvisor
{
    /// <summary>How many equal ratings in a row make one offer.</summary>
    public const int RatingsInARow = 2;

    /// <param name="sessions">The sessions on record, in any order.</param>
    /// <param name="current">The level the person is on now.</param>
    /// <param name="ownPace">
    /// Says of a session that it ran on seconds of its own, not the level's: a catalogue program
    /// such as the 20/10 intervals. A built workout always did, whatever this says.
    /// </param>
    public static WorkoutLevelAdvice Advise(
        IEnumerable<WorkoutSessionRecord>? sessions,
        WorkoutLevel current,
        Func<WorkoutSessionRecord, bool>? ownPace = null)
    {
        bool OwnPace(WorkoutSessionRecord session) => session.IsCustom || (ownPace?.Invoke(session) ?? false);

        // A session nobody rated is passed over, it neither joins a run nor breaks one.
        var rated = (sessions ?? [])
            .Where(s => s.Rating != WorkoutRating.None && s.Outcome != WorkoutOutcome.Aborted)
            .OrderByDescending(s => s.StartedAt)
            .ToList();

        // A workout on its own seconds says nothing about the level: its rating joins no run. And
        // right after one there is nothing to offer: the offer belongs to the session that earned it.
        if (rated.Count == 0 || OwnPace(rated[0])) return WorkoutLevelAdvice.None;

        rated = rated.Where(s => !OwnPace(s)).ToList();
        if (rated[0].Level != current) return WorkoutLevelAdvice.None;

        var rating = rated[0].Rating;
        if (rating == WorkoutRating.JustRight) return WorkoutLevelAdvice.None;

        // Sessions done at another level are another conversation: the run ends where the level changes.
        var run = rated.TakeWhile(s => s.Level == current && s.Rating == rating).Count();
        if (run % RatingsInARow != 0) return WorkoutLevelAdvice.None;

        return rating switch
        {
            WorkoutRating.Easy when current < WorkoutLevel.Advanced => WorkoutLevelAdvice.Raise,
            WorkoutRating.Hard when current > WorkoutLevel.Beginner => WorkoutLevelAdvice.Lower,
            _ => WorkoutLevelAdvice.None
        };
    }

    /// <summary>The level an accepted offer leads to.</summary>
    public static WorkoutLevel Apply(WorkoutLevel level, WorkoutLevelAdvice advice) => advice switch
    {
        WorkoutLevelAdvice.Raise when level < WorkoutLevel.Advanced => level + 1,
        WorkoutLevelAdvice.Lower when level > WorkoutLevel.Beginner => level - 1,
        _ => level
    };
}
