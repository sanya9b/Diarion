using Diarion.Models;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// A habit counted in minutes and what a workout does to its day (spec 22; the owner's word,
/// 2026-12-20: «Так, додавати хвилини»): which units read as minutes, how seconds become
/// minutes, and how a row of a day takes them.
/// </summary>
public class HabitMinutesTests
{
    private static HabitMeasure Measure(string unit, double goal = 30) => new() { Unit = unit, DailyGoal = goal, Step = 5 };

    [Theory]
    [InlineData("хв")]
    [InlineData("хв.")]
    [InlineData("Хв")]
    [InlineData("  хвилин ")]
    [InlineData("хвилини")]
    [InlineData("min")]
    [InlineData("mins.")]
    [InlineData("Minutes")]
    public void AUnitThatSaysMinutes_CountsMinutes(string unit)
    {
        HabitMinutes.Counts(Measure(unit)).Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("км")]
    [InlineData("кроків")]
    [InlineData("m")]
    [InlineData("мл")]
    [InlineData("хвиль")]
    public void AnyOtherUnit_DoesNot(string unit)
    {
        HabitMinutes.Counts(Measure(unit)).Should().BeFalse();
    }

    [Fact]
    public void AHabitThatIsNotCounted_OrHasNoGoal_DoesNotCountMinutes()
    {
        HabitMinutes.Counts(null).Should().BeFalse();
        HabitMinutes.Counts(Measure("хв", goal: 0)).Should().BeFalse("a measure without a goal is a yes/no habit again");
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(29, 1)]
    [InlineData(90, 2)]
    [InlineData(420, 7)]
    [InlineData(449, 7)]
    [InlineData(450, 8)]
    [InlineData(2700, 45)]
    public void Seconds_BecomeWholeMinutes_AndNeverNone(int seconds, double minutes)
    {
        HabitMinutes.Of(seconds).Should().Be(minutes);
    }

    [Fact]
    public void AYesNoHabit_IsTicked_AndASecondActivityChangesNothing()
    {
        var row = new HabitItem();

        HabitMinutes.Add(row, 12).Should().BeTrue();
        row.IsCompleted.Should().BeTrue();
        row.Amount.Should().BeNull();

        HabitMinutes.Add(row, 20).Should().BeFalse();
    }

    [Fact]
    public void AHabitCountedInMinutes_TakesTheMinutes_AndItsTickFollowsTheGoal()
    {
        var row = new HabitItem { Measure = Measure("хв") };

        HabitMinutes.Add(row, 12).Should().BeTrue();
        row.Amount.Should().Be(12);
        row.IsCompleted.Should().BeFalse("twelve minutes of thirty");

        HabitMinutes.Add(row, 20).Should().BeTrue();
        row.Amount.Should().Be(32);
        row.IsCompleted.Should().BeTrue();
    }

    [Fact]
    public void ATickPutByHand_Stays_WhenMinutesComeUnderTheGoal()
    {
        var row = new HabitItem { Measure = Measure("хв"), IsCompleted = true };

        HabitMinutes.Add(row, 12).Should().BeTrue();

        row.Amount.Should().Be(12);
        row.IsCompleted.Should().BeTrue("the person said the day was done");
    }

    [Fact]
    public void AHabitCountedInSomethingElse_GetsTheTickAlone()
    {
        var row = new HabitItem { Measure = Measure("км", goal: 5), Amount = 2 };

        HabitMinutes.Add(row, 12).Should().BeTrue();

        row.Amount.Should().Be(2, "minutes are not kilometres");
        row.IsCompleted.Should().BeTrue();
    }
}
