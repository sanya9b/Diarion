using System;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Services;
using Diarion.ViewModels;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

public class OnboardingViewModelTests
{
    private readonly Mock<IProfileService> _profile = new();
    private readonly Mock<INotificationService> _notifications = new();
    private readonly UserProfile _saved = new();

    public OnboardingViewModelTests()
    {
        _profile.Setup(s => s.GetUserProfileAsync()).ReturnsAsync(_saved);
        _notifications.Setup(n => n.RequestPermissionsAsync()).ReturnsAsync(true);
    }

    /// <summary>
    /// The real module service, because half of what onboarding does is write the profile through it;
    /// a mock here would leave that wiring untested in both directions.
    /// </summary>
    private OnboardingViewModel CreateViewModel() =>
        new(_profile.Object, _notifications.Object, new OnboardingModuleService(new MenuConfigurationService()));

    [Fact]
    public async Task Complete_WithReminderEnabled_SavesProfileAndSchedules()
    {
        var vm = CreateViewModel();
        vm.IsDailyReminderEnabled = true;
        vm.DailyReminderTime = new TimeSpan(9, 30, 0);
        var completed = false;
        vm.Completed = () => completed = true;

        await vm.CompleteCommand.ExecuteAsync(null);

        _profile.Verify(s => s.SaveUserProfileAsync(
            It.Is<UserProfile>(p => p.IsDailyReminderEnabled && p.DailyReminderTime == new TimeSpan(9, 30, 0))), Times.Once);
        _notifications.Verify(n => n.ScheduleDailyJournalReminder(new TimeSpan(9, 30, 0)), Times.Once);
        completed.Should().BeTrue();
    }

    [Fact]
    public async Task Complete_WithReminderDisabled_CancelsAndDoesNotSchedule()
    {
        var vm = CreateViewModel();
        vm.IsDailyReminderEnabled = false;
        var completed = false;
        vm.Completed = () => completed = true;

        await vm.CompleteCommand.ExecuteAsync(null);

        _notifications.Verify(n => n.ScheduleDailyJournalReminder(It.IsAny<TimeSpan>()), Times.Never);
        _notifications.Verify(n => n.CancelDailyJournalReminder(), Times.Once);
        completed.Should().BeTrue();
    }

    [Fact]
    public void Starts_OnTheFirstStep_WithNoWayBack()
    {
        var vm = CreateViewModel();

        vm.CurrentStep.Should().Be(OnboardingViewModel.WelcomeStep);
        vm.IsWelcomeStep.Should().BeTrue();
        vm.CanGoBack.Should().BeFalse();
        vm.CanGoNext.Should().BeTrue();
        vm.CanSkip.Should().BeTrue();
        vm.BackCommand.CanExecute(null).Should().BeFalse();
        vm.StepDots.Should().HaveCount(OnboardingViewModel.StepCount);
        vm.StepDots.Count(d => d.IsActive).Should().Be(1);
        vm.StepDots[0].IsActive.Should().BeTrue();
    }

    [Fact]
    public void Next_WalksToTheLastStepAndStops()
    {
        var vm = CreateViewModel();

        for (var i = 0; i < OnboardingViewModel.StepCount - 1; i++)
        {
            vm.NextCommand.CanExecute(null).Should().BeTrue();
            vm.NextCommand.Execute(null);
        }

        vm.CurrentStep.Should().Be(OnboardingViewModel.ReminderStep);
        vm.IsReminderStep.Should().BeTrue();
        vm.CanGoNext.Should().BeFalse();
        vm.NextCommand.CanExecute(null).Should().BeFalse();

        // Skip disappears exactly where the finishing button appears, so there are never two ways out.
        vm.CanSkip.Should().BeFalse();
    }

    [Fact]
    public void Back_ReturnsToThePreviousStepAndMovesTheDot()
    {
        var vm = CreateViewModel();
        vm.NextCommand.Execute(null);
        vm.NextCommand.Execute(null);

        vm.IsReminderStep.Should().BeTrue();
        vm.StepDots[OnboardingViewModel.ReminderStep].IsActive.Should().BeTrue();

        vm.BackCommand.Execute(null);

        vm.CurrentStep.Should().Be(OnboardingViewModel.ModulesStep);
        vm.IsModulesStep.Should().BeTrue();
        vm.StepDots[OnboardingViewModel.ModulesStep].IsActive.Should().BeTrue();
        vm.StepDots.Count(d => d.IsActive).Should().Be(1);
    }

