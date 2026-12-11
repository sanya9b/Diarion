using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Health;
using Diarion.ViewModels.Statistics;
using FluentAssertions;
using Moq;
using Xunit;
using static Diarion.Tests.WorkoutSessionDoubles;

namespace Diarion.Tests;

/// <summary>
/// What Apple Health measured, in the correlation engine (spec 23): measured sleep fills the days
/// nobody typed a sleep time for and loses to a typed one (D5), steps are a factor of their own
/// (D7), and the engine a snapshot is built with sees none of it (D8).
/// </summary>
public class HealthCorrelationTests
{
    private const int Days = 24;

    /// <summary>Six sad days, six anxious, six calm, six happy: the mood climbs with the index.</summary>
    private static Emotion Tier(int i) => i switch
    {
        < 6 => Emotion.Sad,
        < 12 => Emotion.Anxious,
        < 18 => Emotion.Calm,
        _ => Emotion.Happy
    };

    /// <summary>Day index 0 is the oldest.</summary>
    private static DateTime DateFor(int i) => DateTime.Today.AddDays(-(Days - 1 - i));

    private static StatsRange Window => StatsRange.LastDays(Days);

    private sealed class FakeDays : IHealthDayStore
    {
        private readonly List<HealthDay> _rows;

        public FakeDays(IEnumerable<HealthDay> rows) => _rows = rows.ToList();

        public int Reads { get; private set; }

        public Task<IReadOnlyList<HealthDay>> GetRangeAsync(DateTime firstDay, DateTime lastDay)
        {
            Reads++;
            return Task.FromResult<IReadOnlyList<HealthDay>>(
                _rows.Where(r => r.Date >= firstDay.Date && r.Date <= lastDay.Date).OrderBy(r => r.Id).ToList());
        }

        public Task ReplaceAsync(HealthMetric metric, DateTime firstDay, DateTime lastDay, IReadOnlyDictionary<DateTime, double> values) =>
            throw new NotSupportedException();

        public Task ReplaceSleepAsync(DateTime firstDay, DateTime lastDay, IReadOnlyDictionary<DateTime, SleepNight> nights) =>
            throw new NotSupportedException();

        public Task<bool> HasSleepWithoutTimesAsync(DateTime sinceDay) => throw new NotSupportedException();

        public Task ClearAsync(HealthMetric metric) => throw new NotSupportedException();

        public Task<DateTime?> LatestDayAsync(HealthMetric metric) => throw new NotSupportedException();
    }

    private static HealthDay Row(int i, double? sleep = null, int? steps = null) =>
        new() { Id = HealthDay.KeyOf(DateFor(i)), SleepHours = sleep, Steps = steps };

    /// <param name="typedHours">Hours of sleep typed into the day's entry, by day index; null for none.</param>
    private static CorrelationService Build(IHealthDayStore? health, Func<int, double?>? typedHours = null)
    {
        var entries = Enumerable.Range(0, Days)
            .Select(i =>
            {
                var entry = new DiaryEntryStatsDto { Date = DateFor(i), Emotion = Tier(i) };
                if (typedHours?.Invoke(i) is { } hours)
                {
                    entry.SleepStart = TimeSpan.FromHours(23);
                    entry.SleepEnd = TimeSpan.FromHours(23 + hours - 24);
                }

                return entry;
            })
            .ToList();

        var diary = new Mock<IDiaryService>();
        diary.Setup(s => s.GetDiaryEntriesForStatsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>()))
             .ReturnsAsync(entries);

        var cycle = new Mock<ICycleLogService>();
        cycle.Setup(s => s.GetLogsAsync()).ReturnsAsync(new List<CycleLog>());

        var profile = new Mock<IProfileService>();
        profile.Setup(s => s.GetUserProfileAsync()).ReturnsAsync(new UserProfile());

