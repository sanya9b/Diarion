using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.ViewModels;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

public class CycleStatusViewModelTests
{
    private readonly Mock<ICycleLogService> _cycleLog = new();
    private readonly Mock<IProfileService> _profiles = new();

    private static UserProfile TrackingProfile() => new()
    {
        Gender = GenderType.Female,
        IsMenstrualTrackingEnabled = true,
        BirthDate = new DateTime(1990, 1, 1),
        CycleLength = 28
    };

    private CycleStatusViewModel CreateViewModel(UserProfile profile, params int[] periodDaysAgo)
    {
        _profiles.Setup(s => s.GetUserProfileAsync()).ReturnsAsync(profile);

        var days = new List<DateTime>();
        foreach (var ago in periodDaysAgo) days.Add(DateTime.Today.AddDays(-ago));
        _cycleLog.Setup(s => s.GetMarkedDatesAsync()).ReturnsAsync(days);

        return new CycleStatusViewModel(_cycleLog.Object, _profiles.Object);
    }

    [Fact]
    public async Task UpdateForDateAsync_OnTodayWithAPeriodDueInThreeDays_SaysSo()
    {
        var viewModel = CreateViewModel(TrackingProfile(), periodDaysAgo: 25);

        await viewModel.UpdateForDateAsync(DateTime.Today);

        viewModel.CycleDay.Should().Be("26");
        viewModel.Outlook.Should().Be(string.Format(CultureInfo.CurrentCulture, AppResources.CycleOutlookInDaysFormat, 3));
    }

    [Fact]
    public async Task UpdateForDateAsync_OnTheExpectedDay_SaysToday()
    {
        var viewModel = CreateViewModel(TrackingProfile(), periodDaysAgo: 28);

        await viewModel.UpdateForDateAsync(DateTime.Today);

        viewModel.Outlook.Should().Be(AppResources.CycleOutlookToday);
    }

    [Fact]
    public async Task UpdateForDateAsync_OneDayLate_SaysYesterdayRatherThanOneDays()
    {
        var viewModel = CreateViewModel(TrackingProfile(), periodDaysAgo: 29);

        await viewModel.UpdateForDateAsync(DateTime.Today);

        viewModel.Outlook.Should().Be(AppResources.CycleOutlookYesterday);
    }

    [Fact]
    public async Task UpdateForDateAsync_SeveralDaysLate_CountsThem()
    {
        var viewModel = CreateViewModel(TrackingProfile(), periodDaysAgo: 33);

        await viewModel.UpdateForDateAsync(DateTime.Today);

        viewModel.Outlook.Should().Be(string.Format(CultureInfo.CurrentCulture, AppResources.CycleOutlookLateFormat, 5));
    }

    [Fact]
    public async Task UpdateForDateAsync_MidCycle_SaysNothing()
    {
        var viewModel = CreateViewModel(TrackingProfile(), periodDaysAgo: 10);

        await viewModel.UpdateForDateAsync(DateTime.Today);

        viewModel.CycleDay.Should().Be("11");
        viewModel.Outlook.Should().BeEmpty();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public async Task UpdateForDateAsync_OnAnotherDay_KeepsTheDayNumberAndSaysNothing(int offsetFromToday)
    {
        // The line is about now; shown on yesterday's or tomorrow's screen it would read as that day's news.
        var viewModel = CreateViewModel(TrackingProfile(), periodDaysAgo: 25);

        await viewModel.UpdateForDateAsync(DateTime.Today.AddDays(offsetFromToday));

        viewModel.CycleDay.Should().Be((26 + offsetFromToday).ToString(CultureInfo.CurrentCulture));
        viewModel.Outlook.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateForDateAsync_OnADayBeforeTheLastPeriod_CountsFromThePeriodThatBeganItsCycle()
    {
        // Periods 40 and 10 days ago. Twenty days ago was day 21 of the cycle the older one began.
        var viewModel = CreateViewModel(TrackingProfile(), 40, 10);

        await viewModel.UpdateForDateAsync(DateTime.Today.AddDays(-20));

        viewModel.CycleDay.Should().Be("21");
    }

    [Fact]
    public async Task UpdateForDateAsync_OnADayBeforeAnythingWasRecorded_HasNoDayNumber()
    {
        var viewModel = CreateViewModel(TrackingProfile(), periodDaysAgo: 10);

        await viewModel.UpdateForDateAsync(DateTime.Today.AddDays(-30));

        viewModel.CycleDay.Should().BeEmpty("a zero is not a day of any cycle");
    }

    [Fact]
    public async Task UpdateForDateAsync_AfterTrackingIsSwitchedOff_TakesTheLineAway()
    {
        var profile = TrackingProfile();
        var viewModel = CreateViewModel(profile, periodDaysAgo: 25);
        await viewModel.UpdateForDateAsync(DateTime.Today);
        viewModel.Outlook.Should().NotBeEmpty();

        profile.IsMenstrualTrackingEnabled = false;
        await viewModel.UpdateForDateAsync(DateTime.Today);

        viewModel.IsVisible.Should().BeFalse();
        viewModel.Outlook.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateForDateAsync_WithNothingRecorded_SaysNothing()
    {
        var viewModel = CreateViewModel(TrackingProfile());

        await viewModel.UpdateForDateAsync(DateTime.Today);

        viewModel.IsVisible.Should().BeTrue();
        viewModel.Outlook.Should().BeEmpty();
    }

    // --- Pause (spec 24, A2) ---

    [Fact]
    public async Task UpdateForDateAsync_OnPause_KeepsTheBlockAndSaysNeitherTheDayNorTheForecast()
    {
        // Three days before the expected day: without the pause the block says "in ~3 days" and "26".
        var profile = TrackingProfile();
        profile.CyclePausedSince = DateTime.Today.AddDays(-2);
        var viewModel = CreateViewModel(profile, periodDaysAgo: 25);

        await viewModel.UpdateForDateAsync(DateTime.Today);

        viewModel.IsVisible.Should().BeTrue("the drop button stays: a period or a symptom can still be recorded");
        viewModel.CycleDay.Should().BeEmpty();
        viewModel.Outlook.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateForDateAsync_OnPause_ADayBeforeThePauseKeepsItsDayNumber()
    {
        var profile = TrackingProfile();
        profile.CyclePausedSince = DateTime.Today.AddDays(-2);
        var viewModel = CreateViewModel(profile, periodDaysAgo: 25);

        await viewModel.UpdateForDateAsync(DateTime.Today.AddDays(-3));

        viewModel.CycleDay.Should().Be("23");
    }

    [Fact]
    public async Task UpdateForDateAsync_LateForMoreThanTwoWeeks_StopsCounting()
    {
        var viewModel = CreateViewModel(TrackingProfile(), periodDaysAgo: 60);

        await viewModel.UpdateForDateAsync(DateTime.Today);

        viewModel.CycleDay.Should().Be("61", "the cycle day never wraps");
        viewModel.Outlook.Should().BeEmpty();
    }
}
