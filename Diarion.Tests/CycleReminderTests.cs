using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Models;
using Diarion.Resources.Localization;
using Diarion.Services;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// When the reminder of the next period falls (spec 24, A3). Today is the 1st of July 2026, the cycle
/// in the profile is 28 days, and one five-day period is on record.
/// </summary>
public class CycleReminderPlannerTests
{
    private static readonly DateTime Today = new(2026, 7, 1);
    private static readonly DateTime Noon = Today.AddHours(12);

    private static UserProfile Asking(int daysBefore = UserProfile.DefaultCycleReminderDaysBefore) => new()
    {
        Gender = GenderType.Female,
        BirthDate = new DateTime(1995, 3, 14),
        IsMenstrualTrackingEnabled = true,
        IsCycleReminderEnabled = true,
        CycleReminderDaysBefore = daysBefore,
        CycleLength = 28,
        PeriodLength = 5
    };

    /// <summary>The forecast today sees when the last period started that many days ago.</summary>
    private static CycleForecast ForecastWithLastPeriod(int startedDaysAgo, UserProfile profile)
    {
        var days = Enumerable.Range(0, 5).Select(i => Today.AddDays(-startedDaysAgo + i)).Where(day => day <= Today);
        return CycleForecastCalculator.Describe(CycleForecastCalculator.BuildHistory(days.ToList()), profile, Today, Today);
    }

    [Fact]
    public void For_FallsAtNine_TwoDaysBeforeTheExpectedDay()
    {
        // Started 20 days ago: expected in 8 days, on the 9th.
        var profile = Asking();

        var plan = CycleReminderPlanner.For(profile, ForecastWithLastPeriod(20, profile), Noon);

        plan.Should().Be(new CycleReminderPlan(new DateTime(2026, 7, 7, 9, 0, 0), 2));
    }

    [Theory]
    [InlineData(1, 8)]
    [InlineData(3, 6)]
    [InlineData(7, 2)]
    public void For_FollowsTheChosenNumberOfDays(int daysBefore, int expectedDayOfJuly)
    {
        var profile = Asking(daysBefore);

        var plan = CycleReminderPlanner.For(profile, ForecastWithLastPeriod(20, profile), Noon);

        plan.Should().Be(new CycleReminderPlan(new DateTime(2026, 7, expectedDayOfJuly, 9, 0, 0), daysBefore));
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(-3, 2)]
    [InlineData(30, 7)]
    public void For_ANumberOfDaysOutOfRange_IsReadAsOneTheScreenOffers(int stored, int read)
    {
        var profile = Asking(stored);

        var plan = CycleReminderPlanner.For(profile, ForecastWithLastPeriod(20, profile), Noon);

        plan!.Value.DaysBefore.Should().Be(read);
        plan.Value.Moment.Should().Be(new DateTime(2026, 7, 9 - read, 9, 0, 0));
    }

    [Fact]
    public void For_OnTheMorningItself_BeforeNine_IsStillAhead()
    {
        // Started 26 days ago: expected in 2 days, so the reminder is this morning.
        var profile = Asking();

        var plan = CycleReminderPlanner.For(profile, ForecastWithLastPeriod(26, profile), Today.AddHours(8).AddMinutes(59));

        plan.Should().Be(new CycleReminderPlan(Today.AddHours(9), 2));
    }

    [Theory]
    [InlineData(9, 0)]
    [InlineData(21, 30)]
    public void For_OnceItsMomentHasCome_IsNotPlacedAgain(int hour, int minute)
    {
        // The same morning at nine and after: opening the app must not bring the reminder a second time.
        var profile = Asking();

        CycleReminderPlanner.For(profile, ForecastWithLastPeriod(26, profile), Today.AddHours(hour).AddMinutes(minute))
            .Should().BeNull();
    }

    [Theory]
    [InlineData(27)] // expected tomorrow: two days before was yesterday
    [InlineData(28)] // expected today
    [InlineData(33)] // five days late
    public void For_WhenTheDayIsNearerThanTheReminder_OrGone_PlacesNothing(int startedDaysAgo)
    {
        var profile = Asking();

        CycleReminderPlanner.For(profile, ForecastWithLastPeriod(startedDaysAgo, profile), Noon).Should().BeNull();
    }

    [Fact]
    public void For_WithTheReminderOff_PlacesNothing()
    {
        var profile = Asking();
        profile.IsCycleReminderEnabled = false;

        CycleReminderPlanner.For(profile, ForecastWithLastPeriod(20, profile), Noon).Should().BeNull();
    }

