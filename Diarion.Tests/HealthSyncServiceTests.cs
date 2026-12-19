using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Services.Database;
using Diarion.Services.Health;
using Diarion.Services.Store;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// Sleep and steps brought from Apple Health into the database (spec 23, R5): nothing is asked
/// without a yes, each metric by itself, the whole history the first time and a fortnight after
/// that, never today's steps, and a switch turned off takes what it gathered with it.
/// </summary>
public class HealthSyncServiceTests : IDisposable
{
    /// <summary>Thursday morning, ten o'clock in Kyiv.</summary>
    private static readonly DateTime Today = new(2026, 12, 10);

    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly HealthDayStore _store;
    private readonly FakeSource _source = new();
    private readonly InMemoryHealthConsentStore _consent = new();
    private readonly HealthTestClock _clock = new(Today.AddHours(10));
    private readonly Guard _guard = new();
    private readonly HealthSyncService _service;

    public HealthSyncServiceTests()
    {
        _store = new HealthDayStore(_db);
        _service = new HealthSyncService(_source, _consent, _store, _guard, _clock);
    }

    public void Dispose() => _db.Dispose();

    private sealed class Guard : IAccessGuard
    {
        public bool CanWrite { get; set; } = true;

        public void EnsureWritable()
        {
            if (!CanWrite) throw new InvalidOperationException("read-only");
        }
    }

    private sealed class FakeSource : IHealthMetricsSource
    {
        public bool IsAvailable { get; set; } = true;
        public bool SheetWorks { get; set; } = true;
        public Exception? Failure { get; set; }
        public List<SleepSpan> Sleep { get; } = new();
        public Dictionary<DateTime, int> Steps { get; } = new();

        public List<HealthMetric> Asked { get; } = new();
        public List<(DateTimeOffset From, DateTimeOffset To)> SleepReads { get; } = new();
        public List<(DateTime First, DateTime Last)> StepReads { get; } = new();

        public Task<bool> RequestReadAccessAsync(HealthMetric metric, CancellationToken cancellationToken = default)
        {
            Asked.Add(metric);
            return Task.FromResult(SheetWorks);
        }

        public Task<IReadOnlyList<SleepSpan>> GetSleepAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default)
        {
            SleepReads.Add((from, to));
            if (Failure is not null) throw Failure;
            return Task.FromResult<IReadOnlyList<SleepSpan>>(Sleep.ToList());
        }

