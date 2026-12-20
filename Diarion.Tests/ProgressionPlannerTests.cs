using System;
using System.Collections.Generic;
using System.Linq;
using Diarion.Models.Workouts;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The programs to a result and their rule (spec 22, R18): what a day asks for, where a day that
/// was done leaves the person, and when the next one falls. No database here: a run is walked by
/// adding the days the rule itself writes.
/// </summary>
public class ProgressionPlannerTests
{
    private static readonly DateTime Monday = new(2026, 12, 7);

    private static ProgressionProgram Program(string id) => ProgressionPrograms.Find(id)!;

    private static ProgressionStatus Begun(string programId) => ProgressionStatus.From(
        Program(programId),
        new ProgressionRun { ProgramId = programId, StartDate = Monday },
        []);

    private static DateTimeOffset Evening(DateTime day) =>
        new(DateTime.SpecifyKind(day.Date.AddHours(19), DateTimeKind.Local));

    /// <summary>The day that is due, done on the day it falls on: closed sets in full, the open one as given.</summary>
    private static ProgressionStatus After(ProgressionStatus status, int open)
    {
        var plan = ProgressionPlanner.Plan(status)!;
        var done = plan.Sets.Select(set => set.Open ? open : set.Planned).ToList();
        var at = Evening(status.NextDate(Monday)!.Value);
        var day = ProgressionPlanner.Day(status, plan, done, at, at.AddMinutes(10))!;
        return status with { Days = [.. status.Days, day] };
    }

    /// <summary>The open set done at exactly its least.</summary>
    private static ProgressionStatus AfterTheLeast(ProgressionStatus status) =>
        After(status, ProgressionPlanner.Plan(status)!.Sets[^1].Planned);

    private static int[] Planned(ProgressionStatus status) =>
        ProgressionPlanner.Plan(status)!.Sets.Select(set => set.Planned).ToArray();

    // ---- The programs --------------------------------------------------------

    [Fact]
    public void ThePrograms_AreTheOwnersFour_AndThoseOfTheBarAndTheDipBars()
    {
        ProgressionPrograms.All.Select(program => program.Id).Should().Equal(
            "push-ups", "abs", "squats", "plank-hold", "pull-ups", "bar-dips", "dead-hang", "hanging-knee-raises");
        ProgressionPrograms.Find("muscle-ups").Should().BeNull();
        ProgressionPrograms.Find(null).Should().BeNull();
    }

    [Fact]
    public void ThePrograms_StandByWhatTheyNeed_AKindAfterAKind()
    {
        ProgressionPrograms.All.Take(4).Should().OnlyContain(program => program.Equipment == WorkoutEquipment.None);
        ProgressionPrograms.All.Skip(4).Should().OnlyContain(program => program.Equipment == WorkoutEquipment.BarAndDips);

        // The name of a kind stands over its first program: a kind that was left is not come back to.
        var kinds = ProgressionPrograms.All.Select(program => program.Equipment).ToList();
        kinds.Where((kind, i) => i == 0 || kinds[i - 1] != kind).Should().OnlyHaveUniqueItems();

        // A program asks for nothing beyond its kind, and its kind is one the catalogue has begun.
        var catalog = WorkoutCatalog.LoadEmbedded();
        foreach (var program in ProgressionPrograms.All)
        {
            catalog.Kinds.Should().Contain(kind => kind.Equipment == program.Equipment && kind.Available, program.Id);
            catalog.FindExercise(program.MainExerciseId)!.Equipment.Should().Be(program.Equipment, program.Id);
            program.Steps.Select(step => catalog.FindExercise(step.ExerciseId)!.Equipment)
                .Should().OnlyContain(needed => needed == WorkoutEquipment.None || needed == program.Equipment, program.Id);
            program.Warmup.Select(id => catalog.FindExercise(id)!.Equipment)
                .Should().OnlyContain(needed => needed == WorkoutEquipment.None, "a warm-up is done before the bar ({0})", program.Id);
        }
    }

    [Fact]
    public void EveryStep_IsOfAnExerciseTheFigureDoes()
    {
        var catalog = WorkoutCatalog.LoadEmbedded();

        foreach (var program in ProgressionPrograms.All)
        {
            program.Steps.Should().NotBeEmpty();
            foreach (var step in program.Steps)
            {
                var exercise = catalog.FindExercise(step.ExerciseId);
                exercise.Should().NotBeNull($"{program.Id} names '{step.ExerciseId}'");
                exercise!.Animated.Should().BeTrue($"a figure that stands still reads as broken ({step.ExerciseId})");
                step.Target.Should().BePositive();
                (step.Target % program.Grain).Should().Be(0);
            }
        }
    }