    [Fact]
    public void For_WithTheCalendarOff_PlacesNothing_EvenIfTheReminderSwitchStayedOn()
    {
        var profile = Asking();
        profile.IsMenstrualTrackingEnabled = false;

        CycleReminderPlanner.For(profile, ForecastWithLastPeriod(20, profile), Noon).Should().BeNull();
    }

    [Fact]
    public void For_WhenTheCalendarIsNotOfferedAtAll_PlacesNothing()
    {
        // The gender was changed after the reminder was switched on: the card is gone, and so is the reminder.
        var profile = Asking();
        profile.Gender = GenderType.Male;

        CycleReminderPlanner.For(profile, ForecastWithLastPeriod(20, profile), Noon).Should().BeNull();
    }

    [Fact]
    public void For_OnPause_PlacesNothing()
    {
        var profile = Asking();
        profile.CyclePausedSince = Today.AddDays(-3);

        CycleReminderPlanner.For(profile, ForecastWithLastPeriod(20, profile), Noon).Should().BeNull();
    }

    [Fact]
    public void For_WithNothingRecorded_PlacesNothing()
    {
        var profile = Asking();
        var forecast = CycleForecastCalculator.Describe(CycleHistory.Empty, profile, Today, Today);

        CycleReminderPlanner.For(profile, forecast, Noon).Should().BeNull();
    }

    [Fact]
    public void For_WithNoProfileOrNoForecast_PlacesNothing()
    {
        var profile = Asking();

        CycleReminderPlanner.For(null, ForecastWithLastPeriod(20, profile), Noon).Should().BeNull();
        CycleReminderPlanner.For(profile, null, Noon).Should().BeNull();
    }

    [Fact]
    public void ANewProfile_HasTheReminderOff_AndTwoDaysChosen()
    {
        var profile = new UserProfile();

        profile.IsCycleReminderEnabled.Should().BeFalse("every profile written before the field existed reads the same");
        profile.CycleReminderDaysBefore.Should().Be(2);
        profile.GetNormalizedCycleReminderDaysBefore().Should().Be(2);
    }
}

/// <summary>
/// The service that keeps the reminder in step with the records and the settings (spec 24, A3). The
/// clock stands at noon UTC on the 1st of July 2026, which is the 1st of July in every time zone a
/// test machine is likely to be in.
/// </summary>
public class CycleReminderServiceTests : IDisposable
{
    private static readonly DateTime Today = new(2026, 7, 1);

