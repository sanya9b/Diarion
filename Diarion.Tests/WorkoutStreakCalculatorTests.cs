using System;
using System.Collections.Generic;
using System.Linq;
using Diarion.Models;
using Diarion.Services;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The workout streak (spec 22, D10). Every case is a small calendar written out by hand: weeks
/// run Monday to Sunday and the first Monday here is 2 November 2026.
/// </summary>
public class WorkoutStreakCalculatorTests
{
    private const int Mon = 0, Tue = 1, Wed = 2, Thu = 3, Fri = 4, Sat = 5, Sun = 6;

    private static readonly DateTime FirstMonday = new(2026, 11, 2);

    /// <summary>The day of a week counted from the first Monday: Day(2, Wed) is Wednesday of the second week.</summary>
    private static DateTime Day(int week, int weekday) => FirstMonday.AddDays((week - 1) * 7 + weekday);

    private static WorkoutStreak Streak(
        IEnumerable<DateTime> trained,
        DateTime today,
        int grace = 0,
        params WorkoutSchedulePeriod[] periods) =>
        WorkoutStreakCalculator.Calculate(trained, periods, today, grace);

    private static WorkoutSchedulePeriod Plan(DateTime from, DateTime? to, params int[] weekdays)
    {
        var rule = new RecurrenceRule
        {
            Kind = RecurrenceKind.Weekly,
            DaysOfWeek = weekdays.Select(w => (int)FirstMonday.AddDays(w).DayOfWeek).ToList(),
            Anchor = from
        };
        return new WorkoutSchedulePeriod(from, to, rule.IsOccurrenceOn);
    }

    private static IEnumerable<DateTime> Week(int week, params int[] weekdays) => weekdays.Select(w => Day(week, w));

    [Fact]
    public void TheCalendarOfTheseTests_StartsOnAMonday()
    {
        FirstMonday.DayOfWeek.Should().Be(DayOfWeek.Monday);
        Day(2, Sun).Should().Be(new DateTime(2026, 11, 15));
    }

    [Fact]
    public void NoWorkouts_NoStreak()
    {
        Streak([], Day(1, Mon)).Should().Be(WorkoutStreak.None);
        WorkoutStreakCalculator.Calculate(null!, null, Day(1, Mon), 1).Should().Be(WorkoutStreak.None);
    }

    // ---- Without a plan: the weekly goal ---------------------------------------

    [Fact]
    public void ThreeAWeek_WithoutAPlan_CountsEveryWorkout()
    {
        var trained = Week(1, Mon, Wed, Fri).Concat(Week(2, Mon, Wed, Fri)).Concat(Week(3, Tue, Thu, Sat));

        var streak = Streak(trained, Day(4, Mon));

        streak.Current.Should().Be(new StreakResult(9, 0));
        streak.Best.Should().Be(9);
    }

    [Fact]
    public void AWeekOneShortOfTheGoal_CostsOneForgivenMiss()
    {
        var trained = Week(1, Mon, Wed, Fri).Concat(Week(2, Mon, Wed)).Concat(Week(3, Mon, Wed, Fri)).ToList();

        var forgiving = Streak(trained, Day(4, Mon), grace: 1);
        var strict = Streak(trained, Day(4, Mon), grace: 0);

        forgiving.Current.Should().Be(new StreakResult(8, 1));
        forgiving.Current.HeldByGrace.Should().BeTrue();
        strict.Current.Length.Should().Be(3, "the short week ends the run when nothing is forgiven");
        strict.Best.Should().Be(5, "the first two weeks were the longer run");
    }

    [Fact]
    public void AWeekWithoutAWorkout_BreaksTheStreak_EvenWithOneMissForgiven()
    {
        var trained = Week(1, Mon, Wed, Fri).Concat(Week(3, Mon, Wed, Fri));

        var streak = Streak(trained, Day(4, Mon), grace: 1);

        streak.Current.Should().Be(new StreakResult(3, 0));
        streak.Best.Should().Be(3);
    }

    [Fact]
    public void TheWeekStillRunning_IsNotHeldAgainstThePerson()
    {
        var trained = Week(1, Mon, Wed, Fri).Concat(Week(2, Mon, Wed, Fri)).Concat(Week(3, Mon)).ToList();

        // Sunday of the third week: one workout so far, and the week is not over.
        Streak(trained, Day(3, Sun)).Current.Length.Should().Be(7);

        // Monday after: the week ended two short, and one forgiven miss does not cover two.
        var after = Streak(trained, Day(4, Mon), grace: 1);
        after.Current.Should().Be(StreakResult.None);
        after.Best.Should().Be(7);
    }

    [Fact]
    public void TheWeekOfTheVeryFirstWorkout_IsNotJudged()
    {
        // The first workout ever was on a Saturday: that week could not have held three.
        var trained = Week(1, Sat).Concat(Week(2, Mon, Wed, Fri));

        Streak(trained, Day(3, Mon)).Current.Length.Should().Be(4);
    }

    [Fact]
    public void WorkoutsBeyondTheGoal_Count()
    {
        Streak(Week(1, Mon, Tue, Wed, Thu, Fri), Day(1, Sat)).Current.Length.Should().Be(5);
    }

    [Fact]
    public void AnotherWeeklyGoal_IsHonoured()
    {
        var trained = Week(1, Mon).Concat(Week(2, Mon, Thu)).Concat(Week(3, Mon, Thu));

        WorkoutStreakCalculator.Calculate(trained, null, Day(4, Mon), graceBudget: 0, weeklyGoal: 2)
            .Current.Length.Should().Be(5);
        WorkoutStreakCalculator.Calculate(trained, null, Day(4, Mon), graceBudget: 0, weeklyGoal: 3)
            .Current.Should().Be(StreakResult.None);
    }

