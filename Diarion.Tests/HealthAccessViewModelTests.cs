using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Health;
using Diarion.Services.Workouts;
using Diarion.ViewModels;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The "Apple Health" card (spec 23, D1, D3, D4, D13): each switch asks about its own metric, the
/// app's words come before the system's sheet, and switching off says what is deleted.
/// </summary>
public class HealthAccessViewModelTests
{
    private readonly Mock<IHealthSyncService> _health = new();
    private readonly Mock<IDialogService> _dialogs = new();
    private readonly Dictionary<HealthMetric, bool> _enabled = new()
    {
        [HealthMetric.Sleep] = false,
        [HealthMetric.Steps] = false,
    };

    /// <summary>What happened, in the order it happened.</summary>
    private readonly List<string> _log = new();

    public HealthAccessViewModelTests()
    {
        _health.SetupGet(h => h.IsAvailable).Returns(true);
        _health.Setup(h => h.IsEnabled(It.IsAny<HealthMetric>())).Returns((HealthMetric m) => _enabled[m]);
        _health.Setup(h => h.HasRecentDataAsync(It.IsAny<HealthMetric>())).ReturnsAsync(true);
        _health.Setup(h => h.SetEnabledAsync(It.IsAny<HealthMetric>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
               .ReturnsAsync((HealthMetric m, bool on, CancellationToken _) =>
               {
                   _log.Add($"set {m} {on}");
                   _enabled[m] = on;
                   return true;
               });

        _dialogs.Setup(d => d.ShowAlertAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .Returns((string title, string _, string button) =>
                {
                    _log.Add($"alert {title} [{button}]");
                    return Task.CompletedTask;
                });
        _dialogs.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync(true);
    }

    private HealthAccessViewModel Build() => new(_health.Object, _dialogs.Object);

    private static async Task Settle(HealthAccessViewModel vm)
    {
        vm.LastChange.Should().NotBeNull("moving a switch starts a change");
        await vm.LastChange!;
    }

    [Fact]
    public async Task WhereThereIsNoHealth_TheCardIsNotThere_AndNothingIsRead()
    {
        _health.SetupGet(h => h.IsAvailable).Returns(false);
        var vm = Build();

        await vm.LoadAsync();

        vm.IsSupported.Should().BeFalse();
        _health.Verify(h => h.IsEnabled(It.IsAny<HealthMetric>()), Times.Never);
        _health.Verify(h => h.HasRecentDataAsync(It.IsAny<HealthMetric>()), Times.Never);
    }

    [Fact]
    public async Task Load_ShowsWhatWasSwitchedOn_WithoutAskingAnything()
    {
        _enabled[HealthMetric.Sleep] = true;
        var vm = Build();

        await vm.LoadAsync();

        vm.IsSleepEnabled.Should().BeTrue();
        vm.IsStepsEnabled.Should().BeFalse();
        vm.LastChange.Should().BeNull("reading the switches is not the person moving them");
        _log.Should().BeEmpty();
    }

    [Fact]
    public async Task SwitchingSleepOn_SaysOurWordsFirst_ThenAsksAboutSleepAlone()
    {
        var vm = Build();
        await vm.LoadAsync();

        vm.IsSleepEnabled = true;
        await Settle(vm);

        _log.Should().Equal(
            $"alert {AppResources.HealthConsentSleepTitle} [{AppResources.HealthConsentContinue}]",
            "set Sleep True");
        _dialogs.Verify(d => d.ShowAlertAsync(
            AppResources.HealthConsentSleepTitle, AppResources.HealthConsentSleepText, AppResources.HealthConsentContinue), Times.Once);
        vm.IsSleepEnabled.Should().BeTrue();
        vm.IsStepsEnabled.Should().BeFalse();
        vm.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task SwitchingStepsOn_AsksAboutStepsAlone()
    {
        var vm = Build();
        await vm.LoadAsync();

        vm.IsStepsEnabled = true;
        await Settle(vm);

        _log.Should().Equal(
            $"alert {AppResources.HealthConsentStepsTitle} [{AppResources.HealthConsentContinue}]",
            "set Steps True");
        _health.Verify(h => h.SetEnabledAsync(HealthMetric.Sleep, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task OurWords_OfferNoWayRoundTheSystemSheet()
    {
        // Apple's guidelines for a screen before a system request: one button, and not "Allow".
        var vm = Build();
        await vm.LoadAsync();

        vm.IsSleepEnabled = true;
        await Settle(vm);

        _dialogs.Verify(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task WhileTheChangeIsUnderWay_TheCardIsBusy()
    {
        var words = new TaskCompletionSource();
        _dialogs.Setup(d => d.ShowAlertAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>())).Returns(words.Task);
        var vm = Build();
        await vm.LoadAsync();

        vm.IsSleepEnabled = true;

        vm.IsBusy.Should().BeTrue();
        vm.IsNotBusy.Should().BeFalse();
        _health.Verify(h => h.SetEnabledAsync(It.IsAny<HealthMetric>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never,
            "the system's sheet waits for the person to read our words");

        words.SetResult();
        await Settle(vm);

        vm.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task WhenTheSheetCouldNotBeShown_TheSwitchGoesBack_AndThePersonIsTold()
    {
        _health.Setup(h => h.SetEnabledAsync(HealthMetric.Sleep, true, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var vm = Build();
        await vm.LoadAsync();

        vm.IsSleepEnabled = true;
        await Settle(vm);

        vm.IsSleepEnabled.Should().BeFalse();
        _dialogs.Verify(d => d.ShowAlertAsync(AppResources.HealthCardTitle, AppResources.HealthCouldNotAsk, AppResources.OkButtonLabel), Times.Once);
    }

    [Fact]
    public async Task SwitchingOff_SaysWhatIsDeleted_AndDeletesOnAYes()
    {
        _enabled[HealthMetric.Steps] = true;
        var vm = Build();
        await vm.LoadAsync();

        vm.IsStepsEnabled = false;
        await Settle(vm);

        _dialogs.Verify(d => d.ShowConfirmationAsync(
            AppResources.HealthCardTitle, AppResources.HealthOffStepsText, AppResources.HealthOffConfirm, AppResources.HealthOffKeep), Times.Once);
        _log.Should().Equal("set Steps False");
        vm.IsStepsEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task SwitchingOff_AndKeeping_LeavesEverythingAsItWas()
    {
        _enabled[HealthMetric.Sleep] = true;
        _dialogs.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync(false);
        var vm = Build();
        await vm.LoadAsync();

        vm.IsSleepEnabled = false;
        await Settle(vm);

        vm.IsSleepEnabled.Should().BeTrue();
        _dialogs.Verify(d => d.ShowConfirmationAsync(
            AppResources.HealthCardTitle, AppResources.HealthOffSleepText, AppResources.HealthOffConfirm, AppResources.HealthOffKeep), Times.Once);
        _health.Verify(h => h.SetEnabledAsync(It.IsAny<HealthMetric>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ASwitchThatIsOn_WithAMonthOfNothingBehindIt_ShowsWhereToLook()
    {
        _enabled[HealthMetric.Sleep] = true;
        _enabled[HealthMetric.Steps] = true;
        _health.Setup(h => h.HasRecentDataAsync(HealthMetric.Sleep)).ReturnsAsync(false);
        var vm = Build();

        await vm.LoadAsync();

        vm.ShowSleepQuietHint.Should().BeTrue();
        vm.ShowStepsQuietHint.Should().BeFalse("steps did come");
    }

    [Fact]
    public async Task ASwitchThatIsOff_NeverShowsTheHint()
    {
        _health.Setup(h => h.HasRecentDataAsync(It.IsAny<HealthMetric>())).ReturnsAsync(false);
        var vm = Build();

        await vm.LoadAsync();

        vm.ShowSleepQuietHint.Should().BeFalse();
        vm.ShowStepsQuietHint.Should().BeFalse();
    }

    [Fact]
    public async Task ARefusalOnTheSystemSheet_LooksLikeNothing_AndTheHintComesAtOnce()
    {
        // The system does not say it was refused: the switch stays on and Health gives nothing.
        _health.Setup(h => h.HasRecentDataAsync(HealthMetric.Sleep)).ReturnsAsync(false);
        var vm = Build();
        await vm.LoadAsync();

        vm.IsSleepEnabled = true;
        await Settle(vm);

        vm.IsSleepEnabled.Should().BeTrue();
        vm.ShowSleepQuietHint.Should().BeTrue();
    }

    [Fact]
    public async Task SwitchingOff_TakesTheHintAway()
    {
        _enabled[HealthMetric.Sleep] = true;
        _health.Setup(h => h.HasRecentDataAsync(HealthMetric.Sleep)).ReturnsAsync(false);
        var vm = Build();
        await vm.LoadAsync();
        vm.ShowSleepQuietHint.Should().BeTrue();

        vm.IsSleepEnabled = false;
        await Settle(vm);

        vm.ShowSleepQuietHint.Should().BeFalse();
    }

    [Fact]
    public async Task AFailureInTheMiddle_PutsTheSwitchWhereTheDeviceSaysItIs()
    {
        _health.Setup(h => h.SetEnabledAsync(HealthMetric.Steps, true, It.IsAny<CancellationToken>()))
               .ThrowsAsync(new System.InvalidOperationException("the phone was locked"));
        var vm = Build();
        await vm.LoadAsync();

        vm.IsStepsEnabled = true;
        await Settle(vm);

        vm.IsStepsEnabled.Should().BeFalse();
        vm.IsBusy.Should().BeFalse();
    }

    // ---- The third switch: the phone's workouts go to Health (spec 22, R16) ---------

    private readonly Mock<IWorkoutHealthWriter> _workouts = new();
    private WorkoutHealthStatus _workoutStatus = WorkoutHealthStatus.Offered;

    /// <summary>A card with the writer behind it; its sheet answers as the test says.</summary>
    private HealthAccessViewModel BuildWithWorkouts(bool sheetCanBeShown = true, WorkoutHealthStatus afterTheSheet = WorkoutHealthStatus.On)
    {
        _workouts.SetupGet(w => w.Status).Returns(() => _workoutStatus);
        _workouts.Setup(w => w.EnableAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() =>
        {
            _log.Add("enable workouts");
            if (sheetCanBeShown) _workoutStatus = afterTheSheet;
            return sheetCanBeShown;
        });
        _workouts.Setup(w => w.Disable()).Callback(() =>
        {
            _log.Add("disable workouts");
            _workoutStatus = WorkoutHealthStatus.Off;
        });
        return new HealthAccessViewModel(_health.Object, _dialogs.Object, _workouts.Object);
    }

    [Theory]
    [InlineData(WorkoutHealthStatus.Offered, false, false)]
    [InlineData(WorkoutHealthStatus.Off, false, false)]
    [InlineData(WorkoutHealthStatus.On, true, false)]
    [InlineData(WorkoutHealthStatus.Refused, true, true)]
    public async Task Load_ShowsTheWorkoutsSwitchAsItStands_WithoutAskingAnything(
        WorkoutHealthStatus status, bool on, bool hint)
    {
        _workoutStatus = status;
        var vm = BuildWithWorkouts();

        await vm.LoadAsync();

        vm.IsWorkoutsEnabled.Should().Be(on);
        vm.ShowWorkoutsRefusedHint.Should().Be(hint);
        _log.Should().BeEmpty();
    }

    [Fact]
    public async Task SwitchingWorkoutsOn_SaysTheAppsWordsFirst_ThenAsksTheSystem()
    {
        var vm = BuildWithWorkouts();
        await vm.LoadAsync();

        vm.IsWorkoutsEnabled = true;
        await Settle(vm);

        _log.Should().Equal(
            $"alert {AppResources.HealthConsentWorkoutsTitle} [{AppResources.HealthConsentContinue}]",
            "enable workouts");
        vm.IsWorkoutsEnabled.Should().BeTrue();
        vm.ShowWorkoutsRefusedHint.Should().BeFalse();
        vm.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task ANoOnTheSystemsSheet_LeavesTheSwitchOn_AndSaysWhereToAllowIt()
    {
        var vm = BuildWithWorkouts(afterTheSheet: WorkoutHealthStatus.Refused);
        await vm.LoadAsync();

        vm.IsWorkoutsEnabled = true;
        await Settle(vm);

        vm.IsWorkoutsEnabled.Should().BeTrue();
        vm.ShowWorkoutsRefusedHint.Should().BeTrue();
    }

    [Fact]
    public async Task ASystemThatCouldNotBeAskedAboutWorkouts_PutsTheSwitchBack_AndSaysSo()
    {
        var vm = BuildWithWorkouts(sheetCanBeShown: false);
        await vm.LoadAsync();

        vm.IsWorkoutsEnabled = true;
        await Settle(vm);

        vm.IsWorkoutsEnabled.Should().BeFalse();
        _dialogs.Verify(d => d.ShowAlertAsync(AppResources.HealthCardTitle, AppResources.HealthCouldNotAsk, AppResources.OkButtonLabel), Times.Once);
    }

    [Fact]
    public async Task SwitchingWorkoutsOff_DeletesNothing_SoItAsksNothing()
    {
        _workoutStatus = WorkoutHealthStatus.On;
        var vm = BuildWithWorkouts();
        await vm.LoadAsync();

        vm.IsWorkoutsEnabled = false;
        await Settle(vm);

        _log.Should().Equal("disable workouts");
        vm.IsWorkoutsEnabled.Should().BeFalse();
        _dialogs.Verify(
            d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()),
            Times.Never);
    }

    [Fact]
    public async Task SwitchingTheRefusedSwitchOff_TakesTheHintAway()
    {
        _workoutStatus = WorkoutHealthStatus.Refused;
        var vm = BuildWithWorkouts();
        await vm.LoadAsync();
        vm.ShowWorkoutsRefusedHint.Should().BeTrue();

        vm.IsWorkoutsEnabled = false;
        await Settle(vm);

        vm.ShowWorkoutsRefusedHint.Should().BeFalse();
    }

    [Fact]
    public async Task ACardWithoutTheWriterBehindIt_KeepsTheWorkoutsSwitchOff()
    {
        var vm = Build();

        await vm.LoadAsync();

        vm.IsWorkoutsEnabled.Should().BeFalse();
        vm.ShowWorkoutsRefusedHint.Should().BeFalse();
    }
}