    [Fact]
    public void StepsOfOneExercise_StandTogether_AndAscend()
    {
        foreach (var program in ProgressionPrograms.All)
        {
            var seen = new List<string>();
            for (var i = 0; i < program.Steps.Count; i++)
            {
                var step = program.Steps[i];
                if (i > 0 && program.Steps[i - 1].ExerciseId == step.ExerciseId)
                {
                    step.Target.Should().BeGreaterThan(program.Steps[i - 1].Target, $"{program.Id}, step {i}");
                }
                else
                {
                    seen.Should().NotContain(step.ExerciseId, $"{program.Id} returns to an exercise it has left");
                    seen.Add(step.ExerciseId);
                }
            }
        }
    }

    [Fact]
    public void PushUps_BeginFromTheKnees_ForThoseWhoNeedIt_AndTheOthersHaveOneForm()
    {
        var pushUps = Program(ProgressionPrograms.PushUps);
        pushUps.MainExerciseId.Should().Be("push-up");
        pushUps.EntryStepIndex.Should().Be(2);
        pushUps.Steps.Take(2).Should().OnlyContain(step => step.ExerciseId == "knee-push-up");
        pushUps.Steps[^1].Should().Be(new ProgressionStep("push-up", 50));

        foreach (var id in new[] { ProgressionPrograms.Abs, ProgressionPrograms.Squats, ProgressionPrograms.PlankHold })
        {
            Program(id).EntryStepIndex.Should().Be(0);
        }
    }

    [Fact]
    public void PullUpsAndDips_BeginFromAnEasierForm_AndTheHangCountsSeconds()
    {
        var pullUps = Program(ProgressionPrograms.PullUps);
        pullUps.MainExerciseId.Should().Be("pull-up");
        pullUps.EntryStepIndex.Should().Be(2);
        pullUps.Steps.Take(2).Should().OnlyContain(step => step.ExerciseId == "inverted-row");
        pullUps.Steps[^1].Should().Be(new ProgressionStep("pull-up", 20));

        var dips = Program(ProgressionPrograms.BarDips);
        dips.MainExerciseId.Should().Be("bar-dip");
        dips.EntryStepIndex.Should().Be(2);
        dips.Steps.Take(2).Should().OnlyContain(step => step.ExerciseId == "floor-dips", "the easier form needs no bars");
        dips.Steps[^1].Should().Be(new ProgressionStep("bar-dip", 30));

        var hang = Program(ProgressionPrograms.DeadHang);
        hang.Unit.Should().Be(ProgressionUnit.Seconds);
        hang.EntryStepIndex.Should().Be(0);
        hang.Steps.Select(step => step.Target).Should().Equal(30, 60, 90, 120);

        var knees = Program(ProgressionPrograms.HangingKneeRaises);
        knees.Unit.Should().Be(ProgressionUnit.Reps);
        knees.EntryStepIndex.Should().Be(0);
        knees.Steps.Select(step => step.Target).Should().Equal(10, 15, 20, 30);
    }

    [Fact]
    public void SomeoneWhoCannotPullUpYet_BeginsFromTheRowUnderTheBars()
    {
        var status = After(Begun(ProgressionPrograms.PullUps), 0);

        status.StepIndex.Should().Be(0);
        status.Level.Should().BeNull();

        var plan = ProgressionPlanner.Plan(status)!;
        plan.Kind.Should().Be(ProgressionDayKind.Test);
        plan.ExerciseId.Should().Be("inverted-row");
        plan.Target.Should().Be(10);
    }

    [Fact]
    public void ThePlank_CountsSecondsByFive_AndTheRestCountRepetitions()
    {
        Program(ProgressionPrograms.PlankHold).Unit.Should().Be(ProgressionUnit.Seconds);
        Program(ProgressionPrograms.PlankHold).Grain.Should().Be(5);
        Program(ProgressionPrograms.PushUps).Unit.Should().Be(ProgressionUnit.Reps);
        Program(ProgressionPrograms.PushUps).Grain.Should().Be(1);
    }

    // ---- What a day asks for -------------------------------------------------

    [Fact]
    public void AProgramNeverBegun_HasNoDay()
    {
        var status = ProgressionStatus.From(Program(ProgressionPrograms.PushUps), null, []);

        status.IsActive.Should().BeFalse();
        status.NextDate(Monday).Should().BeNull();
        ProgressionPlanner.Plan(status).Should().BeNull();
    }

