using System.Collections.Generic;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Services;
using Diarion.Services.Health;
using Diarion.ViewModels.Statistics;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The line under "too few days yet" in Statistics (spec 23, D1): sleep and steps can come from
/// Apple Health. Only where there is a Health, only while a switch is still off, and only in the
/// state that is short of days.
/// </summary>
public class HealthStatsHintTests
{
    private readonly Mock<IHealthSyncService> _health = new();
    private readonly Mock<INavigationService> _navigation = new();
    private readonly Mock<IStatisticsService> _stats = new();
    private readonly Mock<ICorrelationService> _correlation = new();

    public HealthStatsHintTests()
    {
        _health.SetupGet(h => h.IsAvailable).Returns(true);
        _health.Setup(h => h.IsEnabled(It.IsAny<HealthMetric>())).Returns(false);

        _stats.Setup(s => s.GetMoodStatisticsAsync(It.IsAny<StatsRange>()))
              .ReturnsAsync(new MoodStatistics
              {
                  EmotionCounts = new Dictionary<Emotion, int> { { Emotion.Happy, 6 } },
                  TopEmotion = Emotion.Happy,
              });
        _correlation.Setup(c => c.GetMoodCorrelationsAsync(It.IsAny<StatsRange>(), It.IsAny<int>()))
                    .ReturnsAsync(new List<MoodCorrelation>());
        _correlation.Setup(c => c.GetEnergyCorrelationsAsync(It.IsAny<StatsRange>(), It.IsAny<int>()))
                    .ReturnsAsync(new List<MoodCorrelation>());
        _correlation.Setup(c => c.GetReadinessAsync(It.IsAny<StatsRange>(), It.IsAny<int>()))
                    .ReturnsAsync(new CorrelationReadiness(6, 14));
    }

    private MoodStatsViewModel Build(bool withHealth = true) =>
        new(_stats.Object, _correlation.Object, withHealth ? _health.Object : null, _navigation.Object);

    private static Task Load(MoodStatsViewModel vm) => vm.LoadDataAsync(StatsRange.LastDays(30));

    [Fact]
    public async Task TooFewDays_AndHealthNotSwitchedOn_ShowsTheHint()
    {
        var vm = Build();

        await Load(vm);

        vm.HasInsightProgress.Should().BeTrue();
        vm.ShowHealthHint.Should().BeTrue();
    }

    [Fact]
    public async Task OneSwitchStillOff_KeepsTheHint()
    {
        _health.Setup(h => h.IsEnabled(HealthMetric.Sleep)).Returns(true);
        var vm = Build();

        await Load(vm);

        vm.ShowHealthHint.Should().BeTrue();
    }

    [Fact]
    public async Task BothSwitchesOn_NoHint()
    {
        _health.Setup(h => h.IsEnabled(It.IsAny<HealthMetric>())).Returns(true);
        var vm = Build();

        await Load(vm);

        vm.ShowHealthHint.Should().BeFalse();
    }

    [Fact]
    public async Task WhereThereIsNoHealth_NoHint()
    {
        _health.SetupGet(h => h.IsAvailable).Returns(false);
        var vm = Build();

        await Load(vm);

        vm.ShowHealthHint.Should().BeFalse();
    }

    [Fact]
    public async Task WithoutTheService_NoHint_AndTheCommandDoesNothing()
    {
        var vm = new MoodStatsViewModel(_stats.Object, _correlation.Object);

        await Load(vm);
        await vm.OpenHealthAccessCommand.ExecuteAsync(null);

        vm.ShowHealthHint.Should().BeFalse();
    }

    [Fact]
    public async Task AnEmptyDiary_ShowsTheHintToo()
    {
        _stats.Setup(s => s.GetMoodStatisticsAsync(It.IsAny<StatsRange>()))
              .ReturnsAsync(new MoodStatistics { EmotionCounts = new Dictionary<Emotion, int>(), TopEmotion = Emotion.None });
        var vm = Build();

        await Load(vm);

        vm.HasInsightProgress.Should().BeTrue();
        vm.ShowHealthHint.Should().BeTrue();
    }

    [Fact]
    public async Task ComparedAndNothingHeld_NoHint()
    {
        // More days are not what this state is short of.
        _correlation.Setup(c => c.GetMoodCorrelationsAsync(It.IsAny<StatsRange>(), It.IsAny<int>()))
                    .ReturnsAsync(new List<MoodCorrelation> { new() { FactorKey = CorrelationService.Factors.Steps } });
        var vm = Build();

        await Load(vm);

        vm.HasCorrelations.Should().BeFalse();
        vm.HasInsightProgress.Should().BeTrue();
        vm.ShowHealthHint.Should().BeFalse();
    }

    [Fact]
    public async Task TheHintGoesAway_OnceTheSwitchesAreOn()
    {
        var vm = Build();
        await Load(vm);
        vm.ShowHealthHint.Should().BeTrue();

        _health.Setup(h => h.IsEnabled(It.IsAny<HealthMetric>())).Returns(true);
        await Load(vm);

        vm.ShowHealthHint.Should().BeFalse();
    }

    [Fact]
    public async Task TheHint_LeadsToTheCardInTheSettings()
    {
        var vm = Build();

        await vm.OpenHealthAccessCommand.ExecuteAsync(null);

        _navigation.Verify(n => n.NavigateToAsync(
            "//ProfilePage",
            It.Is<IDictionary<string, object>>(p =>
                p.Count == 1
                && (string)p[Diarion.ViewModels.HealthAccessViewModel.RouteParameter] == Diarion.ViewModels.HealthAccessViewModel.RouteValue)),
            Times.Once);
    }
}
