using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Models;
using Diarion.Services;
using Diarion.ViewModels;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>The settings bubble that records a period by its first and last day.</summary>
public class CycleRecordViewModelTests
{
    private readonly Mock<ICycleLogService> _cycleLogService = new();
    private readonly Mock<IProfileService> _profileService = new();

    public CycleRecordViewModelTests()
    {
        Profile(periodLength: 5);
        MarkedDates();
        Logs();
    }

    private void Logs(params CycleLog[] logs) =>
        _cycleLogService.Setup(s => s.GetLogsAsync()).ReturnsAsync(logs.ToList());

    private void Profile(int periodLength) =>
        _profileService.Setup(s => s.GetUserProfileAsync())
            .ReturnsAsync(new UserProfile { Gender = GenderType.Female, IsMenstrualTrackingEnabled = true, PeriodLength = periodLength });

    private void MarkedDates(params DateTime[] dates) =>
        _cycleLogService.Setup(s => s.GetMarkedDatesAsync()).ReturnsAsync(dates.ToList());

    private CycleRecordViewModel CreateVm() => new(_cycleLogService.Object, _profileService.Object);

    [Fact]
    public async Task Open_StartsOnToday_AndCapsTheDefaultEndAtToday()
    {
        var vm = CreateVm();

        await vm.OpenCommand.ExecuteAsync(null);

        vm.IsOpen.Should().BeTrue();
        vm.Start.Should().Be(DateTime.Today);
        vm.End.Should().Be(DateTime.Today, "the profile's five days would run into the future");
        vm.Days.Should().Be(1);
        vm.CanSave.Should().BeTrue();
    }

    [Fact]
    public async Task Open_OnTheDayTheHomeScreenShows_ShowsThatDaysSymptoms()
    {
        var day = DateTime.Today.AddDays(-2);
        Logs(new CycleLog { Date = day, Symptoms = { CycleSymptoms.Cramps, CycleSymptoms.Fatigue }, IsSymptomOnly = true });
        var vm = CreateVm();

        await vm.OpenCommand.ExecuteAsync(day);

        vm.SymptomDay.Should().Be(day);
        vm.Symptoms.Select(s => s.Key).Should().Equal(CycleSymptoms.All);
        vm.Symptoms.Where(s => s.IsSelected).Select(s => s.Key)
            .Should().BeEquivalentTo(new[] { CycleSymptoms.Cramps, CycleSymptoms.Fatigue });
        vm.CanLogSymptoms.Should().BeTrue();
        vm.SymptomsTitle.Should().NotBe(Diarion.Resources.Localization.AppResources.CycleSymptomsToday, "it is not today");
    }

    [Fact]
    public async Task Open_WithoutADay_ShowsTodaysSymptoms()
    {
        var vm = CreateVm();

        await vm.OpenCommand.ExecuteAsync(null);

        vm.SymptomDay.Should().Be(DateTime.Today);
        vm.SymptomsTitle.Should().Be(Diarion.Resources.Localization.AppResources.CycleSymptomsToday);
        vm.Symptoms.Should().HaveCount(CycleSymptoms.All.Length).And.OnlyContain(s => !s.IsSelected);
    }

    [Fact]
    public async Task ToggleSymptom_SavesTheDaysSymptomsAtOnce()
    {
        var day = DateTime.Today.AddDays(-1);
        Logs(new CycleLog { Date = day, Symptoms = { CycleSymptoms.Headache }, IsSymptomOnly = true });
        var vm = CreateVm();
        await vm.OpenCommand.ExecuteAsync(day);

        await vm.ToggleSymptomCommand.ExecuteAsync(vm.Symptoms.Single(s => s.Key == CycleSymptoms.Cramps));

        _cycleLogService.Verify(s => s.SetSymptomsAsync(day,
            It.Is<IEnumerable<string>>(keys => keys.OrderBy(k => k).SequenceEqual(new[] { CycleSymptoms.Cramps, CycleSymptoms.Headache }.OrderBy(k => k)))),
            Times.Once);
        vm.Symptoms.Single(s => s.Key == CycleSymptoms.Cramps).FillColorKey.Should().Be("Theme_Berry");
    }

