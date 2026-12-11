using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Resources.Localization;
using Diarion.Services.Health;
using Diarion.ViewModels;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// What Apple Health measured for the day, on the day screen (spec 23, D16 and D17): the night's
/// beginning, end and hours for the sleep block, the steps as a plain number for the health block,
/// only for a metric that is switched on; a past day from the database, today's steps from Health
/// itself.
/// </summary>
public class HealthDayViewModelTests : IDisposable
{
    /// <summary>Thursday morning, ten o'clock in Kyiv.</summary>
    private static readonly DateTime Today = new(2026, 12, 10);

    private readonly CultureInfo? _cultureBefore = AppResources.Culture;
    private readonly Mock<IHealthSyncService> _health = new();
    private readonly Mock<IHealthDayStore> _days = new();
    private readonly Dictionary<DateTime, HealthDay> _rows = new();
    private readonly Dictionary<HealthMetric, bool> _enabled = new()
    {
        [HealthMetric.Sleep] = true,
        [HealthMetric.Steps] = true,
    };

    private int? _stepsToday;

    public HealthDayViewModelTests()
    {
        AppResources.Culture = new CultureInfo("en");

        _health.SetupGet(h => h.IsAvailable).Returns(true);
        _health.Setup(h => h.IsEnabled(It.IsAny<HealthMetric>())).Returns((HealthMetric m) => _enabled[m]);
        _health.Setup(h => h.GetStepsTodayAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _stepsToday);
        _days.Setup(d => d.GetRangeAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>()))
             .ReturnsAsync((DateTime first, DateTime last) => RowsOf(first, last));
    }

    public void Dispose() => AppResources.Culture = _cultureBefore;

    private IReadOnlyList<HealthDay> RowsOf(DateTime first, DateTime last) =>
        _rows.Where(row => row.Key >= first && row.Key <= last).OrderBy(row => row.Key).Select(row => row.Value).ToList();

    private HealthDayViewModel Create()
    {
        // A test has no screen thread: what Health announces is read where it is announced.
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            return new HealthDayViewModel(
                _health.Object, _days.Object, new MeasuredSleep(_health.Object, _days.Object), new HealthTestClock(Today.AddHours(10)));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    /// <summary>A row with a night from 23:15 to 06:50 unless told otherwise; the times in minutes from midnight.</summary>
    private void Row(DateTime day, double? sleepHours = null, int? steps = null, int? from = 23 * 60 + 15, int? to = 6 * 60 + 50) =>
        _rows[day] = new HealthDay
        {
            Id = HealthDay.KeyOf(day),
            SleepHours = sleepHours,
            SleepStartMinute = sleepHours is null ? null : from,
            SleepEndMinute = sleepHours is null ? null : to,
            Steps = steps,
        };

    [Fact]
    public async Task APastDay_ShowsTheNightAndTheSteps_FromTheDatabase()
    {
        Row(Today.AddDays(-2), sleepHours: 7.42, steps: 8432);
        var day = Create();

        await day.LoadAsync(Today.AddDays(-2));

        day.Day.Should().Be(Today.AddDays(-2));
        day.SleepStart.Should().Be(new TimeSpan(23, 15, 0));
        day.SleepEnd.Should().Be(new TimeSpan(6, 50, 0));
        day.SleepHours.Should().Be(7.42);
        day.Steps.Should().Be("8,432", "a plain number: the owner asked for no \"Apple Health\" beside it");
        day.HasSteps.Should().BeTrue();
        _health.Verify(h => h.GetStepsTodayAsync(It.IsAny<CancellationToken>()), Times.Never,
            "a day that is over is read from the database");
    }

    [Fact]
    public async Task Today_ShowsLastNight_AndTheStepsWalkedSoFar_AskedOfHealthNow()
    {
        Row(Today, sleepHours: 6.5, from: 30, to: 7 * 60 + 5);
        _stepsToday = 3210;
        var day = Create();

        await day.LoadAsync(Today.AddHours(9));

        day.SleepStart.Should().Be(new TimeSpan(0, 30, 0));
        day.SleepEnd.Should().Be(new TimeSpan(7, 5, 0));
        day.Steps.Should().Be("3,210");
    }

    [Fact]
    public async Task TheNight_HasTheStarsItsScoreGives_AndNoneWithoutItsTimes()
    {
        // 7.42 hours asleep between 23:15 and 06:50, and no earlier bedtimes to say "usually":
        // ninety points, four stars (spec 23, D19).
        Row(Today.AddDays(-2), sleepHours: 7.42);
        Row(Today.AddDays(-4), sleepHours: 7.5, from: null, to: null);
        var day = Create();

        await day.LoadAsync(Today.AddDays(-2));
        day.SleepQuality.Should().Be(4);

        await day.LoadAsync(Today.AddDays(-4));
        day.SleepQuality.Should().Be(0, "a night kept without its times has no score");

        _enabled[HealthMetric.Sleep] = false;
        await day.LoadAsync(Today.AddDays(-2));
        day.SleepQuality.Should().Be(0);
    }

    [Fact]
    public async Task ANightKeptWithoutItsTimes_GivesItsHoursAlone()
    {
        // A row a build before the times wrote, until Health is read again.
        Row(Today.AddDays(-2), sleepHours: 7.5, from: null, to: null);
        var day = Create();

        await day.LoadAsync(Today.AddDays(-2));

        day.SleepHours.Should().Be(7.5);
        day.SleepStart.Should().BeNull();
        day.SleepEnd.Should().BeNull();
    }

    [Fact]
    public async Task ADayHealthHasNothingFor_ShowsNothing()
    {
        var day = Create();

        await day.LoadAsync(Today.AddDays(-1));

        day.SleepStart.Should().BeNull();
        day.SleepEnd.Should().BeNull();
        day.SleepHours.Should().BeNull();
        day.Steps.Should().BeEmpty();
        day.HasSteps.Should().BeFalse();
    }

    [Fact]
    public async Task EveryRead_IsAnnounced_WithTheDayItIsOf()
    {
        Row(Today.AddDays(-2), sleepHours: 7, steps: 5000);
        var day = Create();
        var announced = new List<(DateTime? Day, TimeSpan? Start)>();
        day.Loaded += (_, _) => announced.Add((day.Day, day.SleepStart));

        await day.LoadAsync(Today.AddDays(-2));
        await day.LoadAsync(Today.AddDays(-3));

        announced.Should().Equal(
            (Today.AddDays(-2), new TimeSpan(23, 15, 0)),
            (Today.AddDays(-3), (TimeSpan?)null));
    }

    [Fact]
    public async Task AMetricThatIsSwitchedOff_IsNotShown_EvenWhenARowHasIt()
    {
        // Rows that came with a copy, on a phone where the person has not switched the metric on.
        Row(Today.AddDays(-1), sleepHours: 8, steps: 9000);
        _enabled[HealthMetric.Sleep] = false;
        var day = Create();

        await day.LoadAsync(Today.AddDays(-1));

        day.SleepHours.Should().BeNull();
        day.SleepStart.Should().BeNull();
        day.Steps.Should().Be("9,000");
    }

    [Fact]
    public async Task WithBothSwitchesOff_NothingIsRead()
    {
        _enabled[HealthMetric.Sleep] = false;
        _enabled[HealthMetric.Steps] = false;
        var day = Create();

        await day.LoadAsync(Today);

        day.SleepHours.Should().BeNull();
        day.Steps.Should().BeEmpty();
        _days.Verify(d => d.GetRangeAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>()), Times.Never);
        _health.Verify(h => h.GetStepsTodayAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GoingToAnotherDay_ReplacesWhatWasShown()
    {
        Row(Today.AddDays(-2), sleepHours: 7, steps: 5000);
        var day = Create();
        await day.LoadAsync(Today.AddDays(-2));

        await day.LoadAsync(Today.AddDays(-3));

        day.SleepStart.Should().BeNull("the other day has nothing");
        day.SleepHours.Should().BeNull();
        day.Steps.Should().BeEmpty();
    }

    [Fact]
    public async Task WhenHealthSaysItChanged_TheDayOnScreenIsReadAgain()
    {
        var day = Create();
        await day.LoadAsync(Today.AddDays(-1));
        day.Steps.Should().BeEmpty();

        // The first reading after the switch went on has just ended.
        Row(Today.AddDays(-1), sleepHours: 7.5, steps: 10250);
        _health.Raise(h => h.Changed += null, EventArgs.Empty);

        day.SleepHours.Should().Be(7.5);
        day.SleepEnd.Should().Be(new TimeSpan(6, 50, 0));
        day.Steps.Should().Be("10,250");
    }

    [Fact]
    public void BeforeAnyDayIsShown_AChangeInHealthReadsNothing()
    {
        Create();

        _health.Raise(h => h.Changed += null, EventArgs.Empty);

        _days.Verify(d => d.GetRangeAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>()), Times.Never);
    }

    [Fact]
    public async Task HealthThatFails_LeavesTheDayWithoutItsNumbers_AndThrowsNothing()
    {
        Row(Today, sleepHours: 7);
        _health.Setup(h => h.GetStepsTodayAsync(It.IsAny<CancellationToken>()))
               .ThrowsAsync(new InvalidOperationException("Health is locked"));
        var day = Create();

        var load = () => day.LoadAsync(Today);

        await load.Should().NotThrowAsync();
        day.Steps.Should().BeEmpty();
        day.SleepHours.Should().Be(7, "the night was read before Health failed");
    }

    [Fact]
    public async Task ADayAskedForWhileAnotherIsBeingRead_Wins()
    {
        Row(Today.AddDays(-5), sleepHours: 5, steps: 1111);
        Row(Today.AddDays(-4), sleepHours: 9, steps: 2222);
        var slow = new TaskCompletionSource<IReadOnlyList<HealthDay>>();
        _days.Setup(d => d.GetRangeAsync(Today.AddDays(-5), Today.AddDays(-5))).Returns(slow.Task);
        var day = Create();

        var first = day.LoadAsync(Today.AddDays(-5));
        await day.LoadAsync(Today.AddDays(-4));
        slow.SetResult(new[] { _rows[Today.AddDays(-5)] });
        await first;

        day.Steps.Should().Be("2,222", "the answer for the day left behind is dropped");
        day.SleepHours.Should().Be(9);
    }

    [Fact]
    public async Task Ukrainian_GroupsTheThousandsItsOwnWay()
    {
        AppResources.Culture = new CultureInfo("uk");
        Row(Today.AddDays(-2), sleepHours: 7.42, steps: 8432);
        var day = Create();

        await day.LoadAsync(Today.AddDays(-2));

        day.Steps.Should().StartWith("8").And.EndWith("432").And.NotContain(",").And.NotContain("Health");
    }
}