    /// <summary>
    /// The two explaining screens moved into the home-screen guide, and the count is asserted here so
    /// that removing or adding one is a deliberate edit rather than something the dots quietly absorb.
    /// </summary>
    [Fact]
    public void Onboarding_IsThreeScreens_TwoOfWhichAskSomething()
    {
        OnboardingViewModel.StepCount.Should().Be(3);
        OnboardingViewModel.WelcomeStep.Should().Be(0);
        OnboardingViewModel.ModulesStep.Should().Be(1);
        OnboardingViewModel.ReminderStep.Should().Be(2);
    }

    [Fact]
    public void Modules_AreSplitIntoTheTwoGroups_AndAllStartOn_ExceptTheCycleCalendar()
    {
        var vm = CreateViewModel();

        vm.DailyEntryModules.Should().NotBeEmpty();
        vm.SectionModules.Should().NotBeEmpty();
        vm.DailyEntryModules.Should().OnlyContain(m => m.Group == OnboardingModuleGroup.DailyEntry);
        vm.SectionModules.Should().OnlyContain(m => m.Group == OnboardingModuleGroup.Section);
        vm.DailyEntryModules.Concat(vm.SectionModules)
            .Where(m => m.Id != OnboardingModuleService.CycleId)
            .Should().OnlyContain(m => m.IsSelected);
        Cycle(vm).IsSelected.Should().BeFalse();
    }

    // ---- The cycle calendar (spec 24, A4) ----

    private static OnboardingModule Cycle(OnboardingViewModel vm)
        => vm.DailyEntryModules.Single(m => m.Id == OnboardingModuleService.CycleId);

    private static OnboardingModule Health(OnboardingViewModel vm)
        => vm.DailyEntryModules.Single(m => m.Id == OnboardingModuleService.HealthId);

    [Fact]
    public async Task JustTappingThrough_LeavesTheCycleCalendarOff_AndAsksNoDate()
    {
        var vm = CreateViewModel();
        Cycle(vm).AsksBirthDate.Should().BeFalse("an unchecked row asks nothing");

        vm.NextCommand.Execute(null);
        vm.NextCommand.Execute(null);
        await vm.CompleteCommand.ExecuteAsync(null);

        _saved.IsMenstrualTrackingEnabled.Should().BeFalse();
        _saved.BirthDate.Should().BeNull();
    }

    [Fact]
    public void TickingTheCycleRow_ShowsTheDateQuestion_AndUntickingHidesIt()
    {
        var vm = CreateViewModel();
        var cycle = Cycle(vm);
        var told = new System.Collections.Generic.List<string?>();
        cycle.PropertyChanged += (_, e) => told.Add(e.PropertyName);

        cycle.IsSelected = true;

        cycle.AsksBirthDate.Should().BeTrue();
        told.Should().Contain(nameof(OnboardingModule.AsksBirthDate), "the question's visibility on screen is bound to it");

        cycle.IsSelected = false;

        cycle.AsksBirthDate.Should().BeFalse();
    }

    [Fact]
    public void TheDateQuestion_StartsNotTold_AndTheButtonOpensItOnAnAdultsDate()
    {
        var date = Cycle(CreateViewModel()).BirthDate!;
        var told = new System.Collections.Generic.List<string?>();
        date.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        date.HasDate.Should().BeFalse();
        date.IsNotSet.Should().BeTrue();
        date.Value.Should().BeNull();

        date.SetCommand.Execute(null);

        date.HasDate.Should().BeTrue();
        date.IsNotSet.Should().BeFalse();
        told.Should().Contain(nameof(OnboardingBirthDate.IsNotSet), "the button and the note give way to the picker");
        date.Value.Should().Be(DateTime.Today.AddYears(-25));
        date.Date.Should().BeOnOrAfter(date.Minimum).And.BeOnOrBefore(date.Maximum);

        date.ClearCommand.Execute(null);

        date.Value.Should().BeNull();
        date.IsNotSet.Should().BeTrue();
    }

    [Fact]
    public void TickingTheCycleRow_TicksHealthToo()
    {
        var vm = CreateViewModel();
        Health(vm).IsSelected = false;

        Cycle(vm).IsSelected = true;

        Health(vm).IsSelected.Should().BeTrue("the calendar is recorded and read in the health block");
    }

    [Fact]
    public void UntickingHealth_UnticksTheCycleRow()
    {
        var vm = CreateViewModel();
        Cycle(vm).IsSelected = true;

        Health(vm).IsSelected = false;

        Cycle(vm).IsSelected.Should().BeFalse();
    }

    [Fact]
    public void UntickingTheCycleRow_LeavesHealthAsItWas()
    {
        var vm = CreateViewModel();
        Cycle(vm).IsSelected = true;

        Cycle(vm).IsSelected = false;

        Health(vm).IsSelected.Should().BeTrue();
    }

