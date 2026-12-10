using System;
using System.Collections.Generic;
using Diarion.Services.Health;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// Stretches of sleep from Apple Health turned into hours per day (spec 23, D6): the window from six
/// in the evening to six in the evening, a phone and a watch counted once, "in bed" standing in where
/// nothing measured sleep, and the limits of what is believed to be a night.
/// </summary>
public class SleepNightsTests
{
    private static readonly DateTime Day = new(2026, 12, 2);

    private static SleepSpan Asleep(DateTime from, DateTime to) => HealthTestClock.Span(from, to, asleep: true);

    private static SleepSpan InBed(DateTime from, DateTime to) => HealthTestClock.Span(from, to, asleep: false);

    private static Dictionary<DateTime, double> Hours(DateTime first, DateTime last, params SleepSpan[] spans) =>
        SleepNights.HoursByDay(spans, first, last, HealthTestClock.Kyiv);

    [Fact]
    public void ANightAcrossMidnight_BelongsToTheDayOfWaking()
    {
        var hours = Hours(Day.AddDays(-1), Day,
            Asleep(Day.AddDays(-1).AddHours(23.5), Day.AddHours(7)));

        hours.Should().ContainSingle();
        hours[Day].Should().BeApproximately(7.5, 1e-9);
    }

    [Fact]
    public void APhoneAndAWatchOnTheSameNight_CountOnce()
    {
        var hours = Hours(Day, Day,
            Asleep(Day.AddHours(-1), Day.AddHours(6)),
            Asleep(Day, Day.AddHours(7)),
            Asleep(Day.AddHours(2), Day.AddHours(3)));

        hours[Day].Should().BeApproximately(8, 1e-9);
    }

    [Fact]
    public void StagesOfOneNight_AddUp_AndTheMinutesAwakeBetweenThemAreNotSleep()
    {
        var hours = Hours(Day, Day,
            Asleep(Day.AddHours(-1), Day.AddHours(2)),
            Asleep(Day.AddHours(2.5), Day.AddHours(6.5)));

        hours[Day].Should().BeApproximately(7, 1e-9);
    }

    [Fact]
    public void InBedAlone_StandsInForSleep()
    {
        // All an iPhone without a watch knows.
        var hours = Hours(Day, Day, InBed(Day.AddHours(-1), Day.AddHours(7)));

        hours[Day].Should().BeApproximately(8, 1e-9);
    }

    [Fact]
    public void InBed_IsNotCounted_WhereSleepWasMeasured()
    {
        var hours = Hours(Day, Day,
            InBed(Day.AddHours(-2), Day.AddHours(8)),
            Asleep(Day.AddHours(-0.5), Day.AddHours(6.5)));

        hours[Day].Should().BeApproximately(7, 1e-9);
    }

    [Fact]
    public void AnAfternoonNap_JoinsTheNightOfItsDay()
    {
        var hours = Hours(Day, Day,
            Asleep(Day, Day.AddHours(6)),
            Asleep(Day.AddHours(14), Day.AddHours(15)));

        hours[Day].Should().BeApproximately(7, 1e-9);
    }

    [Fact]
    public void SleepAfterSixInTheEvening_BelongsToTheNextDay()
    {
        var hours = Hours(Day, Day.AddDays(1),
            Asleep(Day, Day.AddHours(6)),
            Asleep(Day.AddHours(19), Day.AddHours(20)),
            Asleep(Day.AddHours(23), Day.AddDays(1).AddHours(6)));

        hours[Day].Should().BeApproximately(6, 1e-9);
        hours[Day.AddDays(1)].Should().BeApproximately(8, 1e-9);
    }

    [Fact]
    public void AStretchAcrossSixInTheEvening_IsCutThere()
    {
        var hours = Hours(Day, Day.AddDays(1),
            Asleep(Day.AddHours(16), Day.AddHours(20)));

        hours[Day].Should().BeApproximately(2, 1e-9);
        hours[Day.AddDays(1)].Should().BeApproximately(2, 1e-9);
    }

    [Fact]
    public void TheNightTheClocksGoForward_HasItsTrueLength()
    {
        // 29 March 2026, three o'clock becomes four: eleven to seven on the wall is seven hours.
        var morning = new DateTime(2026, 3, 29);
        var hours = Hours(morning, morning,
            Asleep(morning.AddHours(-1), morning.AddHours(7)));

        hours[morning].Should().BeApproximately(7, 1e-9);
    }

    [Fact]
    public void TheNightTheClocksGoBack_HasItsTrueLength()
    {
        // 25 October 2026, four o'clock becomes three: eleven to seven on the wall is nine hours.
        var morning = new DateTime(2026, 10, 25);
        var hours = Hours(morning, morning,
            Asleep(morning.AddHours(-1), morning.AddHours(7)));

        hours[morning].Should().BeApproximately(9, 1e-9);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(17)]
    public void LessThanAnHour_OrMoreThanSixteen_IsNotANight(double length)
    {
        var start = Day.AddHours(-6);
        var hours = Hours(Day, Day, Asleep(start, start.AddHours(length)));

        hours.Should().BeEmpty();
    }

    [Fact]
    public void ADayWithNothingMeasured_HasNoValue_AndABackwardsStretchIsIgnored()
    {
        var hours = Hours(Day.AddDays(-2), Day,
            Asleep(Day.AddHours(-1), Day.AddHours(6)),
            HealthTestClock.Span(Day.AddDays(-1).AddHours(5), Day.AddDays(-1).AddHours(1), asleep: true));

        hours.Keys.Should().Equal(Day);
    }
}

/// <summary>
/// A clock in a fixed zone for the tests of what is read from Health: Kyiv's two hours ahead with
/// summer time, written out here so that the tests say the same thing on any machine.
/// </summary>
public sealed class HealthTestClock : TimeProvider
{
    public static readonly TimeZoneInfo Kyiv = TimeZoneInfo.CreateCustomTimeZone(
        "Test/Kyiv",
        TimeSpan.FromHours(2),
        "Kyiv",
        "EET",
        "EEST",
        new[]
        {
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                new DateTime(2000, 1, 1),
                new DateTime(2100, 1, 1),
                TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 3, 5, DayOfWeek.Sunday),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 4, 0, 0), 10, 5, DayOfWeek.Sunday)),
        });

    /// <param name="localNow">The time on the wall in Kyiv.</param>
    public HealthTestClock(DateTime localNow)
    {
        Now = Moment(localNow);
    }

    public DateTimeOffset Now { get; private set; }

    public override TimeZoneInfo LocalTimeZone => Kyiv;

    public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();

    public void Advance(TimeSpan by) => Now += by;

    /// <summary>A time on the wall in Kyiv as the moment it is.</summary>
    public static DateTimeOffset Moment(DateTime local)
    {
        var wallClock = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return new DateTimeOffset(wallClock, Kyiv.GetUtcOffset(wallClock));
    }

    public static SleepSpan Span(DateTime from, DateTime to, bool asleep) => new(Moment(from), Moment(to), asleep);
}