    [Fact]
    public async Task ADayStillToCome_HasNoSymptomsToNote()
    {
        var vm = CreateVm();
        await vm.OpenCommand.ExecuteAsync(DateTime.Today.AddDays(3));

        await vm.ToggleSymptomCommand.ExecuteAsync(vm.Symptoms[0]);

        vm.CanLogSymptoms.Should().BeFalse();
        vm.Symptoms[0].IsSelected.Should().BeFalse();
        _cycleLogService.Verify(s => s.SetSymptomsAsync(It.IsAny<DateTime>(), It.IsAny<IEnumerable<string>>()), Times.Never);
    }

    [Fact]
    public async Task Open_Again_PutsTheBubbleAway()
    {
        var vm = CreateVm();
        await vm.OpenCommand.ExecuteAsync(null);

        await vm.OpenCommand.ExecuteAsync(null);

        vm.IsOpen.Should().BeFalse();
    }

    [Fact]
    public async Task MovingTheFirstDay_DragsTheLastDayAlong_UntilTheUserPicksIt()
    {
        var vm = CreateVm();
        await vm.OpenCommand.ExecuteAsync(null);

        vm.Start = DateTime.Today.AddDays(-10);
        vm.End.Should().Be(DateTime.Today.AddDays(-6), "five days from the profile, both ends counted");
        vm.Days.Should().Be(5);

        vm.End = DateTime.Today.AddDays(-8);
        vm.Start = DateTime.Today.AddDays(-9);

        vm.End.Should().Be(DateTime.Today.AddDays(-8), "the user chose the last day; it stays put");
        vm.Days.Should().Be(2);
    }