    [Fact]
    public void ARunBeginsWithATest_OfTheMainExercise_WithNothingToAimAt()
    {
        var status = Begun(ProgressionPrograms.PushUps);

        var plan = ProgressionPlanner.Plan(status)!;

        plan.Kind.Should().Be(ProgressionDayKind.Test);
        plan.ExerciseId.Should().Be("push-up");
        plan.StepIndex.Should().Be(2);
        plan.Target.Should().Be(10);
        plan.Sets.Should().ContainSingle().Which.Should().Be(new ProgressionSetPlan { Planned = 0, Open = true });
        status.Level.Should().BeNull();
        status.NextDate(Monday).Should().Be(Monday);
        status.IsDueOn(Monday).Should().BeTrue();
    }

    [Fact]
    public void ATrainingDay_IsFiveSetsOfAShareOfTheLevel_TheLastOneOpen()
    {
        // Ten push-ups in the test: the step of ten is reached, the one of twenty is next.
        var status = After(Begun(ProgressionPrograms.PushUps), 10);

        var plan = ProgressionPlanner.Plan(status)!;

        plan.Kind.Should().Be(ProgressionDayKind.Training);
        plan.ExerciseId.Should().Be("push-up");
        plan.Target.Should().Be(20);
        plan.Sets.Select(set => set.Planned).Should().Equal(6, 7, 6, 5, 6);
        plan.Sets.Select(set => set.Open).Should().Equal(false, false, false, false, true);
        plan.Sets.Select(set => set.RestSeconds).Should().Equal(60, 60, 60, 60, 0);
        plan.Total.Should().Be(30);
    }

    [Fact]
    public void ThreeTurnsFollowOneAnother_EachALittleHeavier_WithALongerRest()
    {
        var first = After(Begun(ProgressionPrograms.Squats), 20); // the step of twenty reached, level 20

        // 20: 55, 65, 55, 50 and at least 60 percent.
        Planned(first).Should().Equal(11, 13, 11, 10, 12);
        ProgressionPlanner.Plan(first)!.Sets[0].RestSeconds.Should().Be(60);

        // The open set done at its least moves the level by one a day.
        var second = AfterTheLeast(first);
        second.Level.Should().Be(21);
        // 21: 60, 70, 60, 55 and at least 65 percent.
        Planned(second).Should().Equal(13, 15, 13, 12, 14);
        ProgressionPlanner.Plan(second)!.Sets[0].RestSeconds.Should().Be(75);

        var third = AfterTheLeast(second);
        third.Level.Should().Be(22);
        // 22: 65, 75, 65, 60 and at least 70 percent.
        Planned(third).Should().Equal(14, 17, 14, 13, 15);
        ProgressionPlanner.Plan(third)!.Sets[0].RestSeconds.Should().Be(90);

        var fourth = AfterTheLeast(third);
        fourth.Level.Should().Be(23);
        // The first turn again. 23: 55, 65, 55, 50 and at least 60 percent.
        Planned(fourth).Should().Equal(13, 15, 13, 12, 14);
        ProgressionPlanner.Plan(fourth)!.Sets[0].RestSeconds.Should().Be(60);
    }

    [Fact]
    public void ThePlank_IsPlannedInStepsOfFiveSeconds()
    {
        var status = After(Begun(ProgressionPrograms.PlankHold), 45); // below the minute: level 45

        status.Level.Should().Be(45);
        // 45 s: 24.75, 29.25, 24.75, 22.5 and 27, each to the nearest five, a half up.
        Planned(status).Should().Equal(25, 30, 25, 25, 25);
    }

    [Theory]
    [InlineData(47, 45)]
    [InlineData(4, 5)]   // never below one step of five
    [InlineData(64, 60)] // the minute is reached, and the level is the minute
    public void AHold_IsTakenDownToAWholeStepOfFive(int held, int level)
    {
        var status = After(Begun(ProgressionPrograms.PlankHold), held);

        status.Level.Should().Be(level);
        status.Best.Should().Be(held, "what was held stays as it was held");
    }

    [Fact]
    public void ASet_IsNeverBelowOneRepetition()
    {
        var status = After(Begun(ProgressionPrograms.Abs), 1);

        status.Level.Should().Be(1);
        Planned(status).Should().Equal(1, 1, 1, 1, 1);
    }

    [Fact]
    public void ATestComes_WhenTheLevelHasReachedTheTarget()
    {
        var status = After(Begun(ProgressionPrograms.Squats), 18); // target 20, level 18
        status = After(status, 14);                                  // least 11, three over: +2

        status.Level.Should().Be(20);
        var plan = ProgressionPlanner.Plan(status)!;
        plan.Kind.Should().Be(ProgressionDayKind.Test);
        plan.Target.Should().Be(20);
        plan.Sets.Should().ContainSingle().Which.Should().Be(new ProgressionSetPlan { Planned = 20, Open = true });
    }