    private readonly CultureInfo? _previousCulture = AppResources.Culture;
    private readonly Mock<ICycleLogService> _cycleLog = new();
    private readonly Mock<IProfileService> _profiles = new();
    private readonly Mock<INotificationService> _notifications = new();
    private readonly FakeTimeProvider _clock = new(new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc));

    private readonly UserProfile _profile = new()
    {
        Gender = GenderType.Female,
        BirthDate = new DateTime(1995, 3, 14),
        IsMenstrualTrackingEnabled = true,
        IsCycleReminderEnabled = true,
        CycleLength = 28,
        PeriodLength = 5
    };

    private List<DateTime> _recorded = PeriodStarted(daysAgo: 20);

    public CycleReminderServiceTests()
    {
        AppResources.Culture = new CultureInfo("uk");
        _profiles.Setup(p => p.GetUserProfileAsync()).ReturnsAsync(() => _profile);
        _cycleLog.Setup(c => c.GetMarkedDatesAsync()).ReturnsAsync(() => _recorded);
    }

    public void Dispose() => AppResources.Culture = _previousCulture;

    private static List<DateTime> PeriodStarted(int daysAgo) =>
        Enumerable.Range(0, 5).Select(i => Today.AddDays(-daysAgo + i)).Where(day => day <= Today).ToList();

    private CycleReminderService Service() => new(_cycleLog.Object, _profiles.Object, _notifications.Object, _clock);

    [Fact]
    public async Task Refresh_PlacesTheReminder_AtNine_TwoDaysBeforeTheExpectedDay()
    {
        using var service = Service();

        await service.RefreshAsync();

        _notifications.Verify(
            n => n.ScheduleCycleReminder("Нагадування з календаря", "Очікується через 2 дн.", new DateTime(2026, 7, 7, 9, 0, 0)),
            Times.Once);
        _notifications.Verify(n => n.CancelCycleReminder(), Times.Never);
    }

    [Fact]
    public async Task Refresh_ADayBefore_SaysTomorrow()
    {
        _profile.CycleReminderDaysBefore = 1;
        using var service = Service();

        await service.RefreshAsync();

        _notifications.Verify(
            n => n.ScheduleCycleReminder("Нагадування з календаря", "Очікується завтра.", new DateTime(2026, 7, 8, 9, 0, 0)),
            Times.Once);
    }

    [Fact]
    public async Task Refresh_WithTheReminderOff_TakesItAway_WithoutReadingTheRecords()
    {
        _profile.IsCycleReminderEnabled = false;
        using var service = Service();

        await service.RefreshAsync();

        _notifications.Verify(n => n.CancelCycleReminder(), Times.Once);
        _notifications.Verify(n => n.ScheduleCycleReminder(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTime>()), Times.Never);
        _cycleLog.Verify(c => c.GetMarkedDatesAsync(), Times.Never);
    }

    [Fact]
    public async Task Refresh_OnPause_TakesItAway()
    {
        _profile.CyclePausedSince = Today.AddDays(-3);
        using var service = Service();

        await service.RefreshAsync();

        _notifications.Verify(n => n.CancelCycleReminder(), Times.Once);
        _notifications.Verify(n => n.ScheduleCycleReminder(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTime>()), Times.Never);
    }

    [Fact]
    public async Task Refresh_WithNothingRecorded_TakesItAway()
    {
        _recorded = [];
        using var service = Service();

        await service.RefreshAsync();

        _notifications.Verify(n => n.CancelCycleReminder(), Times.Once);
        _notifications.Verify(n => n.ScheduleCycleReminder(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTime>()), Times.Never);
    }

    [Fact]
    public async Task Refresh_WhenThePeriodIsLate_TakesItAway()
    {
        _recorded = PeriodStarted(daysAgo: 33);
        using var service = Service();

        await service.RefreshAsync();

        _notifications.Verify(n => n.CancelCycleReminder(), Times.Once);
        _notifications.Verify(n => n.ScheduleCycleReminder(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTime>()), Times.Never);
    }

    [Fact]
    public async Task Refresh_WhenTheDiaryCannotBeRead_DoesNotThrow_AndPlacesNothing()
    {
        _profiles.Setup(p => p.GetUserProfileAsync()).ThrowsAsync(new InvalidOperationException("db closed"));
        using var service = Service();

        await service.Invoking(s => s.RefreshAsync()).Should().NotThrowAsync();

        _notifications.Verify(n => n.ScheduleCycleReminder(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTime>()), Times.Never);
    }

    [Fact]
    public async Task AfterStart_APeriodRecorded_MovesTheReminderToTheNextOne()
    {
        using var service = Service();
        service.Start();
        await WaitUntil(() => Placed().Count == 1);

        // The expected period came today: the next one is 28 days on, the reminder two days before it.
        _recorded = [.. _recorded, Today];
        WeakReferenceMessenger.Default.Send(new CycleLogChangedMessage(Today));

        await WaitUntil(() => Placed().Count == 2);
        Placed()[1].Should().Be(new DateTime(2026, 7, 27, 9, 0, 0));
    }

    [Fact]
    public async Task OnceDisposed_ItNoLongerFollowsTheRecords()
    {
        var service = Service();
        service.Start();
        await WaitUntil(() => Placed().Count == 1);
        service.Dispose();
        var readsBefore = _profiles.Invocations.Count;

        WeakReferenceMessenger.Default.Send(new CycleLogChangedMessage(Today));
        await Task.Delay(100);

        _profiles.Invocations.Count.Should().Be(readsBefore);
    }

    [Theory]
    [InlineData("uk")]
    [InlineData("en")]
    public void WhatTheLockScreenShows_NamesNeitherAPeriodNorACycle(string culture)
    {
        // The note under the switch promises this (D13); a later edit of the texts must not break the promise.
        AppResources.Culture = new CultureInfo(culture);
        var shown = new[]
        {
            AppResources.CycleReminderTitle,
            CycleReminderService.TextFor(1),
            CycleReminderService.TextFor(2),
            CycleReminderService.TextFor(7)
        };

        foreach (var text in shown)
        {
            text.Should().NotBeNullOrWhiteSpace();
            foreach (var word in new[] { "місячн", "цикл", "менстр", "period", "cycle", "menstr" })
            {
                text.Should().NotContainEquivalentOf(word);
            }
        }
    }

    [Fact]
    public void TheText_CarriesTheNumberOfDays()
    {
        CycleReminderService.TextFor(5).Should().Be("Очікується через 5 дн.");
    }

    private List<DateTime> Placed() => _notifications.Invocations
        .Where(i => i.Method.Name == nameof(INotificationService.ScheduleCycleReminder))
        .Select(i => (DateTime)i.Arguments[2])
        .ToList();

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 150 && !condition(); i++) await Task.Delay(20);
        condition().Should().BeTrue();
    }
}
