using Diarion.Models.Workouts;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The calories of a session nobody measured (spec 22, R16): an estimate from the weight, the time
/// and the pace of the level. The numbers here are the rule's own, worked out by hand.
/// </summary>
public class WorkoutEnergyTests
{
    [Theory]
    // (effort - 1) x kilograms x hours: 2.5 x 70 x 0.1333, 4.5 x 70 x 0.1333, 6 x 70 x 0.1333.
    [InlineData(WorkoutLevel.Beginner, 23)]
    [InlineData(WorkoutLevel.Intermediate, 42)]
    [InlineData(WorkoutLevel.Advanced, 56)]
    public void EightMinutes_AtSeventyKilograms_CostMoreTheFasterThePace(WorkoutLevel level, double expected)
    {
        WorkoutEnergy.Estimate(70, level, 480).Should().Be(expected);
    }

    [Fact]
    public void AHeavierBody_BurnsMore_ForTheSameSession()
    {
        var light = WorkoutEnergy.Estimate(55, WorkoutLevel.Intermediate, 480);
        var heavy = WorkoutEnergy.Estimate(95, WorkoutLevel.Intermediate, 480);

        light.Should().Be(33);
        heavy.Should().Be(57);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    [InlineData(7.0)]
    [InlineData(700.0)]
    public void WithNoWeightInTheProfile_OrOneThatIsNoBody_ATypicalWeightIsCountedWith(double? weight)
    {
        WorkoutEnergy.Estimate(weight, WorkoutLevel.Intermediate, 480)
            .Should().Be(WorkoutEnergy.Estimate(WorkoutEnergy.TypicalWeightKg, WorkoutLevel.Intermediate, 480));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void NoTimeSpent_IsNoEnergy(int seconds)
    {
        WorkoutEnergy.Estimate(70, WorkoutLevel.Advanced, seconds).Should().BeNull();
    }

    [Fact]
    public void AFewSecondsThatRoundToNothing_AreNoEnergy_NotAZero()
    {
        WorkoutEnergy.Estimate(70, WorkoutLevel.Beginner, 5).Should().BeNull();
    }

    [Fact]
    public void TheNumberIsWhole()
    {
        var energy = WorkoutEnergy.Estimate(63.5, WorkoutLevel.Intermediate, 437)!.Value;

        energy.Should().Be(System.Math.Round(energy));
    }
}