    [Fact]
    public void ATestComes_AfterSixTrainingDaysAtTheLatest()
    {
        var status = After(Begun(ProgressionPrograms.Abs), 30); // target 40

        for (var day = 0; day < ProgressionPlanner.TrainingDaysBetweenTests; day++)
        {
            ProgressionPlanner.Plan(status)!.Kind.Should().Be(ProgressionDayKind.Training, $"training day {day + 1}");
            status = AfterTheLeast(status);
        }

        status.TrainingDaysSinceTest.Should().Be(6);
        status.Level.Should().Be(36);
        var plan = ProgressionPlanner.Plan(status)!;
        plan.Kind.Should().Be(ProgressionDayKind.Test);
        plan.Sets.Single().Planned.Should().Be(36, "the test names what the person was taken to do");

        // The test says where the person really is, down as well as up, and the count begins anew.
        status = After(status, 33);
        status.Level.Should().Be(33);
        status.TrainingDaysSinceTest.Should().Be(0);
        ProgressionPlanner.Plan(status)!.Kind.Should().Be(ProgressionDayKind.Training);
    }

    // ---- Where a day leaves the person ---------------------------------------

    [Theory]
    [InlineData(6, 11)]  // exactly the least: one more
    [InlineData(7, 11)]  // one over: half of it, rounded up
    [InlineData(10, 12)] // four over: two more
    [InlineData(9, 12)]  // three over: a half up
    [InlineData(26, 20)] // twenty over: ten more
    [InlineData(5, 9)]   // short of the least: one less
    [InlineData(0, 9)]
    public void TheOpenSet_MovesTheLevel(int done, int levelAfter)
    {
        var status = After(Begun(ProgressionPrograms.PushUps), 10); // level 10, the open set asks for 6

        After(status, done).Level.Should().Be(levelAfter);
    }

    [Theory]
    [InlineData(35, 60)] // the least: five seconds more
    [InlineData(50, 65)] // fifteen over: 7.5, to the nearest five, a half up
    [InlineData(65, 70)] // thirty over: fifteen more
    [InlineData(20, 50)] // short: five seconds less
    public void TheOpenSet_MovesTheLevelOfAHold_ByFiveSeconds(int done, int levelAfter)
    {
        var status = After(Begun(ProgressionPrograms.PlankHold), 55); // level 55, below the minute

        // 55 s: the open set asks for 33, to the nearest five 35.
        Planned(status)[^1].Should().Be(35);
        After(status, done).Level.Should().Be(levelAfter);
    }

    [Fact]
    public void TheLevel_NeverFallsBelowOne()
    {
        var status = After(Begun(ProgressionPrograms.Abs), 1);

        After(status, 0).Level.Should().Be(1);
    }

    // ---- A stall -------------------------------------------------------------

    [Fact]
    public void TwoDaysInARowBelowTheLeast_BringATest_AndTheSetsAreLaidAnewFromIt()
    {
        ProgressionPlanner.Plan(Begun(ProgressionPrograms.PushUps))!.AfterShortfalls.Should().BeFalse();

        var status = After(Begun(ProgressionPrograms.PushUps), 10);
        status = After(status, 5);

        status.ShortfallsInARow.Should().Be(1);
        ProgressionPlanner.Plan(status)!.Kind.Should().Be(ProgressionDayKind.Training, "one hard day is a hard day");

        status = After(status, 4);

        status.Level.Should().Be(8, "each of the two days took one off");
        status.ShortfallsInARow.Should().Be(ProgressionPlanner.ShortfallsBeforeATest);
        var test = ProgressionPlanner.Plan(status)!;
        test.Kind.Should().Be(ProgressionDayKind.Test);
        test.AfterShortfalls.Should().BeTrue();
        test.Sets.Should().ContainSingle().Which.Should().Be(
            new ProgressionSetPlan { Planned = 0, Open = true }, "after two hard days the test names no least");

        status = After(status, 7);

        status.Level.Should().Be(7, "the test says where the person stands");
        status.ShortfallsInARow.Should().Be(0);
        status.TrainingDaysSinceTest.Should().Be(0);
        var next = ProgressionPlanner.Plan(status)!;
        next.Kind.Should().Be(ProgressionDayKind.Training);
        next.AfterShortfalls.Should().BeFalse();
        Planned(status).Should().Equal(4, 5, 4, 4, 4);
    }

