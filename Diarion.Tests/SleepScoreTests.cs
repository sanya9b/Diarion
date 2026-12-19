using System;
using System.Linq;
using Diarion.Services.Health;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The app's own score of a measured night and the stars it gives (spec 23, D19). Apple gives its
/// score to no app, so the numbers here are this app's: duration 50, bedtime 30, interruptions 20,
/// each counted the way <see cref="SleepScore"/> says.
/// </summary>
public class SleepScoreTests
{
    private static TimeSpan At(int hour, int minute = 0) => new(hour, minute, 0);

    /// <summary>Thirteen earlier nights that all began at the same time.</summary>
    private static TimeSpan[] Usually(TimeSpan bedtime) => Enumerable.Repeat(bedtime, SleepScore.BedtimeNights).ToArray();

    [Fact]
    public void AFullNightAtTheUsualTime_WithHardlyAMinuteAwake_IsAHundred()
    {
        // Eight hours asleep between 23:00 and 07:10: ten minutes awake.
        SleepScore.Of(8, At(23), At(7, 10), Usually(At(23))).Should().Be(100);
    }

    [Theory]
    [InlineData(8.0, 100)]  // all fifty
    [InlineData(7.0, 88)]   // 37.5 + 30 + 20, a half rounds up
    [InlineData(6.0, 75)]   // 25
    [InlineData(5.0, 63)]   // 12.5
    [InlineData(4.0, 50)]   // none
    [InlineData(2.0, 50)]   // none, and not less than none
    [InlineData(11.0, 100)] // not more than fifty
    public void Duration_RisesEvenlyFromFourHoursToEight(double hours, int expected)
    {
        // The night is as long as the sleep and ten minutes: nothing is lost to waking.
        var end = At(0) + TimeSpan.FromHours(hours) + TimeSpan.FromMinutes(10);

        SleepScore.Of(hours, At(0), end, Usually(At(0))).Should().Be(expected);
    }

    [Theory]
    [InlineData(0, 100)]     // on time
    [InlineData(15, 100)]    // a quarter of an hour is on time
    [InlineData(67.5, 85)]   // half way to two hours: fifteen of the thirty
    [InlineData(120, 70)]    // two hours late: none
    [InlineData(300, 70)]    // and not less than none
    public void Bedtime_LosesItsPointsEvenlyFromAQuarterOfAnHourOffToTwoHours(double minutesLate, int expected)
    {
        var start = At(23) + TimeSpan.FromMinutes(minutesLate);
        var end = start + TimeSpan.FromHours(8) + TimeSpan.FromMinutes(5);

        SleepScore.Of(8, WrapDay(start), WrapDay(end), Usually(At(23))).Should().Be(expected);
    }

    [Fact]
    public void GoingToBedEarlierThanUsual_CountsTheSameAsLater()
    {
        var early = SleepScore.Of(8, At(21, 52, 30), At(5, 57, 30), Usually(At(23)));
        var late = SleepScore.Of(8, At(0, 7, 30), At(8, 12, 30), Usually(At(23)));

        early.Should().Be(85);
        late.Should().Be(85);
    }

    [Theory]
    [InlineData(20, 100)]  // a night has minutes awake: twenty cost nothing
    [InlineData(55, 90)]   // half way: ten of the twenty
    [InlineData(90, 80)]   // none
    [InlineData(200, 80)]  // and not less than none
    public void Interruptions_LoseTheirPointsEvenlyFromTwentyMinutesAwakeToNinety(int minutesAwake, int expected)
    {
        var end = At(23) + TimeSpan.FromHours(8) + TimeSpan.FromMinutes(minutesAwake);

        SleepScore.Of(8, At(23), WrapDay(end), Usually(At(23))).Should().Be(expected);
    }

    [Fact]
    public void HoursLongerThanTheNight_AreNoTimeAwake()
    {
        // A nap counted into the hours: eight of them in a night of seven.
        SleepScore.Of(8, At(0), At(7), Usually(At(0))).Should().Be(100);
    }

    [Fact]
    public void TheUsualBedtime_IsTheMiddleOne_AndMidnightIsNoEdge()
    {
        // Around midnight, half before it and half after; one very late night among them.
        var earlier = new[] { At(23, 30), At(0, 30), At(23, 45), At(0, 15), At(0), At(4) };

        // The middle of the six is between 00:00 and 00:15; ten past midnight is on time.
        SleepScore.Of(8, At(0, 10), At(8, 20), earlier).Should().Be(100);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void WithoutThreeEarlierNights_TheTwoOtherPartsStandForTheHundred(int earlierNights)
    {
        var earlier = Enumerable.Repeat(At(3), earlierNights).ToArray();

        // A full night: fifty and twenty of seventy. The earlier nights, hours away, say nothing yet.
        SleepScore.Of(8, At(23), At(7, 10), earlier).Should().Be(100);

        // Six hours: twenty-five and twenty of seventy.
        SleepScore.Of(6, At(23), At(5, 20), earlier).Should().Be(64);
    }

    [Fact]
    public void ANightWithoutItsTimes_OrWithoutSleep_HasNoScore()
    {
        SleepScore.Of(7.5, null, null, Usually(At(23))).Should().BeNull();
        SleepScore.Of(7.5, At(23), null, Usually(At(23))).Should().BeNull();
        SleepScore.Of(7.5, null, At(7), Usually(At(23))).Should().BeNull();
        SleepScore.Of(0, At(23), At(7), Usually(At(23))).Should().BeNull();
    }

    [Theory]
    [InlineData(100, 5)]
    [InlineData(92, 5)]  // four stars and twelve over
    [InlineData(91, 4)]  // eleven over is not more than eleven
    [InlineData(80, 4)]
    [InlineData(72, 4)]
    [InlineData(71, 3)]
    [InlineData(60, 3)]
    [InlineData(52, 3)]
    [InlineData(51, 2)]
    [InlineData(40, 2)]
    [InlineData(32, 2)]
    [InlineData(31, 1)]
    [InlineData(20, 1)]
    [InlineData(12, 1)]
    [InlineData(11, 1)]  // by the rule none; a measured night is never "not rated"
    [InlineData(0, 1)]
    public void Stars_AreOneForEveryTwentyPoints_AndOneMoreWhenOverElevenAreLeft(int score, int stars)
    {
        SleepScore.Stars(score).Should().Be(stars);
    }

    private static TimeSpan At(int hour, int minute, int second) => new(hour, minute, second);

    /// <summary>A time of day: what a clock shows after so long.</summary>
    private static TimeSpan WrapDay(TimeSpan time) => TimeSpan.FromTicks(time.Ticks % TimeSpan.TicksPerDay);
}
