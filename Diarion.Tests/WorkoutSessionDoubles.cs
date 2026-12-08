using System;
using System.Collections.Generic;
using System.Linq;
using Diarion.Models.Workouts;
using Diarion.Services.Workouts;
using Moq;

namespace Diarion.Tests;

/// <summary>
/// Session records and a workout service that hands them out, for the tests of what is worked out
/// from sessions (statistics, correlations). With no sessions it is the service of a person who has
/// never trained, which is what a test about something else wants.
/// </summary>
internal static class WorkoutSessionDoubles
{
    /// <summary>A session that counts as a workout done: every exercise of twelve, eight minutes.</summary>
    public static WorkoutSessionRecord Done(DateTime day, int activeSeconds = 480, WorkoutRating rating = WorkoutRating.None) => new()
    {
        Date = day,
        StartedAt = day.Date.AddHours(8),
        EndedAt = day.Date.AddHours(8).AddSeconds(activeSeconds),
        WorkoutId = "classic-circuit",
        Level = WorkoutLevel.Intermediate,
        PlannedSeconds = activeSeconds,
        ActiveSeconds = activeSeconds,
        ExercisesPlanned = 12,
        ExercisesDone = 12,
        Outcome = WorkoutOutcome.Completed,
        Rating = rating
    };

    /// <summary>A session broken off after the first exercise: it is kept, and it is not a workout.</summary>
    public static WorkoutSessionRecord BrokenOff(DateTime day, int activeSeconds = 45) => new()
    {
        Date = day,
        StartedAt = day.Date.AddHours(8),
        EndedAt = day.Date.AddHours(8).AddSeconds(activeSeconds),
        WorkoutId = "classic-circuit",
        Level = WorkoutLevel.Intermediate,
        PlannedSeconds = 480,
        ActiveSeconds = activeSeconds,
        ExercisesPlanned = 12,
        ExercisesDone = 1,
        Outcome = WorkoutOutcome.Aborted
    };

    public static IWorkoutService Service(params WorkoutSessionRecord[] sessions) => Mock(sessions).Object;

    public static Mock<IWorkoutService> Mock(IEnumerable<WorkoutSessionRecord> sessions)
    {
        var all = sessions.OrderBy(s => s.StartedAt).ToList();

        var service = new Mock<IWorkoutService>();
        service.Setup(s => s.GetSessionsAsync()).ReturnsAsync(() => all.ToList());
        service.Setup(s => s.GetSessionsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>()))
               .ReturnsAsync((DateTime from, DateTime to) =>
                   all.Where(s => s.Date >= from.Date && s.Date <= to.Date).ToList());
        return service;
    }
}