    [Fact]
    public void AHardDay_ThenADayThatMetItsLeast_IsNoStall()
    {
        var status = After(Begun(ProgressionPrograms.Squats), 30);
        status = After(status, 0);
        status = AfterTheLeast(status);
        status = After(status, 0);

        status.ShortfallsInARow.Should().Be(1);
        ProgressionPlanner.Plan(status)!.Kind.Should().Be(ProgressionDayKind.Training);
    }

    [Fact]
    public void ADayLeftBeforeItsEnd_NeitherCountsNorEndsTheCount()
    {
        var status = After(Begun(ProgressionPrograms.Squats), 30);
        status = After(status, 0);

        var plan = ProgressionPlanner.Plan(status)!;
        var at = Evening(status.NextDate(Monday)!.Value);
        var left = ProgressionPlanner.Day(status, plan, [plan.Sets[0].Planned, plan.Sets[1].Planned], at, at.AddMinutes(3))!;
        status = status with { Days = [.. status.Days, left] };

        status.ShortfallsInARow.Should().Be(1, "a day left early says nothing either way");
        ProgressionPlanner.Plan(status)!.Kind.Should().Be(ProgressionDayKind.Training);

        status = After(status, 0);

        status.ShortfallsInARow.Should().Be(2);
        ProgressionPlanner.Plan(status)!.AfterShortfalls.Should().BeTrue();
    }

    [Fact]
    public void ADayLeftBeforeItsLastSet_IsKept_AndMovesNothing()
    {
        var status = After(Begun(ProgressionPrograms.PushUps), 10);
        var plan = ProgressionPlanner.Plan(status)!;
        var at = Evening(Monday.AddDays(2));

        var day = ProgressionPlanner.Day(status, plan, [6, 7, 6], at, at.AddMinutes(4))!;

        day.Sets.Select(set => set.Done).Should().Equal(6, 7, 6);
        day.LevelBefore.Should().Be(10);
        day.LevelAfter.Should().Be(10);
        day.StepAfter.Should().Be(3);
        day.StepReached.Should().BeFalse();
    }

    [Fact]
    public void ADay_WithNoSetDone_IsNotWritten()
    {
        var status = Begun(ProgressionPrograms.Abs);
        var at = Evening(Monday);

        ProgressionPlanner.Day(status, ProgressionPlanner.Plan(status)!, [], at, at).Should().BeNull();
    }

    [Fact]
    public void ADay_OfAnotherStep_OrOfARunThatIsOver_IsNotWritten()
    {
        var status = Begun(ProgressionPrograms.Abs);
        var plan = ProgressionPlanner.Plan(status)!;
        var at = Evening(Monday);

        ProgressionPlanner.Day(status, plan with { StepIndex = 1 }, [30], at, at).Should().BeNull();

        var left = status with { Run = new ProgressionRun { ProgramId = "abs", StartDate = Monday, StoppedOn = Monday } };
        ProgressionPlanner.Day(left, plan, [30], at, at).Should().BeNull();
    }

    // ---- The first test ------------------------------------------------------

    [Fact]
    public void AFirstTest_OfNextToNone_SendsThePersonToTheEasierForm_AtOnce()
    {
        var status = After(Begun(ProgressionPrograms.PushUps), 2);

        status.StepIndex.Should().Be(0);
        status.Level.Should().BeNull();
        status.Days.Single().StepReached.Should().BeFalse();
        // No day of rest after two push-ups: the test of the easier form may follow the same day.
        status.NextDate(Monday).Should().Be(Monday);

        var plan = ProgressionPlanner.Plan(status)!;
        plan.Kind.Should().Be(ProgressionDayKind.Test);
        plan.ExerciseId.Should().Be("knee-push-up");
        plan.Target.Should().Be(10);

        // And from there the person trains on the knees, with a day of rest as ever.
        status = After(status, 6);
        status.Level.Should().Be(6);
        status.StepIndex.Should().Be(0);
        status.NextDate(Monday).Should().Be(Monday.AddDays(2));
        ProgressionPlanner.Plan(status)!.ExerciseId.Should().Be("knee-push-up");
    }

    [Fact]
    public void AFirstTest_OfThree_StaysWithTheMainForm()
    {
        var status = After(Begun(ProgressionPrograms.PushUps), 3);

        status.StepIndex.Should().Be(2);
        status.Level.Should().Be(3);
        ProgressionPlanner.Plan(status)!.ExerciseId.Should().Be("push-up");
    }

