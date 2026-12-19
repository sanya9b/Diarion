using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Services.Health;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The measured nights as the app shows them, and the one rule for a night wherever one is counted
/// (spec 23, D18 and D19; the owner's word, 2026-12-11: measured nights count too, what a person
/// set by hand comes first, and awakenings in the night are left out of the length).
/// </summary>
public class MeasuredSleepTests
{
    private static readonly DateTime Day = new(2026, 12, 10);

    private static TimeSpan At(int hour, int minute = 0) => new(hour, minute, 0);

    private static HealthDay Row(DateTime day, double? hours, int? from = 23 * 60, int? to = 7 * 60 + 10, int? steps = null) =>
        new()
        {
            Id = HealthDay.KeyOf(day),
            SleepHours = hours,
            SleepStartMinute = hours is null ? null : from,
            SleepEndMinute = hours is null ? null : to,
            Steps = steps,
        };

    // ---- the nights out of the rows kept ---------------------------------------

    [Fact]
    public void ANight_HasItsEndsItsHoursAndItsScore()
    {
        // Thirteen nights from 23:00, then one more: eight hours of it asleep.
        var rows = Enumerable.Range(0, 14).Select(back => Row(Day.AddDays(-back), 8)).ToList();

        var nights = MeasuredSleep.Nights(rows, Day, Day);

        nights.Keys.Should().Equal(Day);
        nights[Day].Should().Be(new MeasuredNight(At(23), At(7, 10), 8, 100));
        nights[Day].Stars.Should().Be(5);
    }

    [Fact]
    public void RowsBeforeTheWindow_OnlySayWhenThePersonUsuallyFallsAsleep()
    {
        // Usually at 23:00; this once at 01:00, two hours late: the bedtime part is lost.
        var rows = Enumerable.Range(1, 13).Select(back => Row(Day.AddDays(-back), 8)).ToList();
        rows.Add(Row(Day, 8, from: 60, to: 9 * 60 + 10));

        var nights = MeasuredSleep.Nights(rows, Day, Day);

        nights.Should().HaveCount(1, "the earlier rows are not nights of the window");
        nights[Day].Score.Should().Be(70);
        nights[Day].Stars.Should().Be(3);
    }

    [Fact]
    public void BedtimesOlderThanThirteenDays_AreNotLookedAt()
    {
        // Three nights at 03:00, but a fortnight and more ago: nothing says "usually".
        var rows = Enumerable.Range(14, 3).Select(back => Row(Day.AddDays(-back), 8, from: 3 * 60, to: 11 * 60 + 10)).ToList();
        rows.Add(Row(Day, 8));

        MeasuredSleep.Nights(rows, Day, Day)[Day].Score.Should().Be(100, "fifty and twenty of seventy");
    }

    [Fact]
    public void ANightKeptWithoutItsTimes_HasItsHoursAndNoScore()
    {
        var nights = MeasuredSleep.Nights(new[] { Row(Day, 7.5, from: null, to: null) }, Day, Day);

        nights[Day].Should().Be(new MeasuredNight(null, null, 7.5, null));
        nights[Day].Stars.Should().Be(0);
    }

    [Fact]
    public void ARowWithoutSleep_IsNoNight()
    {
        var rows = new[] { Row(Day, null, steps: 8432), Row(Day.AddDays(-1), 0) };

        MeasuredSleep.Nights(rows, Day.AddDays(-1), Day).Should().BeEmpty();
        MeasuredSleep.Nights(null, Day, Day).Should().BeEmpty();
    }

    // ---- the service: only where sleep is read from Health ---------------------

    [Fact]
    public async Task WithSleepOn_TheRowsAreReadFromThirteenDaysBeforeTheFirstDay()
    {
        var health = new Mock<IHealthSyncService>();
        health.Setup(h => h.IsEnabled(HealthMetric.Sleep)).Returns(true);
        var days = new Mock<IHealthDayStore>();
        days.Setup(d => d.GetRangeAsync(Day.AddDays(-15), Day))
            .ReturnsAsync(new[] { Row(Day.AddDays(-2), 6), Row(Day, 8) });

        var nights = await new MeasuredSleep(health.Object, days.Object).GetNightsAsync(Day.AddDays(-2), Day.AddHours(9));

        nights.Keys.Should().BeEquivalentTo(new[] { Day.AddDays(-2), Day });
    }

    [Fact]
    public async Task WithSleepOff_ThereAreNoNights_AndTheDatabaseIsNotRead()
    {
        // A copy brought to a phone where Health is not read: the day screen shows no night there,
        // and what it does not show is not counted either.
        var health = new Mock<IHealthSyncService>();
        health.Setup(h => h.IsEnabled(HealthMetric.Sleep)).Returns(false);
        var days = new Mock<IHealthDayStore>(MockBehavior.Strict);

        var nights = await new MeasuredSleep(health.Object, days.Object).GetNightsAsync(Day.AddDays(-7), Day);

        nights.Should().BeEmpty();
    }

    // ---- the one rule for a night ----------------------------------------------

    private static readonly MeasuredNight Measured = new(At(23, 15), At(6, 50), 7.2, 89);

    [Fact]
    public void ATypedNight_IsCountedByItsOwnTimes()
    {
        ShownNight.Length(At(22), At(6), Measured).Should().Be(TimeSpan.FromHours(8));
        ShownNight.Length(At(22), At(6), null).Should().Be(TimeSpan.FromHours(8));
        ShownNight.Length(At(1), At(9, 30), null).Should().Be(new TimeSpan(8, 30, 0));
    }

    [Fact]
    public void AMeasuredNight_IsAsLongAsFromFallingAsleepToWaking_NotAsItsHoursAsleep()
    {
        // 23:15 to 06:50 is 7 h 35 min; the 7.2 hours asleep leave the awakenings out, the length
        // does not (the owner's word: awakenings in the night are left out of the count).
        ShownNight.Length(null, null, Measured).Should().Be(new TimeSpan(7, 35, 0));
    }

    [Fact]
    public void ATimeTypedIntoOneField_GoesWithTheMeasuredTimeOfTheOther()
    {
        ShownNight.Length(At(0, 50), null, Measured).Should().Be(TimeSpan.FromHours(6));
        ShownNight.Length(null, At(8, 15), Measured).Should().Be(TimeSpan.FromHours(9));
    }

    [Fact]
    public void ANightKeptWithoutItsTimes_IsAsLongAsItsHours_UnlessATimeIsTyped()
    {
        var hoursAlone = new MeasuredNight(null, null, 7.42, null);

        ShownNight.Length(null, null, hoursAlone).Should().Be(new TimeSpan(7, 25, 0), "7.42 hours to the minute");
        ShownNight.Length(At(23), null, hoursAlone).Should().BeNull("one typed time and no other is no length");
    }

    [Fact]
    public void WithNothingTypedAndNothingMeasured_ThereIsNoNight()
    {
        ShownNight.Length(null, null, null).Should().BeNull();
        ShownNight.Length(At(23), null, null).Should().BeNull();
        ShownNight.Length(null, At(7), null).Should().BeNull();
    }

    [Fact]
    public void TheStarsAPersonSet_ComeBeforeThoseOfTheScore()
    {
        ShownNight.Quality(2, Measured).Should().Be(2);
        ShownNight.Quality(0, Measured).Should().Be(4, "eighty-nine points: four stars and nine over");
        ShownNight.Quality(0, new MeasuredNight(null, null, 7.42, null)).Should().Be(0, "no score, no stars");
        ShownNight.Quality(0, null).Should().Be(0);
    }
}
