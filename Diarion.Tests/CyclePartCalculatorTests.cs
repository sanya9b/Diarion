using System;
using System.Collections.Generic;
using System.Linq;
using Diarion.Models;
using Diarion.Services;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The parts of a recorded cycle (spec 24, B): which days are cut, and into what. One rule for the
/// factor "days before a period" and for the chart of the cycle tab.
/// </summary>
public class CyclePartCalculatorTests
{
    private static readonly DateTime First = new(2026, 3, 1);

    /// <summary>A record of periods, each given as the day it began (counted from the first) and its length.</summary>
    private static CycleHistory History(params (int StartDay, int Length)[] periods) =>
        CycleForecastCalculator.BuildHistory(periods
            .SelectMany(p => Enumerable.Range(0, p.Length).Select(i => First.AddDays(p.StartDay + i)))
            .ToList());

    private static List<CyclePart> PartsOf(CyclePartDays labelled, int fromDay, int count) =>
        Enumerable.Range(fromDay, count).Select(i => labelled.Days[First.AddDays(i)]).ToList();

    [Fact]
    public void ACycleOf28Days_IsCutIntoPeriodTwoHalvesAndTheLastFiveDays()
    {
        var labelled = CyclePartCalculator.Label(History((0, 5), (28, 5)));

        labelled.CycleCount.Should().Be(1);
        labelled.Days.Should().HaveCount(28);
        labelled.From.Should().Be(First);
        labelled.To.Should().Be(First.AddDays(27));

        PartsOf(labelled, 0, 5).Should().OnlyContain(p => p == CyclePart.Period);
        PartsOf(labelled, 5, 9).Should().OnlyContain(p => p == CyclePart.AfterPeriod);
        PartsOf(labelled, 14, 9).Should().OnlyContain(p => p == CyclePart.Middle);
        PartsOf(labelled, 23, 5).Should().OnlyContain(p => p == CyclePart.BeforePeriod);
    }

    [Fact]
    public void AnOddDayBetween_GoesToTheFirstHalf()
    {
        // 27 days: five of the period, five before the next, seventeen between.
        var labelled = CyclePartCalculator.Label(History((0, 5), (27, 5)));

        labelled.Days.Values.Count(p => p == CyclePart.AfterPeriod).Should().Be(9);
        labelled.Days.Values.Count(p => p == CyclePart.Middle).Should().Be(8);
        labelled.Days.Values.Count(p => p == CyclePart.BeforePeriod).Should().Be(CyclePartCalculator.DaysBeforePeriod);
    }

    [Fact]
    public void TheCycleStillRunning_HasNoParts()
    {
        CyclePartCalculator.Label(History((0, 5))).IsEmpty.Should().BeTrue(
            "one period begins a cycle and ends none");

        var labelled = CyclePartCalculator.Label(History((0, 5), (28, 5)));

        labelled.Days.Should().NotContainKey(First.AddDays(28),
            "the days from the latest period on belong to a cycle whose end nobody knows yet");
        labelled.Days.Should().NotContainKey(First.AddDays(40));
    }

    [Fact]
    public void AHoleInTheRecord_IsNotACycle()
    {
        // Sixty days between two marks is a month nobody recorded, not a cycle of sixty days.
        var labelled = CyclePartCalculator.Label(History((0, 5), (60, 5), (88, 5)));

        labelled.CycleCount.Should().Be(1);
        labelled.From.Should().Be(First.AddDays(60));
        labelled.Days.Should().HaveCount(28);
        labelled.Days.Should().NotContainKey(First.AddDays(30));
        labelled.Days.Should().NotContainKey(First.AddDays(57),
            "the days before the second period are not 'before a period' of a cycle that was not recorded");
    }

    [Fact]
    public void AForgottenDayInsideThePeriod_IsAPeriodDay()
    {
        // Days 0, 1, 3, 4 are marked; day 2 was forgotten and is still inside the same period.
        var marked = new[] { 0, 1, 3, 4, 28, 29 }.Select(i => First.AddDays(i)).ToList();

        var labelled = CyclePartCalculator.Label(CycleForecastCalculator.BuildHistory(marked));

        labelled.Days[First.AddDays(2)].Should().Be(CyclePart.Period);
        labelled.Days[First.AddDays(5)].Should().Be(CyclePart.AfterPeriod);
    }