    [Fact]
    public void AProgramWithOneForm_TakesAFirstTestOfNone_AsOne()
    {
        var status = After(Begun(ProgressionPrograms.Squats), 0);

        status.StepIndex.Should().Be(0);
        status.Level.Should().Be(1);
    }

    // ---- The steps -----------------------------------------------------------

    [Fact]
    public void ATestThatReachesTheTarget_ReachesTheStep_AndEveryLaterOneItCovers()
    {
        var status = After(Begun(ProgressionPrograms.PushUps), 25);

        // Ten and twenty are covered by twenty-five; thirty is next.
        status.Days.Single().StepReached.Should().BeTrue();
        status.StepIndex.Should().Be(4);
        status.Step.Should().Be(new ProgressionStep("push-up", 30));
        status.Level.Should().Be(25);
        status.ShareOfStep.Should().BeApproximately(25 / 30.0, 1e-9);
        ProgressionPlanner.Plan(status)!.Kind.Should().Be(ProgressionDayKind.Training);
    }

    [Fact]
    public void TheLastStepOfTheEasierForm_LeadsToATestOfTheMainOne()
    {
        var status = After(Begun(ProgressionPrograms.PushUps), 1); // to the knees
        status = After(status, 22);                                // 22 on the knees: ten and twenty reached

        status.Days[^1].StepReached.Should().BeTrue();
        status.StepIndex.Should().Be(2);
        status.Step!.ExerciseId.Should().Be("push-up");
        status.Level.Should().BeNull("nobody has seen this person do push-ups from the toes yet");
        // A day of rest after a test done to the end.
        status.NextDate(Monday).Should().Be(Monday.AddDays(2));

        var plan = ProgressionPlanner.Plan(status)!;
        plan.Kind.Should().Be(ProgressionDayKind.Test);
        plan.ExerciseId.Should().Be("push-up");

        // Not a first test any more: two push-ups do not send the person back to the knees.
        status = After(status, 2);
        status.StepIndex.Should().Be(2);
        status.Level.Should().Be(2);
    }

    [Fact]
    public void TheTopStep_EndsTheProgram()
    {
        var status = After(Begun(ProgressionPrograms.PushUps), 52);

        status.IsCompleted.Should().BeTrue();
        status.IsActive.Should().BeFalse();
        status.StepIndex.Should().Be(6);
        status.Step.Should().BeNull();
        status.Level.Should().Be(52);
        status.Best.Should().Be(52);
        status.CompletedOn.Should().Be(Monday);
        status.NextDate(Monday.AddDays(5)).Should().BeNull();
        ProgressionPlanner.Plan(status).Should().BeNull();
    }

    // ---- The days ------------------------------------------------------------

    [Fact]
    public void ADayOfRest_StandsBetweenTwoDays_AndAMissedDayWaits()
    {
        var status = After(Begun(ProgressionPrograms.Abs), 30);

        status.Days.Single().Date.Should().Be(Monday);
        status.NextDate(Monday).Should().Be(Monday.AddDays(2));
        status.IsDueOn(Monday).Should().BeFalse();
        status.IsDueOn(Monday.AddDays(1)).Should().BeFalse();
        status.IsDueOn(Monday.AddDays(2)).Should().BeTrue();
        // Nothing is lost by a week away: the day waits where it was.
        status.NextDate(Monday.AddDays(9)).Should().Be(Monday.AddDays(9));
        status.IsDueOn(Monday.AddDays(9)).Should().BeTrue();
    }

    [Fact]
    public void TheBest_IsTheMostDoneInOneGo_OfTheStepsExercise()
    {
        var status = After(Begun(ProgressionPrograms.PushUps), 10);
        status.Best.Should().Be(10);

        status = After(status, 12);
        status.Best.Should().Be(12);

        Begun(ProgressionPrograms.PushUps).Best.Should().BeNull();
    }

    [Fact]
    public void Days_AreReadInTheirOrder_AndThoseOfAnotherRunAreLeftOut()
    {
        var program = Program(ProgressionPrograms.Abs);
        var run = new ProgressionRun { ProgramId = program.Id, StartDate = Monday };
        var later = new ProgressionDayRecord { RunId = run.Id, Date = Monday.AddDays(2), LevelAfter = 31, StepAfter = 1 };
        var earlier = new ProgressionDayRecord { RunId = run.Id, Date = Monday, LevelAfter = 30, StepAfter = 1 };
        var foreign = new ProgressionDayRecord { RunId = Guid.NewGuid(), Date = Monday.AddDays(4), LevelAfter = 99, StepAfter = 3 };

        var status = ProgressionStatus.From(program, run, [later, foreign, earlier]);

        status.Days.Should().Equal(earlier, later);
        status.Level.Should().Be(31);
        status.StepIndex.Should().Be(1);
    }