    [Fact]
    public void ARowThatNeedsNothing_MovesNoOtherTick()
    {
        var vm = CreateViewModel();
        var before = vm.DailyEntryModules.Concat(vm.SectionModules).ToDictionary(m => m.Id, m => m.IsSelected);

        vm.DailyEntryModules.Single(m => m.Id == "Food").IsSelected = false;

        var after = vm.DailyEntryModules.Concat(vm.SectionModules).ToDictionary(m => m.Id, m => m.IsSelected);
        after.Where(pair => pair.Key != "Food").Should().BeEquivalentTo(before.Where(pair => pair.Key != "Food"));
    }

    [Fact]
    public async Task Complete_WithTheCycleRowTickedAndADateTold_SavesTheCalendarSwitchedOn()
    {
        var vm = CreateViewModel();
        var cycle = Cycle(vm);
        var birthDate = new DateTime(1996, 8, 17);
        cycle.IsSelected = true;
        cycle.BirthDate!.SetCommand.Execute(null);
        cycle.BirthDate.Date = birthDate;

        await vm.CompleteCommand.ExecuteAsync(null);

        _profile.Verify(s => s.SaveUserProfileAsync(
            It.Is<UserProfile>(p => p.IsMenstrualTrackingEnabled && p.BirthDate == birthDate && p.IsHealthBlockVisible)), Times.Once);
        _saved.IsCycleTrackingActive.Should().BeTrue();
    }

    [Fact]
    public async Task Complete_WithTheCycleRowTickedAndNoDate_SavesTheCalendarOff()
    {
        var vm = CreateViewModel();
        Cycle(vm).IsSelected = true;

        await vm.CompleteCommand.ExecuteAsync(null);

        _saved.IsMenstrualTrackingEnabled.Should().BeFalse();
        _saved.BirthDate.Should().BeNull();
    }

    [Fact]
    public async Task Skip_KeepsTheCycleCalendarThatWasTickedWithItsDate()
    {
        var vm = CreateViewModel();
        var cycle = Cycle(vm);
        cycle.IsSelected = true;
        cycle.BirthDate!.SetCommand.Execute(null);
        cycle.BirthDate.Date = new DateTime(1996, 8, 17);

        await vm.SkipCommand.ExecuteAsync(null);

        _saved.IsMenstrualTrackingEnabled.Should().BeTrue("skip keeps whatever was already ticked");
    }

    [Fact]
    public async Task Complete_WritesTheModuleChoicesIntoTheProfile()
    {
        var vm = CreateViewModel();
        vm.DailyEntryModules.Single(m => m.Id == "Food").IsSelected = false;
        vm.SectionModules.Single(m => m.Id == "Reading").IsSelected = false;

        await vm.CompleteCommand.ExecuteAsync(null);

        _saved.IsFoodBlockVisible.Should().BeFalse();
        _saved.IsMoodBlockVisible.Should().BeTrue();
        _saved.QuickMenuOrder.Should().NotBeNull();
        _saved.QuickMenuOrder!.Should().Contain("Reading", "an unchecked tile is demoted, not dropped");
        _saved.QuickMenuOrder.IndexOf("Reading").Should().BeGreaterThan(_saved.QuickMenuOrder.IndexOf("Notes"));
    }

    [Fact]
    public async Task Skip_AsksForNothing_EvenWithTheReminderSwitchStillOn()
    {
        var vm = CreateViewModel();
        vm.IsDailyReminderEnabled = true;
        var completed = false;
        vm.Completed = () => completed = true;

        await vm.SkipCommand.ExecuteAsync(null);

        // The tap that says "leave me alone" must not be the tap that raises a permission prompt.
        _notifications.Verify(n => n.RequestPermissionsAsync(), Times.Never);
        _notifications.Verify(n => n.ScheduleDailyJournalReminder(It.IsAny<TimeSpan>()), Times.Never);
        _saved.IsDailyReminderEnabled.Should().BeFalse();
        completed.Should().BeTrue();
    }

    [Fact]
    public async Task Skip_KeepsTheChoicesAlreadyMade()
    {
        var vm = CreateViewModel();
        vm.DailyEntryModules.Single(m => m.Id == "Sleep").IsSelected = false;

        await vm.SkipCommand.ExecuteAsync(null);

        _saved.IsSleepBlockVisible.Should().BeFalse();
        _profile.Verify(s => s.SaveUserProfileAsync(It.IsAny<UserProfile>()), Times.Once);
    }
}