        public Task<IReadOnlyDictionary<DateTime, int>> GetStepsAsync(DateTime firstDay, DateTime lastDay, CancellationToken cancellationToken = default)
        {
            StepReads.Add((firstDay, lastDay));
            if (Failure is not null) throw Failure;
            return Task.FromResult<IReadOnlyDictionary<DateTime, int>>(new Dictionary<DateTime, int>(Steps));
        }
    }

    /// <summary>A night of eight hours that ended on <paramref name="day"/>.</summary>
    private void Night(DateTime day, double hours = 8) =>
        _source.Sleep.Add(HealthTestClock.Span(day.AddHours(-1), day.AddHours(hours - 1), asleep: true));

    private Task<IReadOnlyList<HealthDay>> Rows() => _store.GetRangeAsync(Today.AddDays(-500), Today.AddDays(1));

    // ---- consent ---------------------------------------------------------------

    [Fact]
    public async Task WithoutAYes_HealthIsNotAskedAnything()
    {
        Night(Today);
        _source.Steps[Today.AddDays(-1)] = 7000;

        (await _service.SyncAsync(force: true)).Should().BeFalse();

        _source.Asked.Should().BeEmpty();
        _source.SleepReads.Should().BeEmpty();
        _source.StepReads.Should().BeEmpty();
        (await Rows()).Should().BeEmpty();
        _service.IsEnabled(HealthMetric.Sleep).Should().BeFalse();
    }

    [Fact]
    public async Task SwitchingSleepOn_AsksForSleepAlone_AndReadsTheWholeHistory()
    {
        Night(Today);
        Night(Today.AddDays(-399), hours: 6);
        _source.Steps[Today.AddDays(-1)] = 7000;
        var changed = 0;
        _service.Changed += (_, _) => changed++;

        (await _service.SetEnabledAsync(HealthMetric.Sleep, true)).Should().BeTrue();

        _source.Asked.Should().Equal(HealthMetric.Sleep);
        _service.IsEnabled(HealthMetric.Sleep).Should().BeTrue();
        _service.IsEnabled(HealthMetric.Steps).Should().BeFalse();
        _source.StepReads.Should().BeEmpty("steps were not switched on");

        var read = _source.SleepReads.Should().ContainSingle().Subject;
        read.From.Should().Be(HealthTestClock.Moment(Today.AddDays(-401).AddHours(18)));
        read.To.Should().Be(HealthTestClock.Moment(Today.AddHours(18)));

        var rows = await Rows();
        rows.Select(r => r.Date).Should().Equal(Today.AddDays(-399), Today);
        rows.Select(r => r.SleepHours).Should().Equal(6, 8);
        rows.Should().OnlyContain(r => r.Steps == null);
        changed.Should().Be(1);
    }

    [Fact]
    public async Task ASheetThatFails_LeavesTheSwitchOff()
    {
        _source.SheetWorks = false;

        (await _service.SetEnabledAsync(HealthMetric.Steps, true)).Should().BeFalse();

        _service.IsEnabled(HealthMetric.Steps).Should().BeFalse();
        _source.StepReads.Should().BeEmpty();
    }

    [Fact]
    public async Task WhereThereIsNoHealth_NothingCanBeSwitchedOn()
    {
        _source.IsAvailable = false;

        _service.IsAvailable.Should().BeFalse();
        (await _service.SetEnabledAsync(HealthMetric.Sleep, true)).Should().BeFalse();
        (await _service.SyncAsync(force: true)).Should().BeFalse();

        _source.Asked.Should().BeEmpty();
        _consent.IsEnabled(HealthMetric.Sleep).Should().BeFalse();
    }

    // ---- what is read ------------------------------------------------------------

    [Fact]
    public async Task TheNextReading_GoesBackAFortnightFromTheNewestStoredDay()
    {
        Night(Today.AddDays(-3));
        await _service.SetEnabledAsync(HealthMetric.Sleep, true);
        _source.SleepReads.Clear();

        (await _service.SyncAsync(force: true)).Should().BeTrue();

        // The newest stored night is three days old: a fortnight before it, to today.
        var read = _source.SleepReads.Should().ContainSingle().Subject;
        read.From.Should().Be(HealthTestClock.Moment(Today.AddDays(-18).AddHours(18)));
        read.To.Should().Be(HealthTestClock.Moment(Today.AddHours(18)));
    }

    [Fact]
    public async Task ANight_IsKeptWithTheTimesItBeganAndEndedAt()
    {
        // Eleven in the evening to seven in the morning, by Kyiv's clock.
        Night(Today);
        await _service.SetEnabledAsync(HealthMetric.Sleep, true);

        var row = (await Rows()).Should().ContainSingle().Subject;
        row.SleepHours.Should().Be(8);
        row.SleepStartMinute.Should().Be(23 * 60);
        row.SleepEndMinute.Should().Be(7 * 60);
    }

    [Fact]
    public async Task NightsAnEarlierBuildKeptWithoutTheirTimes_AreReadAgainOnce_AllOfThem()
    {
        // Builds 65 and 66 kept the hours alone. One such night is far older than the fortnight.
        Night(Today.AddDays(-1), hours: 7);
        Night(Today.AddDays(-200), hours: 6);
        _consent.SetEnabled(HealthMetric.Sleep, true);
        await _store.ReplaceAsync(HealthMetric.Sleep, Today.AddDays(-200), Today.AddDays(-1), new Dictionary<DateTime, double>
        {
            [Today.AddDays(-200)] = 6,
            [Today.AddDays(-1)] = 7,
        });

        (await _service.SyncAsync(force: true)).Should().BeTrue();

        var read = _source.SleepReads.Should().ContainSingle().Subject;
        read.From.Should().Be(HealthTestClock.Moment(Today.AddDays(-401).AddHours(18)), "the whole history, not the fortnight");
        (await Rows()).Should().OnlyContain(r => r.SleepStartMinute == 23 * 60 && r.SleepEndMinute != null);

        // Nothing is left to fill: the next reading is the fortnight again.
        _source.SleepReads.Clear();
        await _service.SyncAsync(force: true);

        _source.SleepReads.Should().ContainSingle()
            .Which.From.Should().Be(HealthTestClock.Moment(Today.AddDays(-16).AddHours(18)));
    }

    [Fact]
    public async Task ANightHealthCorrects_IsCorrectedHere_AndOneItDropsIsDropped()
    {
        Night(Today.AddDays(-1), hours: 6);
        Night(Today.AddDays(-2), hours: 7);
        Night(Today.AddDays(-40), hours: 9);
        await _service.SetEnabledAsync(HealthMetric.Sleep, true);

        _source.Sleep.Clear();
        Night(Today.AddDays(-1), hours: 7.5);
        await _service.SyncAsync(force: true);

        var rows = await Rows();
        rows.Select(r => r.Date).Should().Equal(Today.AddDays(-40), Today.AddDays(-1));
        rows[0].SleepHours.Should().Be(9, "that night is older than the fortnight read again");
        rows[1].SleepHours.Should().Be(7.5);
    }

    [Fact]
    public async Task TodaysSteps_AreNotStored_NorADayWithoutAStep()
    {
        _source.Steps[Today] = 1200;
        _source.Steps[Today.AddDays(-1)] = 8400;
        _source.Steps[Today.AddDays(-2)] = 0;
        _source.Steps[Today.AddDays(-3)] = 10250;

        await _service.SetEnabledAsync(HealthMetric.Steps, true);

        _source.Asked.Should().Equal(HealthMetric.Steps);
        _source.SleepReads.Should().BeEmpty("sleep was not switched on");
        _source.StepReads.Should().ContainSingle().Which.Should().Be((Today.AddDays(-400), Today.AddDays(-1)));

        var rows = await Rows();
        rows.Select(r => r.Date).Should().Equal(Today.AddDays(-3), Today.AddDays(-1));
        rows.Select(r => r.Steps).Should().Equal(10250, 8400);
    }

    [Fact]
    public async Task BothMetrics_FillTheSameRows()
    {
        Night(Today.AddDays(-1), hours: 7);
        _source.Steps[Today.AddDays(-1)] = 6000;

        await _service.SetEnabledAsync(HealthMetric.Sleep, true);
        await _service.SetEnabledAsync(HealthMetric.Steps, true);

        var row = (await Rows()).Should().ContainSingle().Subject;
        row.SleepHours.Should().Be(7);
        row.Steps.Should().Be(6000);
    }

    // ---- when ----------------------------------------------------------------------

    [Fact]
    public async Task ComingToTheFrontAgainSoon_DoesNotReadHealthAgain_AndAfterAFewHoursDoes()
    {
        await _service.SetEnabledAsync(HealthMetric.Sleep, true);
        _source.SleepReads.Clear();

        _clock.Advance(TimeSpan.FromHours(1));
        (await _service.SyncAsync()).Should().BeFalse();
        _source.SleepReads.Should().BeEmpty();

        _clock.Advance(HealthSyncService.MinInterval);
        (await _service.SyncAsync()).Should().BeTrue();
        _source.SleepReads.Should().ContainSingle();
    }

    [Fact]
    public async Task HealthNotAnswering_LeavesTheDatabaseAsItWas_AndTheNextTimeIsNotPutOff()
    {
        Night(Today.AddDays(-1), hours: 7);
        await _service.SetEnabledAsync(HealthMetric.Sleep, true);
        _clock.Advance(HealthSyncService.MinInterval);

        _source.Failure = new InvalidOperationException("Protected health data is inaccessible");
        (await _service.SyncAsync()).Should().BeFalse();
        (await Rows()).Should().ContainSingle().Which.SleepHours.Should().Be(7);

        // A locked phone a minute ago is not a reading: the next time in front tries at once.
        _source.Failure = null;
        _source.Sleep.Clear();
        Night(Today.AddDays(-1), hours: 6.5);
        (await _service.SyncAsync()).Should().BeTrue();
        (await Rows()).Should().ContainSingle().Which.SleepHours.Should().Be(6.5);
    }

    [Fact]
    public async Task ALapsedSubscription_AddsNothing()
    {
        await _service.SetEnabledAsync(HealthMetric.Sleep, true);
        _source.SleepReads.Clear();
        _guard.CanWrite = false;
        Night(Today);

        (await _service.SyncAsync(force: true)).Should().BeFalse();

        _source.SleepReads.Should().BeEmpty();
        (await Rows()).Should().BeEmpty();
    }

    // ---- off -----------------------------------------------------------------------

    [Fact]
    public async Task SwitchingOff_DeletesWhatThatMetricGathered_AndOnlyThat()
    {
        Night(Today.AddDays(-1), hours: 7);
        Night(Today.AddDays(-5), hours: 8);
        _source.Steps[Today.AddDays(-1)] = 6000;
        await _service.SetEnabledAsync(HealthMetric.Sleep, true);
        await _service.SetEnabledAsync(HealthMetric.Steps, true);
        _guard.CanWrite = false;
        var changed = 0;
        _service.Changed += (_, _) => changed++;

        (await _service.SetEnabledAsync(HealthMetric.Sleep, false)).Should().BeTrue();

        _service.IsEnabled(HealthMetric.Sleep).Should().BeFalse();
        _service.IsEnabled(HealthMetric.Steps).Should().BeTrue();
        var row = (await Rows()).Should().ContainSingle().Subject;
        row.Date.Should().Be(Today.AddDays(-1));
        row.SleepHours.Should().BeNull();
        row.Steps.Should().Be(6000);
        changed.Should().Be(1);
    }

    // ---- today's steps, for the day screen ----------------------------------------------

    [Fact]
    public async Task StepsToday_AreReadNow_AndStoredNowhere()
    {
        _source.Steps[Today] = 3210;
        _source.Steps[Today.AddDays(-1)] = 8400;
        await _service.SetEnabledAsync(HealthMetric.Steps, true);
        _source.StepReads.Clear();

        (await _service.GetStepsTodayAsync()).Should().Be(3210);

        _source.StepReads.Should().ContainSingle().Which.Should().Be((Today, Today));
        (await Rows()).Select(r => r.Date).Should().Equal(new[] { Today.AddDays(-1) }, "today is shown, not kept");
    }

    [Fact]
    public async Task StepsToday_WithTheSwitchOff_AsksHealthNothing()
    {
        _source.Steps[Today] = 3210;

        (await _service.GetStepsTodayAsync()).Should().BeNull();

        _source.StepReads.Should().BeEmpty();
    }

    [Fact]
    public async Task StepsToday_NothingWalked_OrHealthSilent_IsNoNumber()
    {
        await _service.SetEnabledAsync(HealthMetric.Steps, true);
        (await _service.GetStepsTodayAsync()).Should().BeNull("Health has no sample for today");

        _source.Steps[Today] = 0;
        (await _service.GetStepsTodayAsync()).Should().BeNull("a day without a step is a day without data");

        _source.Failure = new InvalidOperationException("Health is locked");
        (await _service.GetStepsTodayAsync()).Should().BeNull();
    }

    [Fact]
    public async Task StepsToday_AreShownToAReadOnlyDiaryToo()
    {
        _source.Steps[Today] = 3210;
        await _service.SetEnabledAsync(HealthMetric.Steps, true);
        _guard.CanWrite = false;

        (await _service.GetStepsTodayAsync()).Should().Be(3210, "showing a number adds nothing to the diary");
    }

    // ---- a switch that is on with nothing behind it ------------------------------------

    [Fact]
    public async Task RecentData_IsWhatTellsAnAnswerFromSilence()
    {
        await _service.SetEnabledAsync(HealthMetric.Sleep, true);
        (await _service.HasRecentDataAsync(HealthMetric.Sleep)).Should().BeFalse("Health gave nothing: refused, or nothing measured");

        Night(Today.AddDays(-HealthSyncService.QuietDays - 1));
        await _service.SyncAsync(force: true);
        (await _service.HasRecentDataAsync(HealthMetric.Sleep)).Should().BeFalse("the last night is more than a month old");

        Night(Today.AddDays(-2));
        await _service.SyncAsync(force: true);
        (await _service.HasRecentDataAsync(HealthMetric.Sleep)).Should().BeTrue();
        (await _service.HasRecentDataAsync(HealthMetric.Steps)).Should().BeFalse();
    }
}