    // ---- The whole way -------------------------------------------------------

    [Theory]
    [InlineData(ProgressionPrograms.PushUps, 1)]
    [InlineData(ProgressionPrograms.PushUps, 8)]
    [InlineData(ProgressionPrograms.Abs, 12)]
    [InlineData(ProgressionPrograms.Squats, 15)]
    [InlineData(ProgressionPrograms.PlankHold, 30)]
    [InlineData(ProgressionPrograms.PullUps, 0)]
    [InlineData(ProgressionPrograms.PullUps, 4)]
    [InlineData(ProgressionPrograms.BarDips, 6)]
    [InlineData(ProgressionPrograms.DeadHang, 20)]
    [InlineData(ProgressionPrograms.HangingKneeRaises, 4)]
    public void SomeoneWhoDoesTheLeastEveryDay_ComesToTheTop(string programId, int firstTest)
    {
        var program = Program(programId);
        var status = Begun(programId);
        var days = 0;

        while (!status.IsCompleted)
        {
            (++days).Should().BeLessThan(400, $"{programId} must come to an end");

            var plan = ProgressionPlanner.Plan(status)!;
            plan.Sets.Should().OnlyContain(set => set.Planned % program.Grain == 0);
            plan.Target.Should().Be(program.Steps[plan.StepIndex].Target);
            plan.ExerciseId.Should().Be(program.Steps[plan.StepIndex].ExerciseId);

            if (plan.Kind == ProgressionDayKind.Test)
            {
                plan.Sets.Should().ContainSingle().Which.Open.Should().BeTrue();
                // A test gives what the rule took the person to do; the first one, what was given.
                status = After(status, status.Level ?? firstTest);
            }
            else
            {
                plan.Sets.Should().HaveCount(ProgressionPlanner.SetsPerDay);
                plan.Sets.Should().OnlyContain(set => set.Planned >= program.Grain && set.Planned <= plan.Target);
                plan.Sets.Take(4).Should().OnlyContain(set => !set.Open && set.RestSeconds > 0);
                plan.Sets[^1].Open.Should().BeTrue();
                status = AfterTheLeast(status);
            }
        }

        status.Days.Count(day => day.StepReached).Should().BeGreaterThan(0);
        status.Level.Should().BeGreaterThanOrEqualTo(program.Steps[^1].Target);
        // Every day but the first-test fall to the easier form has a day of rest before it.
        for (var i = 1; i < status.Days.Count; i++)
        {
            var gap = (status.Days[i].Date - status.Days[i - 1].Date).Days;
            gap.Should().Be(status.Days[i - 1].StepAfter < status.Days[i - 1].StepIndex ? 0 : 2);
        }
    }

    // ---- The person's own goal ----------------------------------------------

    private static int[] Targets(ProgressionProgram program) => program.Steps.Select(step => step.Target).ToArray();

    /// <summary>The same run and days, read with another goal: what a person who changed it sees.</summary>
    private static ProgressionStatus WithGoal(ProgressionStatus status, int? goal) => ProgressionStatus.From(
        Program(status.Program.Id),
        new ProgressionRun { Id = status.Run!.Id, ProgramId = status.Run.ProgramId, StartDate = Monday, Goal = goal },
        status.Days);

    [Fact]
    public void AnOwnGoal_IsTheLastStep_AndTheProgramsStepsBelowItStayOnTheWay()
    {
        var pushUps = Program(ProgressionPrograms.PushUps);

        Targets(pushUps.WithGoal(35)).Should().Equal(10, 20, 10, 20, 30, 35);
        Targets(pushUps.WithGoal(70)).Should().Equal(10, 20, 10, 20, 30, 50, 70);
        Targets(pushUps.WithGoal(5)).Should().Equal(10, 20, 5);
        pushUps.WithGoal(35).EntryStepIndex.Should().Be(2, "the easier form stays as it is");
        pushUps.WithGoal(35).MainExerciseId.Should().Be("push-up");
        pushUps.WithGoal(35).Goal.Should().Be(35);

        // Beyond the program's own top the steps go on in the same pattern, ten times larger.
        Targets(pushUps.WithGoal(120)).Should().Equal(10, 20, 10, 20, 30, 50, 100, 120);
        Targets(pushUps.WithGoal(1000)).Should().Equal(10, 20, 10, 20, 30, 50, 100, 200, 300, 500, 1000);

        pushUps.WithGoal(null).Should().BeSameAs(pushUps);
        pushUps.WithGoal(50).Should().BeSameAs(pushUps, "the program's own goal is the program as it is");
    }

