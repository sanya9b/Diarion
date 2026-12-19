using System;
using System.Collections.Generic;
using System.Linq;
using Diarion.Models.Workouts;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>The offer to change the level (spec 22, D5, AC6).</summary>
public class WorkoutLevelAdvisorTests
{
    private static readonly DateTime Start = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    /// <summary>Sessions in the order they were done, a day apart, all at <paramref name="level"/>.</summary>
    private static List<WorkoutSessionRecord> Rated(WorkoutLevel level, params WorkoutRating[] ratings) =>
        ratings.Select((rating, i) => Session(i, level, rating)).ToList();

    private static WorkoutSessionRecord Session(int day, WorkoutLevel level, WorkoutRating rating) => new()
    {
        StartedAt = Start.AddDays(day),
        Date = Start.AddDays(day),
        WorkoutId = "classic-circuit",
        Level = level,
        Rating = rating,
        Outcome = WorkoutOutcome.Completed,
        ExercisesPlanned = 12,
        ExercisesDone = 12
    };

    [Fact]
    public void NoSessions_NoOffer()
    {
        WorkoutLevelAdvisor.Advise([], WorkoutLevel.Intermediate).Should().Be(WorkoutLevelAdvice.None);
        WorkoutLevelAdvisor.Advise(null, WorkoutLevel.Intermediate).Should().Be(WorkoutLevelAdvice.None);
    }

    [Fact]
    public void TwoEasyInARow_OfferTheNextLevelUp()
    {
        var sessions = Rated(WorkoutLevel.Intermediate, WorkoutRating.JustRight, WorkoutRating.Easy, WorkoutRating.Easy);

        WorkoutLevelAdvisor.Advise(sessions, WorkoutLevel.Intermediate).Should().Be(WorkoutLevelAdvice.Raise);
    }

    [Fact]
    public void TwoHardInARow_OfferTheNextLevelDown()
    {
        var sessions = Rated(WorkoutLevel.Intermediate, WorkoutRating.Hard, WorkoutRating.Hard);

        WorkoutLevelAdvisor.Advise(sessions, WorkoutLevel.Intermediate).Should().Be(WorkoutLevelAdvice.Lower);
    }

    [Theory]
    [InlineData(WorkoutRating.Easy)]
    [InlineData(WorkoutRating.Hard)]
    public void OneRating_OrOneFollowedByAnother_IsNotEnough(WorkoutRating rating)
    {
        WorkoutLevelAdvisor.Advise(Rated(WorkoutLevel.Intermediate, rating), WorkoutLevel.Intermediate)
            .Should().Be(WorkoutLevelAdvice.None);
        WorkoutLevelAdvisor.Advise(Rated(WorkoutLevel.Intermediate, rating, rating, WorkoutRating.JustRight), WorkoutLevel.Intermediate)
            .Should().Be(WorkoutLevelAdvice.None);
        WorkoutLevelAdvisor.Advise(Rated(WorkoutLevel.Intermediate, WorkoutRating.Easy, WorkoutRating.Hard), WorkoutLevel.Intermediate)
            .Should().Be(WorkoutLevelAdvice.None);
    }

    [Fact]
    public void ThereIsNoLevelBelowBeginner_AndNoneAboveAdvanced()
    {
        WorkoutLevelAdvisor.Advise(Rated(WorkoutLevel.Beginner, WorkoutRating.Hard, WorkoutRating.Hard), WorkoutLevel.Beginner)
            .Should().Be(WorkoutLevelAdvice.None);
        WorkoutLevelAdvisor.Advise(Rated(WorkoutLevel.Advanced, WorkoutRating.Easy, WorkoutRating.Easy), WorkoutLevel.Advanced)
            .Should().Be(WorkoutLevelAdvice.None);
    }

    [Fact]
    public void ADeclinedOffer_ComesBackOnlyAfterTwoMoreRatingsSayTheSame()
    {
        // AC6: declining leaves the level as it is. The third "hard" in a row does not ask again,
        // the fourth does.
        var three = Rated(WorkoutLevel.Intermediate, WorkoutRating.Hard, WorkoutRating.Hard, WorkoutRating.Hard);
        var four = Rated(WorkoutLevel.Intermediate, WorkoutRating.Hard, WorkoutRating.Hard, WorkoutRating.Hard, WorkoutRating.Hard);

        WorkoutLevelAdvisor.Advise(three, WorkoutLevel.Intermediate).Should().Be(WorkoutLevelAdvice.None);
        WorkoutLevelAdvisor.Advise(four, WorkoutLevel.Intermediate).Should().Be(WorkoutLevelAdvice.Lower);
    }

    [Fact]
    public void RatingsGivenAtAnotherLevel_DoNotCount()
    {
        // Two "easy" at beginner, the offer was taken, and the first session at intermediate is easy too.
        var sessions = Rated(WorkoutLevel.Beginner, WorkoutRating.Easy, WorkoutRating.Easy);
        sessions.Add(Session(2, WorkoutLevel.Intermediate, WorkoutRating.Easy));

        WorkoutLevelAdvisor.Advise(sessions, WorkoutLevel.Intermediate).Should().Be(WorkoutLevelAdvice.None);

        sessions.Add(Session(3, WorkoutLevel.Intermediate, WorkoutRating.Easy));
        WorkoutLevelAdvisor.Advise(sessions, WorkoutLevel.Intermediate).Should().Be(WorkoutLevelAdvice.Raise);
    }

