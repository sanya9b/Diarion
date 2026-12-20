using System;
using System.Collections.Generic;
using System.Linq;
using Diarion.Models;
using Diarion.Services;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

public class CycleOutlookCalculatorTests
{
    private static readonly DateTime Today = new(2026, 7, 1);

    /// <summary>
    /// The forecast today sees when one five-day period started <paramref name="startedDaysAgo"/> days
    /// ago and the profile's cycle is 28 days, so the next one is expected 28 days after that start.
    /// </summary>
    private static CycleForecast ForecastWithLastPeriod(int startedDaysAgo, int periodDays = 5)
    {
        var days = Enumerable.Range(0, periodDays)
            .Select(i => Today.AddDays(-startedDaysAgo + i))
            .Where(day => day <= Today)
            .ToList();

        var history = CycleForecastCalculator.BuildHistory(days);
        return CycleForecastCalculator.Describe(history, new UserProfile { CycleLength = 28, PeriodLength = 5 }, Today, Today);
    }

    [Fact]
    public void For_WithNothingRecorded_SaysNothing()
    {
        var forecast = CycleForecastCalculator.Describe(CycleHistory.Empty, new UserProfile(), Today, Today);

        CycleOutlookCalculator.For(forecast, Today).Should().Be(CycleOutlook.None);
    }

    [Fact]
    public void For_WithNoForecastAtAll_SaysNothing()
    {
        CycleOutlookCalculator.For(null, Today).Should().Be(CycleOutlook.None);
    }

    [Fact]
    public void For_MoreThanAWeekAhead_SaysNothing()
    {
        // Day 20 of a 28-day cycle: eight days to go. The line would stand there most of the month.
        CycleOutlookCalculator.For(ForecastWithLastPeriod(startedDaysAgo: 20), Today).Should().Be(CycleOutlook.None);
    }

    [Theory]
    [InlineData(21, 7)]
    [InlineData(25, 3)]
    [InlineData(26, 2)]
    public void For_WithinAWeek_CountsTheDaysLeft(int startedDaysAgo, int expectedDays)
    {
        CycleOutlookCalculator.For(ForecastWithLastPeriod(startedDaysAgo), Today)
            .Should().Be(new CycleOutlook(CycleOutlookKind.InDays, expectedDays));
    }

    [Fact]
    public void For_TheDayBefore_SaysTomorrow()
    {
        CycleOutlookCalculator.For(ForecastWithLastPeriod(startedDaysAgo: 27), Today).Kind
            .Should().Be(CycleOutlookKind.Tomorrow);
    }

    [Fact]
    public void For_OnTheExpectedDay_SaysToday()
    {
        CycleOutlookCalculator.For(ForecastWithLastPeriod(startedDaysAgo: 28), Today).Kind
            .Should().Be(CycleOutlookKind.Today);
    }

    [Theory]
    [InlineData(29, 1)]
    [InlineData(40, 12)]
    [InlineData(42, 14)]
    public void For_PastTheExpectedDay_CountsTheDaysLate(int startedDaysAgo, int expectedDaysLate)
    {
        CycleOutlookCalculator.For(ForecastWithLastPeriod(startedDaysAgo), Today)
            .Should().Be(new CycleOutlook(CycleOutlookKind.Late, expectedDaysLate));
    }

    [Theory]
    [InlineData(43)]
    [InlineData(120)]
    public void For_MoreThanTwoWeeksLate_SaysNothing(int startedDaysAgo)
    {
        // Past two weeks it is a gap in the records or a time without periods; a count that grows on the
        // home screen every day would be nagging. The cycle page still gives the number.
        var forecast = ForecastWithLastPeriod(startedDaysAgo);

        forecast.DaysLate.Should().BeGreaterThan(CycleOutlookCalculator.MaxLateDays);
        CycleOutlookCalculator.For(forecast, Today).Should().Be(CycleOutlook.None);
    }

    [Fact]
    public void For_OnPause_SaysNothing()
    {
        // Three days before the expected day, which without the pause is "in ~3 days".
        var days = new List<DateTime> { Today.AddDays(-25) };
        var history = CycleForecastCalculator.BuildHistory(days);
        var paused = new UserProfile { CycleLength = 28, PeriodLength = 5, CyclePausedSince = Today.AddDays(-2) };

        var forecast = CycleForecastCalculator.Describe(history, paused, Today, Today);

        CycleOutlookCalculator.For(forecast, Today).Should().Be(CycleOutlook.None);
    }

    [Fact]
    public void For_OnARecordedPeriodDay_SaysNothing()
    {
        // The late period was recorded today: the new forecast is four weeks off, and today is a period day.
        var forecast = ForecastWithLastPeriod(startedDaysAgo: 0, periodDays: 1);

        forecast.IsPeriodDay.Should().BeTrue();
        CycleOutlookCalculator.For(forecast, Today).Should().Be(CycleOutlook.None);
    }

    [Fact]
    public void For_TodayMarkedInsideAPredictedWindow_SaysNothing()
    {
        // A lone marked day counts as a period day even when the forecast, built from an older history,
        // still expects the next one within the week.
        var forecast = new CycleForecast
        {
            IsAvailable = true,
            IsPeriodDay = true,
            PredictedNextStart = Today.AddDays(2)
        };

        CycleOutlookCalculator.For(forecast, Today).Should().Be(CycleOutlook.None);
    }

    [Fact]
    public void For_AveragedHistory_FollowsThePersonsOwnCycle()
    {
        // Three periods 30 days apart; the last began 27 days ago, so the next is three days off,
        // not tomorrow as the profile's 28 days would have it.
        var starts = new[] { 87, 57, 27 };
        var days = starts.SelectMany(s => Enumerable.Range(0, 4).Select(i => Today.AddDays(-s + i))).ToList();
        var history = CycleForecastCalculator.BuildHistory(days);
        var forecast = CycleForecastCalculator.Describe(history, new UserProfile { CycleLength = 28 }, Today, Today);

        CycleOutlookCalculator.For(forecast, Today).Should().Be(new CycleOutlook(CycleOutlookKind.InDays, 3));
    }
}