    // ---- With a plan: its training days ----------------------------------------

    [Fact]
    public void WithAPlan_ARestDayDoesNotBreakTheStreak()
    {
        var plan = Plan(Day(1, Mon), null, Mon, Wed, Fri);
        var trained = Week(1, Mon, Wed, Fri).Concat(Week(2, Mon));

        Streak(trained, Day(2, Tue), 0, plan).Current.Should().Be(new StreakResult(4, 0));
    }

    [Fact]
    public void WithAPlan_AMissedTrainingDay_IsAMiss()
    {
        var plan = Plan(Day(1, Mon), null, Mon, Wed, Fri);
        var trained = Week(1, Mon, Wed).Concat(Week(2, Mon)).ToList();

        var forgiving = Streak(trained, Day(2, Tue), 1, plan);
        var strict = Streak(trained, Day(2, Tue), 0, plan);

        forgiving.Current.Should().Be(new StreakResult(3, 1));
        strict.Current.Length.Should().Be(1);
        strict.Best.Should().Be(2);
    }

    [Fact]
    public void WithAPlan_TodaysTrainingNotDoneYet_IsNotAMiss()
    {
        var plan = Plan(Day(1, Mon), null, Mon, Wed, Fri);

        Streak(Week(1, Mon, Wed), Day(1, Fri), 0, plan).Current.Length.Should().Be(2);
        // The day after it is one.
        Streak(Week(1, Mon, Wed), Day(1, Sat), 0, plan).Current.Should().Be(StreakResult.None);
    }

    [Fact]
    public void WithAPlan_AWorkoutOnARestDay_Counts()
    {
        var plan = Plan(Day(1, Mon), null, Mon, Wed, Fri);

        Streak(Week(1, Mon, Tue, Wed), Day(1, Thu), 0, plan).Current.Length.Should().Be(3);
    }

    // ---- From the goal to a plan and back --------------------------------------

    [Fact]
    public void BeginningAPlan_KeepsTheStreakBuiltBeforeIt()
    {
        var plan = Plan(Day(3, Mon), null, Mon, Wed, Fri);
        var trained = Week(1, Mon, Wed, Fri).Concat(Week(2, Mon, Wed, Fri)).Concat(Week(3, Mon, Wed));

        Streak(trained, Day(3, Thu), 0, plan).Current.Length.Should().Be(8);
    }

    [Fact]
    public void TheWeekInWhichAPlanEnds_IsNotJudgedByTheWeeklyGoal()
    {
        // The plan was done on Wednesday of the second week; nothing more that week.
        var plan = Plan(Day(1, Mon), Day(2, Wed), Mon, Wed, Fri);
        var trained = Week(1, Mon, Wed, Fri).Concat(Week(2, Mon, Wed)).Concat(Week(3, Mon, Wed, Fri));

        Streak(trained, Day(4, Mon), 0, plan).Current.Length.Should().Be(8);
    }

    [Fact]
    public void AfterAPlanEnds_TheWeeklyGoalTakesOver()
    {
        var plan = Plan(Day(1, Mon), Day(2, Wed), Mon, Wed, Fri);
        var trained = Week(1, Mon, Wed, Fri).Concat(Week(2, Mon, Wed)).Concat(Week(3, Mon)).Concat(Week(4, Mon, Wed, Fri));

        var streak = Streak(trained, Day(5, Mon), 0, plan);

        streak.Current.Length.Should().Be(3, "the third week, a week of its own, ended two short");
        streak.Best.Should().Be(6);
    }

    [Fact]
    public void OfTwoPlansThatCoverADay_TheOneBegunLastDecides()
    {
        var first = Plan(Day(1, Mon), null, Mon, Wed, Fri);
        var second = Plan(Day(2, Mon), null, Tue, Thu);
        var trained = Week(1, Mon, Wed, Fri).Concat(Week(2, Tue, Thu));

        Streak(trained, Day(2, Fri), 0, first, second).Current.Length.Should().Be(5);
    }

    [Fact]
    public void APlanLeftOnTheDayItBegan_CoversNoDay()
    {
        // To is the day before From: the weekly goal judges those weeks as if there were no plan.
        var plan = Plan(Day(2, Mon), Day(1, Sun), Mon, Tue, Wed, Thu, Fri);
        var trained = Week(1, Mon, Wed, Fri).Concat(Week(2, Mon, Wed, Fri));

        Streak(trained, Day(3, Mon), 0, plan).Current.Length.Should().Be(6);
    }

    // ---- The edges --------------------------------------------------------------

    [Fact]
    public void TheBestStreak_RemembersAnOlderLongerRun()
    {
        var trained = Week(1, Mon, Wed, Fri).Concat(Week(2, Mon, Wed, Fri)).Concat(Week(3, Mon, Wed, Fri))
            .Concat(Week(6, Mon, Wed, Fri));

        var streak = Streak(trained, Day(7, Mon), grace: 1);

        streak.Current.Length.Should().Be(3);
        streak.Best.Should().Be(9);
    }

    [Fact]
    public void TheTimeOfDayAndWorkoutsDatedAhead_DoNotMatter()
    {
        var trained = new[]
        {
            Day(1, Mon).AddHours(23).AddMinutes(58), Day(1, Mon).AddHours(7), Day(1, Wed).AddHours(12),
            Day(2, Fri)
        };

        // Two workouts on Monday are one day; Friday of next week has not happened yet.
        Streak(trained, Day(1, Thu).AddHours(9)).Current.Length.Should().Be(2);
    }
}
