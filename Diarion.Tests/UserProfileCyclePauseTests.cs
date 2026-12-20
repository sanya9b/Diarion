using System;
using Diarion.Models;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>The pause of the cycle (spec 24, A2): what ends it by itself, and what does not.</summary>
public class UserProfileCyclePauseTests
{
    private static readonly DateTime PausedOn = new(2026, 12, 20);

    [Fact]
    public void ANewProfile_IsNotPaused()
    {
        new UserProfile().IsCyclePaused.Should().BeFalse("every profile written before the field existed reads the same");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(74)]
    public void APeriodThatBeganOnTheDayOfThePauseOrLater_EndsIt(int startFromPauseDay)
    {
        var profile = new UserProfile { CyclePausedSince = PausedOn };

        profile.EndCyclePauseIfPeriodBegan(PausedOn.AddDays(startFromPauseDay)).Should().BeTrue();

        profile.IsCyclePaused.Should().BeFalse();
        profile.CyclePausedSince.Should().BeNull();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-200)]
    public void APeriodThatBeganEarlier_LeavesThePause(int startFromPauseDay)
    {
        // History being filled in afterwards.
        var profile = new UserProfile { CyclePausedSince = PausedOn };

        profile.EndCyclePauseIfPeriodBegan(PausedOn.AddDays(startFromPauseDay)).Should().BeFalse();

        profile.CyclePausedSince.Should().Be(PausedOn);
    }

    [Fact]
    public void WithoutAPause_ThereIsNothingToEnd()
    {
        new UserProfile().EndCyclePauseIfPeriodBegan(PausedOn).Should().BeFalse();
    }

    [Fact]
    public void ThePause_LeavesTrackingOn()
    {
        // The drop button, the symptoms and the statistics stay; only the forecast goes quiet.
        var profile = new UserProfile
        {
            Gender = GenderType.Female,
            BirthDate = DateTime.Today.AddYears(-30),
            IsMenstrualTrackingEnabled = true,
            CyclePausedSince = PausedOn
        };

        profile.IsCycleTrackingActive.Should().BeTrue();
    }
}
