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

    // ---- Without a plan: a pause of up to two days ------------------------------

    [Fact]
    public void EveryOtherDay_WithoutAPlan_CountsEveryWorkout()
    {
        var trained = Week(1, Mon, Wed, Fri).Concat(Week(2, Mon, Wed, Fri)).Concat(Week(3, Mon, Wed, Fri));

        var streak = Streak(trained, Day(4, Mon));

        streak.Current.Should().Be(new StreakResult(9, 0));
        streak.Best.Should().Be(9);
    }

    [Fact]
    public void TwoDaysOff_CostNothing()
    {
        // Monday, Thursday, Sunday, Wednesday: two days between each two.
        var trained = Week(1, Mon, Thu, Sun).Concat(Week(2, Wed));

        Streak(trained, Day(2, Thu)).Current.Should().Be(new StreakResult(4, 0));
    }

    [Fact]
    public void AThirdDayOff_IsAMiss()
    {
        // Monday, then Friday: Tuesday, Wednesday and Thursday without a workout.
        var trained = Week(1, Mon, Fri).ToList();

        var forgiving = Streak(trained, Day(1, Sat), grace: 1);
        var strict = Streak(trained, Day(1, Sat), grace: 0);

        forgiving.Current.Should().Be(new StreakResult(2, 1));
        forgiving.Current.HeldByGrace.Should().BeTrue();
        strict.Current.Length.Should().Be(1, "the third day off ends the run when nothing is forgiven");
        strict.Best.Should().Be(1);
    }

    [Fact]
    public void FourDaysOff_CostOneForgivenMiss()
    {
        var trained = Week(1, Mon, Wed, Fri).Concat(Week(2, Mon, Wed)).Concat(Week(3, Mon, Wed, Fri)).ToList();

        var forgiving = Streak(trained, Day(4, Mon), grace: 1);
        var strict = Streak(trained, Day(4, Mon), grace: 0);

        forgiving.Current.Should().Be(new StreakResult(8, 1));
        strict.Current.Length.Should().Be(3, "the long pause ends the run when nothing is forgiven");
        strict.Best.Should().Be(5, "the first two weeks were the longer run");
    }

    [Fact]
    public void ALongPause_CostsAMissForEveryThreeDaysOff()
    {
        // Monday to Monday: six days off, two misses.
        var trained = Week(1, Mon).Concat(Week(2, Mon)).ToList();

        Streak(trained, Day(2, Tue), grace: 1).Current.Length.Should().Be(1);
        Streak(trained, Day(2, Tue), grace: 2).Current.Should().Be(new StreakResult(2, 2));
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
    public void Today_IsNotHeldAgainstThePerson()
    {
        var trained = Week(1, Mon).ToList();

        // Thursday: two days off behind, and today can still hold a workout.
        Streak(trained, Day(1, Thu)).Current.Length.Should().Be(1);

        // Friday: Thursday went by without one, the third day off.
        var after = Streak(trained, Day(1, Fri));
        after.Current.Should().Be(StreakResult.None);
        after.Best.Should().Be(1);
    }

    [Fact]
    public void WorkoutsOnDaysInARow_Count()
    {
        Streak(Week(1, Mon, Tue, Wed, Thu, Fri), Day(1, Sat)).Current.Length.Should().Be(5);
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
    public void WithAPlan_ALongRestBetweenTrainingDays_IsNotAPause()
    {
        // Monday and Friday only: three days of rest in between, by the plan.
        var plan = Plan(Day(1, Mon), null, Mon, Fri);
        var trained = Week(1, Mon, Fri).Concat(Week(2, Mon));

        Streak(trained, Day(2, Tue), 0, plan).Current.Should().Be(new StreakResult(3, 0));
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
    public void WithAPlan_AWorkoutDoneUpToTwoDaysLate_IsNotAMiss()
    {
        var plan = Plan(Day(1, Mon), null, Mon, Thu);

        // Thursday's workout done on Friday, then on Saturday: one and two days late.
        Streak(Week(1, Mon, Fri).Concat(Week(2, Mon)), Day(2, Tue), 0, plan).Current.Should().Be(new StreakResult(3, 0));
        Streak(Week(1, Mon, Sat).Concat(Week(2, Mon)), Day(2, Tue), 0, plan).Current.Should().Be(new StreakResult(3, 0));

        // On Sunday it is three days late: Thursday was missed, and Sunday is a workout of its own.
        var late = Streak(Week(1, Mon, Sun).Concat(Week(2, Mon)), Day(2, Tue), 0, plan);
        late.Current.Length.Should().Be(2);
        late.Best.Should().Be(2);
    }

    [Fact]
    public void WithAPlan_TheNextTrainingDay_DoesNotMakeUpForTheOneBefore()
    {
        var plan = Plan(Day(1, Mon), null, Mon, Wed, Fri);

        // Monday skipped, Wednesday done: Wednesday's workout is Wednesday's.
        var streak = Streak(Week(1, Fri).Concat(Week(2, Wed, Fri)), Day(2, Sat), 0, plan);

        streak.Current.Length.Should().Be(2);
        streak.Best.Should().Be(2);
    }

    [Fact]
    public void WithAPlan_OneLateWorkout_MakesUpForOneDay()
    {
        var plan = Plan(Day(1, Mon), null, Mon, Tue, Fri);

        // Monday and Tuesday of the second week skipped, one workout on Wednesday.
        var streak = Streak(Week(1, Mon, Tue, Fri).Concat(Week(2, Wed, Fri)), Day(2, Sat), 0, plan);

        streak.Current.Length.Should().Be(2, "Wednesday made up for Monday, and Tuesday was missed");
        streak.Best.Should().Be(3);
    }

    [Fact]
    public void WithAPlan_ATrainingNotDoneYet_IsNotAMiss_WhileItCanBeMadeUp()
    {
        var plan = Plan(Day(1, Mon), null, Mon, Wed, Fri);

        // Friday itself, and the two days it can be made up on.
        Streak(Week(1, Mon, Wed), Day(1, Fri), 0, plan).Current.Length.Should().Be(2);
        Streak(Week(1, Mon, Wed), Day(1, Sat), 0, plan).Current.Length.Should().Be(2);
        Streak(Week(1, Mon, Wed), Day(1, Sun), 0, plan).Current.Length.Should().Be(2);

        // Monday: the weekend went by without it.
        Streak(Week(1, Mon, Wed), Day(2, Mon), 0, plan).Current.Should().Be(StreakResult.None);
    }

    [Fact]
    public void WithAPlan_AWorkoutOnARestDay_Counts()
    {
        var plan = Plan(Day(1, Mon), null, Mon, Wed, Fri);

        Streak(Week(1, Mon, Tue, Wed), Day(1, Thu), 0, plan).Current.Length.Should().Be(3);
    }

    // ---- From free training to a plan and back ---------------------------------

    [Fact]
    public void BeginningAPlan_KeepsTheStreakBuiltBeforeIt()
    {
        var plan = Plan(Day(3, Mon), null, Mon, Wed, Fri);
        var trained = Week(1, Mon, Wed, Fri).Concat(Week(2, Mon, Wed, Fri)).Concat(Week(3, Mon, Wed));

        Streak(trained, Day(3, Thu), 0, plan).Current.Length.Should().Be(8);
    }

    [Fact]
    public void AfterAPlanEnds_ThePauseIsCountedFromItsLastDay()
    {
        // The plan was done on Wednesday of the second week. Thursday and Friday off cost nothing.
        var plan = Plan(Day(1, Mon), Day(2, Wed), Mon, Wed, Fri);
        var trained = Week(1, Mon, Wed, Fri).Concat(Week(2, Mon, Wed, Sat)).Concat(Week(3, Mon, Wed, Fri));

        Streak(trained, Day(4, Mon), 0, plan).Current.Length.Should().Be(9);
    }

    [Fact]
    public void AfterAPlanEnds_ALongPause_IsAMiss()
    {
        var plan = Plan(Day(1, Mon), Day(2, Wed), Mon, Wed, Fri);
        var trained = Week(1, Mon, Wed, Fri).Concat(Week(2, Mon, Wed)).Concat(Week(3, Mon)).Concat(Week(4, Mon, Wed, Fri));

        var streak = Streak(trained, Day(5, Mon), 0, plan);

        streak.Current.Length.Should().Be(3, "four days off after the plan, then six more after the Monday");
        streak.Best.Should().Be(5);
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
        // To is the day before From: those weeks are judged as if there were no plan.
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