    [Fact]
    public void ALongPeriodRunningIntoTheLastDays_StaysThePeriod()
    {
        // A cycle of 21 days with 18 marked: the marked days are the period, whatever their place.
        var labelled = CyclePartCalculator.Label(History((0, 18), (21, 5)));

        PartsOf(labelled, 0, 18).Should().OnlyContain(p => p == CyclePart.Period);
        PartsOf(labelled, 18, 3).Should().OnlyContain(p => p == CyclePart.BeforePeriod);
        labelled.Days.Values.Should().NotContain(CyclePart.AfterPeriod);
        labelled.Days.Values.Should().NotContain(CyclePart.Middle);
    }

    [Fact]
    public void OnlyTheLatestCycles_AreTakenWhenAsked()
    {
        var history = History((0, 5), (28, 5), (56, 5), (84, 5));

        CyclePartCalculator.Label(history).CycleCount.Should().Be(3);

        var latest = CyclePartCalculator.Label(history, latestCycles: 2);

        latest.CycleCount.Should().Be(2);
        latest.From.Should().Be(First.AddDays(28));
        latest.To.Should().Be(First.AddDays(83));
        latest.Days.Should().NotContainKey(First);
    }

    [Fact]
    public void NoRecord_NoParts()
    {
        CyclePartCalculator.Label(null).IsEmpty.Should().BeTrue();
        CyclePartCalculator.Label(CycleHistory.Empty).IsEmpty.Should().BeTrue();
        CyclePartCalculator.Label(null).From.Should().BeNull();
    }

    [Fact]
    public void Average_IsTheMeanOfTheDaysThatHaveAValue()
    {
        var labelled = CyclePartCalculator.Label(History((0, 5), (28, 5)));
        var values = new Dictionary<DateTime, double>
        {
            [First] = 2,                    // period
            [First.AddDays(1)] = 4,         // period
            [First.AddDays(24)] = 10,       // before the next period
            [First.AddDays(30)] = 1000      // outside any complete cycle: not counted
        };

        var averages = CyclePartCalculator.Average(labelled, values);

        averages.Select(a => a.Part).Should().Equal(
            CyclePart.Period, CyclePart.AfterPeriod, CyclePart.Middle, CyclePart.BeforePeriod);
        averages[0].Should().Be(new CyclePartAverage(CyclePart.Period, 3, 2));
        averages[1].Should().Be(new CyclePartAverage(CyclePart.AfterPeriod, 0, 0));
        averages[2].Days.Should().Be(0);
        averages[3].Should().Be(new CyclePartAverage(CyclePart.BeforePeriod, 10, 1));
    }

    [Fact]
    public void Average_OfNothing_IsFourEmptyParts()
    {
        CyclePartCalculator.Average(null, null).Should().HaveCount(4).And.OnlyContain(a => a.Days == 0);
        CyclePartCalculator.Average(CyclePartDays.Empty, new Dictionary<DateTime, double> { [First] = 1 })
            .Should().OnlyContain(a => a.Days == 0);
    }

    [Fact]
    public void ANumberIsCompared_OnlyWhenTwoPartsHaveTheirDays()
    {
        static CyclePartAverage Of(CyclePart part, int days) => new(part, 1, days);

        CyclePartCalculator.CanCompare(new[]
        {
            Of(CyclePart.Period, 3), Of(CyclePart.AfterPeriod, 0), Of(CyclePart.Middle, 2), Of(CyclePart.BeforePeriod, 3)
        }).Should().BeTrue();

        CyclePartCalculator.CanCompare(new[]
        {
            Of(CyclePart.Period, 30), Of(CyclePart.AfterPeriod, 2), Of(CyclePart.Middle, 2), Of(CyclePart.BeforePeriod, 2)
        }).Should().BeFalse("one bar alone compares nothing");

        CyclePartCalculator.CanCompare(null).Should().BeFalse();
    }
}