    [Fact]
    public void AnOwnGoal_IsAWholeNumberOfGrains_WithinTheProgramsBounds()
    {
        var plank = Program(ProgressionPrograms.PlankHold);
        var pushUps = Program(ProgressionPrograms.PushUps);

        Targets(plank.WithGoal(93)).Should().Equal(60, 95);
        Targets(plank.WithGoal(400)).Should().Equal(60, 120, 180, 300, 400);
        plank.NormalizeGoal(0).Should().Be(5);
        plank.NormalizeGoal(-7).Should().Be(5);
        plank.NormalizeGoal(99999).Should().Be(3600);
        pushUps.NormalizeGoal(0).Should().Be(1);
        pushUps.NormalizeGoal(99999).Should().Be(1000);

        foreach (var program in ProgressionPrograms.All)
        {
            foreach (var goal in new[] { program.MinGoal, program.Goal - program.Grain, program.Goal + program.Grain, program.MaxGoal })
            {
                var own = program.WithGoal(goal);
                Targets(own).Skip(own.EntryStepIndex).Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
                own.Goal.Should().Be(goal);
            }
        }
    }

    [Fact]
    public void AChangedGoal_KeepsWhatWasReached_AndLaysTheStepsAnew()
    {
        // A first test of 25 push-ups: ten and twenty are reached, thirty is in hand.
        var status = After(Begun(ProgressionPrograms.PushUps), 25);
        status.Step!.Target.Should().Be(30);
        status.Days[^1].ReachedAfter.Should().Be(20);

        // A goal between the steps is the step in hand, and the level is kept.
        var nearer = WithGoal(status, 28);
        nearer.Step!.Target.Should().Be(28);
        nearer.Level.Should().Be(25);
        nearer.IsActive.Should().BeTrue();
        ProgressionPlanner.Plan(nearer)!.Kind.Should().Be(ProgressionDayKind.Training);

        // A goal the person has passed already: the program is done.
        var passed = WithGoal(status, 15);
        passed.IsCompleted.Should().BeTrue();
        ProgressionPlanner.Plan(passed).Should().BeNull();

        // And up again: the step in hand is the first one above what was reached, whatever the ladder.
        var further = WithGoal(status, 60);
        Targets(further.Program).Should().Equal(10, 20, 10, 20, 30, 50, 60);
        further.StepIndex.Should().Be(4);
        further.Step!.Target.Should().Be(30);

        // A goal at the level the person has: the next day is a test, and it reaches the goal.
        var atHand = WithGoal(status, 25);
        ProgressionPlanner.Plan(atHand)!.Kind.Should().Be(ProgressionDayKind.Test);
        After(atHand, 26).IsCompleted.Should().BeTrue();
    }

    [Fact]
    public void AChangedGoal_LeavesTheEasierFormAlone()
    {
        // A first test of next to none: the knee form, its first step.
        var status = After(Begun(ProgressionPrograms.PushUps), 1);
        status.StepIndex.Should().Be(0);

        var own = WithGoal(status, 12);

        Targets(own.Program).Should().Equal(10, 20, 10, 12);
        own.StepIndex.Should().Be(0);
        own.Step!.ExerciseId.Should().Be("knee-push-up");

        // Twenty from the knees closes both steps of that form: the test of the main one is next.
        var main = After(own, 20);
        main.Step.Should().Be(new ProgressionStep("push-up", 10));
        main.Days[^1].ReachedAfter.Should().Be(0, "nothing of the main exercise is reached yet");
        main.Level.Should().BeNull();
    }

    [Fact]
    public void AProgramClimbedToTheTop_GoesOn_WhenTheGoalIsRaised()
    {
        var done = After(Begun(ProgressionPrograms.Squats), 110);
        done.IsCompleted.Should().BeTrue();
        done.Days[^1].ReachedAfter.Should().Be(100);

        var raised = WithGoal(done, 150);

        Targets(raised.Program).Should().Equal(20, 40, 60, 100, 150);
        raised.IsCompleted.Should().BeFalse();
        raised.IsActive.Should().BeTrue();
        raised.Step!.Target.Should().Be(150);
        raised.Level.Should().Be(110);
    }

    [Fact]
    public void ADayWrittenBeforeGoalsCouldChange_IsReadByItsStep()
    {
        var status = After(Begun(ProgressionPrograms.Abs), 45); // twenty and forty reached, sixty in hand
        status.Days[^1].ReachedAfter = null;

        status.StepIndex.Should().Be(2);
        status.Step!.Target.Should().Be(60);
    }
}