        var todos = new Mock<ITodoService>();
        todos.Setup(s => s.GetTodosForStatsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>()))
             .ReturnsAsync(new List<TodoStatsDto>());

        var finance = new Mock<IFinanceService>();
        finance.Setup(s => s.GetFinanceTransactionsForStatsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>()))
               .ReturnsAsync(new List<FinanceTransaction>());

        return new CorrelationService(
            diary.Object, cycle.Object, profile.Object, todos.Object, finance.Object, Service(), health);
    }

    private static MoodCorrelation? Find(IEnumerable<MoodCorrelation> found, string key) =>
        found.SingleOrDefault(c => c.FactorKey == key);

    // ---- sleep -----------------------------------------------------------------

    /// <summary>A measured night with its two ends: so many hours asleep between 23:00 and <paramref name="end"/>.</summary>
    private static HealthDay Night(int i, double hours, TimeSpan end) =>
        new()
        {
            Id = HealthDay.KeyOf(DateFor(i)),
            SleepHours = hours,
            SleepStartMinute = 23 * 60,
            SleepEndMinute = (int)end.TotalMinutes,
        };

    [Fact]
    public async Task AMeasuredNight_IsCountedFromFallingAsleepToWaking_NotByItsHoursAsleep()
    {
        // The hours asleep fall as the mood climbs; the night itself, 23:00 to waking, grows. The
        // night's length is what the day screen shows, so it is what is counted (D18).
        var health = new FakeDays(Enumerable.Range(0, Days).Select(i =>
            Night(i, hours: 7 - i / 6 * 0.5, end: TimeSpan.FromHours(5 + i / 6))));

        var found = await Build(health).GetMoodCorrelationsAsync(Window);

        var sleep = Find(found, CorrelationService.Factors.SleepDuration);
        sleep!.SampleSize.Should().Be(Days);
        sleep.Coefficient.Should().BeGreaterThan(0.7, "from 23:00 to waking: six hours, then seven, eight, nine");
    }

    [Fact]
    public async Task TheStarsOfAMeasuredNight_JoinTheSleepQuality_WhereThePersonSetNone()
    {
        // Nobody set a star. The measured nights get longer with the mood, and their score with them.
        var health = new FakeDays(Enumerable.Range(0, Days).Select(i =>
            Night(i, hours: 5 + i / 6, end: TimeSpan.FromHours(4 + i / 6) + TimeSpan.FromMinutes(10))));

        var found = await Build(health).GetMoodCorrelationsAsync(Window);

        var quality = Find(found, CorrelationService.Factors.SleepQuality);
        quality.Should().NotBeNull("the stars a measured night's score gives are the day's sleep quality (D19)");
        quality!.SampleSize.Should().Be(Days);
        quality.Coefficient.Should().BeGreaterThan(0.5);
    }

    [Fact]
    public async Task MeasuredSleep_FillsTheDaysNobodyTypedASleepTimeFor()
    {
        // Nothing typed at all; Health has every night, longer on the better days.
        var health = new FakeDays(Enumerable.Range(0, Days).Select(i => Row(i, sleep: 5 + i / 6)));

        var found = await Build(health).GetMoodCorrelationsAsync(Window);

        var sleep = Find(found, CorrelationService.Factors.SleepDuration);
        sleep.Should().NotBeNull("one factor: measured nights join the sleep there already is");
        sleep!.SampleSize.Should().Be(Days);
        sleep.Coefficient.Should().BeGreaterThan(0.7);
    }

    [Fact]
    public async Task ATypedSleepTime_WinsOverTheMeasuredOne()
    {
        // The person typed nights that grow with the mood; Health says the opposite of every one.
        var health = new FakeDays(Enumerable.Range(0, Days).Select(i => Row(i, sleep: 9 - i / 6)));

        var found = await Build(health, typedHours: i => 5 + i / 6).GetMoodCorrelationsAsync(Window);

        var sleep = Find(found, CorrelationService.Factors.SleepDuration);
        sleep!.SampleSize.Should().Be(Days);
        sleep.Coefficient.Should().BeGreaterThan(0.7, "the typed hours are the ones counted");
    }

    [Fact]
    public async Task TypedAndMeasuredNights_MakeOneSeries_ThatReachesFourteenDaysSooner()
    {
        // Ten typed nights are not enough for a hypothesis; ten more measured ones make twenty.
        var health = new FakeDays(Enumerable.Range(10, 10).Select(i => Row(i, sleep: 5 + i / 6)));
        Func<int, double?> typed = i => i < 10 ? 5 + i / 6 : null;

        var alone = await Build(health: null, typed).GetMoodCorrelationsAsync(Window);
        var together = await Build(health, typed).GetMoodCorrelationsAsync(Window);

        Find(alone, CorrelationService.Factors.SleepDuration).Should().BeNull();
        Find(together, CorrelationService.Factors.SleepDuration)!.SampleSize.Should().Be(20);
        together.Count(c => c.FactorKey == CorrelationService.Factors.SleepDuration).Should().Be(1);
    }

    [Fact]
    public async Task MeasuredNights_CountTowardsTheFirstInsight()
    {
        var health = new FakeDays(Enumerable.Range(0, 9).Select(i => Row(i, sleep: 7)));

        var readiness = await Build(health).GetReadinessAsync(Window);

        readiness.PairedDays.Should().Be(9);
        readiness.BestFactorKey.Should().Be(CorrelationService.Factors.SleepDuration);
    }

    // ---- steps -----------------------------------------------------------------

    [Fact]
    public async Task Steps_AreAFactorOfTheirOwn_OverTheDaysThatHaveACount()
    {
        var health = new FakeDays(Enumerable.Range(0, Days).Where(i => i % 4 != 0).Select(i => Row(i, steps: 3000 + 2000 * (i / 6))));

        var mood = await Build(health).GetMoodCorrelationsAsync(Window);
        var energy = await Build(health).GetEnergyCorrelationsAsync(Window);

        var steps = Find(mood, CorrelationService.Factors.Steps);
        steps.Should().NotBeNull();
        steps!.SampleSize.Should().Be(18, "six days have no count, and a day without one is not a day of no steps");
        steps.Coefficient.Should().BeGreaterThan(0.7);
        Find(energy, CorrelationService.Factors.Steps).Should().NotBeNull("the energy of the day is asked the same question");
        Find(mood, CorrelationService.Factors.SleepDuration).Should().BeNull("these rows carry no sleep");
    }

    [Fact]
    public async Task FewerThanFourteenDaysOfSteps_SayNothing()
    {
        var health = new FakeDays(Enumerable.Range(0, 13).Select(i => Row(i, steps: 4000 + 100 * i)));

        var found = await Build(health).GetMoodCorrelationsAsync(Window);

        Find(found, CorrelationService.Factors.Steps).Should().BeNull();
    }

    [Fact]
    public void TheFactor_HasANameInBothLanguages()
    {
        FactorNames.Display(CorrelationService.Factors.Steps).Should().Be(AppResources.FactorSteps);
        AppResources.FactorSteps.Should().NotBeNullOrWhiteSpace().And.NotBe("FactorSteps");
    }

    // ---- what leaves the device ---------------------------------------------------

    [Fact]
    public async Task TheEngineOfTheSnapshot_SeesNothingFromHealth()
    {
        var health = new FakeDays(Enumerable.Range(0, Days).Select(i => Row(i, sleep: 5 + i / 6, steps: 3000 + 2000 * (i / 6))));
        var engine = Build(health);

        var whole = await engine.GetMoodCorrelationsAsync(Window);
        var readsBefore = health.Reads;
        var diaryOnly = await engine.DiaryOnly.GetMoodCorrelationsAsync(Window);
        var energy = await engine.DiaryOnly.GetEnergyCorrelationsAsync(Window, lagDays: 1);
        var readiness = await engine.DiaryOnly.GetReadinessAsync(Window);

        whole.Select(c => c.FactorKey).Should().Contain(new[] { CorrelationService.Factors.SleepDuration, CorrelationService.Factors.Steps });
        diaryOnly.Should().BeEmpty("nothing but Health had anything to say in this diary");
        energy.Should().BeEmpty();
        readiness.PairedDays.Should().Be(0);
        health.Reads.Should().Be(readsBefore, "the stored days are not even read");
        engine.DiaryOnly.Should().BeSameAs(engine.DiaryOnly);
        engine.DiaryOnly.DiaryOnly.Should().BeSameAs(engine.DiaryOnly);
    }

    [Fact]
    public async Task WithoutStoredDays_TheEngineIsWhatItWas()
    {
        var engine = Build(health: null, typedHours: i => 5 + i / 6);
        var empty = Build(new FakeDays(Array.Empty<HealthDay>()), typedHours: i => 5 + i / 6);

        engine.DiaryOnly.Should().BeSameAs(engine);

        var before = await engine.GetMoodCorrelationsAsync(Window);
        var after = await empty.GetMoodCorrelationsAsync(Window);

        after.Select(c => (c.FactorKey, c.SampleSize, c.Coefficient))
            .Should().Equal(before.Select(c => (c.FactorKey, c.SampleSize, c.Coefficient)));
        after.Should().NotContain(c => c.FactorKey == CorrelationService.Factors.Steps);
    }
}