    /// <summary>
    /// The last-day field is a date picker whose minimum is the first day; like the real one, the stand-in
    /// here moves a date that is before its minimum up to it, and keeps what it then shows.
    /// </summary>
    [Theory]
    [InlineData(-25)]
    [InlineData(-3)]
    public async Task MovingTheFirstDay_LeavesTheLastDayFieldShowingTheLastDay(int firstDayFromToday)
    {
        var vm = CreateVm();
        await vm.OpenCommand.ExecuteAsync(null);
        vm.Start = DateTime.Today.AddDays(-10);
        var minimum = vm.Start;
        var shown = vm.End;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.Start))
            {
                minimum = vm.Start;
                if (shown < minimum) shown = minimum;
            }

            if (e.PropertyName == nameof(vm.End)) shown = vm.End < minimum ? minimum : vm.End;
        };

        vm.Start = DateTime.Today.AddDays(firstDayFromToday);

        shown.Should().Be(vm.End, "the field must show the day that will be saved");
        vm.Days.Should().BeInRange(1, 5);
    }

    [Fact]
    public async Task AFirstDayAfterTheChosenLastDay_PullsTheLastDayForward()
    {
        var vm = CreateVm();
        await vm.OpenCommand.ExecuteAsync(null);
        vm.Start = DateTime.Today.AddDays(-10);
        vm.End = DateTime.Today.AddDays(-9);

        vm.Start = DateTime.Today.AddDays(-3);

        vm.End.Should().BeOnOrAfter(vm.Start);
        vm.End.Should().Be(DateTime.Today, "re-defaulted from the new first day, capped at today");
    }

    [Fact]
    public async Task Save_RecordsTheChosenRange_BroadcastsAndCloses()
    {
        var vm = CreateVm();
        await vm.OpenCommand.ExecuteAsync(null);
        vm.Start = DateTime.Today.AddDays(-6);
        vm.End = DateTime.Today.AddDays(-4);

        await vm.SaveCommand.ExecuteAsync(null);

        _cycleLogService.Verify(s => s.AddEpisodeAsync(DateTime.Today.AddDays(-6), 3), Times.Once);
        vm.IsOpen.Should().BeFalse();
    }

    [Fact]
    public async Task Save_RefusesARunLongerThanAPeriod()
    {
        var vm = CreateVm();
        await vm.OpenCommand.ExecuteAsync(null);
        vm.Start = DateTime.Today.AddDays(-30);
        vm.End = DateTime.Today.AddDays(-30 + CycleRecordViewModel.MaxPeriodDays);

        vm.CanSave.Should().BeFalse();
        await vm.SaveCommand.ExecuteAsync(null);

        _cycleLogService.Verify(s => s.AddEpisodeAsync(It.IsAny<DateTime>(), It.IsAny<int>()), Times.Never);
        vm.IsOpen.Should().BeTrue("nothing was saved, so the bubble stays for a correction");
    }

    [Fact]
    public async Task Open_NamesTheLastRecordedPeriod()
    {
        var start = DateTime.Today.AddDays(-20);
        MarkedDates(Enumerable.Range(0, 4).Select(i => start.AddDays(i)).ToArray());
        var vm = CreateVm();

        await vm.OpenCommand.ExecuteAsync(null);

        vm.HasLastRecorded.Should().BeTrue();
        vm.LastRecordedText.Should().Contain(CycleViewModel.FormatRange(start, start.AddDays(3)));
    }

    [Fact]
    public async Task Open_WithNothingRecorded_ShowsNoLastPeriod()
    {
        var vm = CreateVm();

        await vm.OpenCommand.ExecuteAsync(null);

        vm.HasLastRecorded.Should().BeFalse();
        vm.LastRecordedText.Should().BeEmpty();
    }

    [Fact]
    public async Task Close_RecordsNothing()
    {
        var vm = CreateVm();
        await vm.OpenCommand.ExecuteAsync(null);

        vm.CloseCommand.Execute(null);

        vm.IsOpen.Should().BeFalse();
        _cycleLogService.Verify(s => s.AddEpisodeAsync(It.IsAny<DateTime>(), It.IsAny<int>()), Times.Never);
    }

    [Fact]
    public void FormatRange_NamesOneDayOnce()
    {
        var day = new DateTime(2026, 10, 3);

        CycleViewModel.FormatRange(day, day).Should().Be(day.ToString("d MMM yyyy", System.Globalization.CultureInfo.CurrentCulture));
        CycleViewModel.FormatRange(day, day.AddDays(4)).Should().Contain("–");
    }

    // --- Pause (spec 24, A2) ---

    private UserProfile PausedProfile(int sinceDaysAgo)
    {
        var profile = new UserProfile
        {
            Gender = GenderType.Female,
            IsMenstrualTrackingEnabled = true,
            PeriodLength = 5,
            CyclePausedSince = DateTime.Today.AddDays(-sinceDaysAgo)
        };
        _profileService.Setup(s => s.GetUserProfileAsync()).ReturnsAsync(profile);
        _profileService.Setup(s => s.SaveUserProfileAsync(It.IsAny<UserProfile>())).Returns(Task.CompletedTask);
        return profile;
    }

    [Fact]
    public async Task Save_OfANewPeriodOnTheDayOfThePause_EndsThePauseToo()
    {
        // Switched the pause on, and the period came the same day.
        var profile = PausedProfile(sinceDaysAgo: 0);
        MarkedDates(DateTime.Today.AddDays(-40));
        var vm = CreateVm();
        await vm.OpenCommand.ExecuteAsync(null);
        _cycleLogService.Setup(s => s.AddEpisodeAsync(It.IsAny<DateTime>(), It.IsAny<int>()))
            .Returns(Task.CompletedTask)
            .Callback(() => MarkedDates(DateTime.Today.AddDays(-40), DateTime.Today));

        await vm.SaveCommand.ExecuteAsync(null);

        profile.IsCyclePaused.Should().BeFalse();
        _profileService.Verify(s => s.SaveUserProfileAsync(profile), Times.Once);
    }

    [Fact]
    public async Task Save_OfAPeriodFromBeforeThePause_LeavesThePause()
    {
        // History being filled in: a period of two months ago, recorded while on pause.
        var profile = PausedProfile(sinceDaysAgo: 10);
        var vm = CreateVm();
        await vm.OpenCommand.ExecuteAsync(null);
        vm.Start = DateTime.Today.AddDays(-60);
        _cycleLogService.Setup(s => s.AddEpisodeAsync(It.IsAny<DateTime>(), It.IsAny<int>()))
            .Returns(Task.CompletedTask)
            .Callback(() => MarkedDates(Enumerable.Range(0, 5).Select(i => DateTime.Today.AddDays(-60 + i)).ToArray()));

        await vm.SaveCommand.ExecuteAsync(null);

        profile.IsCyclePaused.Should().BeTrue();
        _profileService.Verify(s => s.SaveUserProfileAsync(It.IsAny<UserProfile>()), Times.Never);
    }

    [Fact]
    public async Task Save_OfAPeriodThatBeganAfterThePause_EndsThePause_BeforeTheScreensRepaint()
    {
        var profile = PausedProfile(sinceDaysAgo: 90);
        MarkedDates(DateTime.Today.AddDays(-120));
        var vm = CreateVm();
        await vm.OpenCommand.ExecuteAsync(null);
        vm.Start = DateTime.Today.AddDays(-1);
        vm.End = DateTime.Today;

        // What the log holds once the two days are written: an old period and the new one.
        _cycleLogService.Setup(s => s.AddEpisodeAsync(It.IsAny<DateTime>(), It.IsAny<int>()))
            .Returns(Task.CompletedTask)
            .Callback(() => MarkedDates(DateTime.Today.AddDays(-120), DateTime.Today.AddDays(-1), DateTime.Today));

        var recipient = new object();
        DateTime? pausedWhenTold = DateTime.MinValue;
        WeakReferenceMessenger.Default.Register<CycleLogChangedMessage>(
            recipient, (_, _) => pausedWhenTold = profile.CyclePausedSince);
        try
        {
            await vm.SaveCommand.ExecuteAsync(null);
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(recipient);
        }

        profile.IsCyclePaused.Should().BeFalse();
        _profileService.Verify(s => s.SaveUserProfileAsync(profile), Times.Once);
        pausedWhenTold.Should().BeNull("the day screen and the calendar read the profile when they hear of the change");
    }

    [Fact]
    public async Task Save_OfMoreDaysOfThePeriodShePausedIn_LeavesThePause()
    {
        // Paused two days ago, on the second day of a period; today she adds its fourth day.
        var profile = PausedProfile(sinceDaysAgo: 2);
        MarkedDates(DateTime.Today.AddDays(-3), DateTime.Today.AddDays(-2), DateTime.Today.AddDays(-1));
        var vm = CreateVm();
        await vm.OpenCommand.ExecuteAsync(null);
        _cycleLogService.Setup(s => s.AddEpisodeAsync(It.IsAny<DateTime>(), It.IsAny<int>()))
            .Returns(Task.CompletedTask)
            .Callback(() => MarkedDates(
                DateTime.Today.AddDays(-3), DateTime.Today.AddDays(-2), DateTime.Today.AddDays(-1), DateTime.Today));

        await vm.SaveCommand.ExecuteAsync(null);

        profile.IsCyclePaused.Should().BeTrue();
        _profileService.Verify(s => s.SaveUserProfileAsync(It.IsAny<UserProfile>()), Times.Never);
    }

    [Fact]
    public async Task Save_WithoutAPause_DoesNotWriteTheProfile()
    {
        var vm = CreateVm();
        await vm.OpenCommand.ExecuteAsync(null);

        await vm.SaveCommand.ExecuteAsync(null);

        _profileService.Verify(s => s.SaveUserProfileAsync(It.IsAny<UserProfile>()), Times.Never);
    }
}