    [Fact]
    public void WhenTheLastRatedSessionWasAtAnotherLevel_ThereIsNoOffer()
    {
        // The level was changed by hand after two "hard": nothing has been rated at the new one yet.
        var sessions = Rated(WorkoutLevel.Advanced, WorkoutRating.Hard, WorkoutRating.Hard);

        WorkoutLevelAdvisor.Advise(sessions, WorkoutLevel.Intermediate).Should().Be(WorkoutLevelAdvice.None);
    }

    [Fact]
    public void ASessionNobodyRated_IsPassedOver()
    {
        var sessions = Rated(WorkoutLevel.Intermediate, WorkoutRating.Easy, WorkoutRating.None, WorkoutRating.Easy);

        WorkoutLevelAdvisor.Advise(sessions, WorkoutLevel.Intermediate).Should().Be(WorkoutLevelAdvice.Raise);
    }

    [Fact]
    public void ABuiltWorkout_SaysNothingAboutTheLevel()
    {
        var sessions = Rated(WorkoutLevel.Intermediate, WorkoutRating.Easy, WorkoutRating.Hard, WorkoutRating.Easy);
        sessions[1].CustomWorkoutId = Guid.NewGuid();

        // The "hard" in the middle was a workout on its own seconds: the two "easy" stand in a row.
        WorkoutLevelAdvisor.Advise(sessions, WorkoutLevel.Intermediate).Should().Be(WorkoutLevelAdvice.Raise);
    }

    [Fact]
    public void AProgramOnItsOwnSeconds_SaysNothingAboutTheLevel()
    {
        var sessions = Rated(WorkoutLevel.Intermediate, WorkoutRating.Easy, WorkoutRating.Hard, WorkoutRating.Easy);
        sessions[1].WorkoutId = "intervals-20-10";

        // The "hard" in the middle was twenty seconds on and ten off at any level.
        WorkoutLevelAdvisor.Advise(sessions, WorkoutLevel.Intermediate, s => s.WorkoutId == "intervals-20-10")
            .Should().Be(WorkoutLevelAdvice.Raise);
    }

    [Fact]
    public void RightAfterASessionOnItsOwnSeconds_ThereIsNoOffer()
    {
        var sessions = Rated(WorkoutLevel.Intermediate, WorkoutRating.Easy, WorkoutRating.Easy, WorkoutRating.Easy);
        sessions[2].WorkoutId = "intervals-20-10";

        // The two "easy" before it earned their offer when the second was rated; this one earns none.
        WorkoutLevelAdvisor.Advise(sessions, WorkoutLevel.Intermediate, s => s.WorkoutId == "intervals-20-10")
            .Should().Be(WorkoutLevelAdvice.None);

        sessions[2].WorkoutId = "classic-circuit";
        sessions[2].CustomWorkoutId = Guid.NewGuid();
        WorkoutLevelAdvisor.Advise(sessions, WorkoutLevel.Intermediate)
            .Should().Be(WorkoutLevelAdvice.None, "a built workout is no different");
    }

    [Fact]
    public void ASessionBrokenOff_SaysNothingEither()
    {
        var sessions = Rated(WorkoutLevel.Intermediate, WorkoutRating.Hard, WorkoutRating.Hard);
        sessions[1].Outcome = WorkoutOutcome.Aborted;

        WorkoutLevelAdvisor.Advise(sessions, WorkoutLevel.Intermediate).Should().Be(WorkoutLevelAdvice.None);
    }

    [Fact]
    public void TheOrderGiven_DoesNotMatter_TheTimeDoes()
    {
        var sessions = Rated(WorkoutLevel.Intermediate, WorkoutRating.Hard, WorkoutRating.Easy, WorkoutRating.Easy);
        sessions.Reverse();

        WorkoutLevelAdvisor.Advise(sessions, WorkoutLevel.Intermediate).Should().Be(WorkoutLevelAdvice.Raise);
    }

    [Theory]
    [InlineData(WorkoutLevel.Beginner, WorkoutLevelAdvice.Raise, WorkoutLevel.Intermediate)]
    [InlineData(WorkoutLevel.Intermediate, WorkoutLevelAdvice.Raise, WorkoutLevel.Advanced)]
    [InlineData(WorkoutLevel.Advanced, WorkoutLevelAdvice.Raise, WorkoutLevel.Advanced)]
    [InlineData(WorkoutLevel.Advanced, WorkoutLevelAdvice.Lower, WorkoutLevel.Intermediate)]
    [InlineData(WorkoutLevel.Beginner, WorkoutLevelAdvice.Lower, WorkoutLevel.Beginner)]
    [InlineData(WorkoutLevel.Intermediate, WorkoutLevelAdvice.None, WorkoutLevel.Intermediate)]
    public void Apply_MovesOneLevel_AndStaysWithinTheThree(WorkoutLevel level, WorkoutLevelAdvice advice, WorkoutLevel expected)
    {
        WorkoutLevelAdvisor.Apply(level, advice).Should().Be(expected);
    }
}
