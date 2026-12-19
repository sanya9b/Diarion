using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Models.Ai.Reports;
using Diarion.Models.Reports;
using Diarion.Models.Workouts;
using Diarion.Services;
using Diarion.Services.Ai.Reports;
using Diarion.Services.Health;
using Diarion.Services.Reports;
using Diarion.Services.Workouts;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// Sleep in the statistics and in the period review as the day screen shows it (spec 23, D18 and
/// D19; the owner's word, 2026-12-11): measured nights count too, a night set by hand comes first.
/// And the other reading, of the typed nights alone, which is the one the cloud report is built
/// from: what Apple Health measured never goes into it.
/// </summary>
public class ShownSleepStatisticsTests
{
    private static readonly DateTime Today = DateTime.Today;

    private static TimeSpan At(int hour, int minute = 0) => new(hour, minute, 0);

    private sealed class Nights : IMeasuredSleep
    {
        private readonly Dictionary<DateTime, MeasuredNight> _nights;

        public Nights(Dictionary<DateTime, MeasuredNight> nights) => _nights = nights;

        public int Asked { get; private set; }

        public Task<IReadOnlyDictionary<DateTime, MeasuredNight>> GetNightsAsync(DateTime firstDay, DateTime lastDay)
        {
            Asked++;
            return Task.FromResult<IReadOnlyDictionary<DateTime, MeasuredNight>>(
                _nights.Where(night => night.Key >= firstDay.Date && night.Key <= lastDay.Date)
                    .ToDictionary(night => night.Key, night => night.Value));
        }
    }

    /// <summary>
    /// Four days. Three days ago a night typed whole, with stars, and a measured one beside it.
    /// Two days ago an entry that says nothing of sleep, and a measured night. Yesterday no entry
    /// at all, and a measured night. Today only "fell asleep" typed, and a measured night.
    /// </summary>
    private static (StatisticsService Service, Nights Measured) Build()
    {
        var entries = new List<DiaryEntryStatsDto>
        {
            new() { Date = Today.AddDays(-3), SleepStart = At(23), SleepEnd = At(7), SleepQuality = 5 },
            new() { Date = Today.AddDays(-2) },
            new() { Date = Today, SleepStart = At(1) },
        };

        var diary = new Mock<IDiaryService>();
        diary.Setup(s => s.GetDiaryEntriesForStatsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>()))
             .ReturnsAsync(entries);

        var measured = new Nights(new Dictionary<DateTime, MeasuredNight>
        {
            [Today.AddDays(-3)] = new(At(0, 30), At(6), 5.2, 45),
            [Today.AddDays(-2)] = new(At(23, 30), At(6, 30), 6.5, 80),
            [Today.AddDays(-1)] = new(At(0), At(6), 5.8, 60),
            [Today] = new(At(0, 40), At(7), 6, 72),
        });

        var service = new StatisticsService(
            diary.Object, new Mock<ITodoService>().Object, new Mock<IFinanceService>().Object, measured);
        return (service, measured);
    }

    private static SleepDataPoint Of(SleepStatistics stats, int daysAgo) =>
        stats.DailyData.Single(point => point.Date.Date == Today.AddDays(-daysAgo));

    [Fact]
    public async Task ShownSleep_CountsTheMeasuredNights_AndPutsWhatWasTypedFirst()
    {
        var (service, _) = Build();

        var stats = await service.GetShownSleepStatisticsAsync(StatsRange.LastDays(7));

        // Typed whole: 23:00 to 07:00 and the person's five stars, whatever was measured.
        Of(stats, 3).Duration.Should().Be(TimeSpan.FromHours(8));
        Of(stats, 3).Quality.Should().Be(5);

        // An entry with nothing about sleep: the measured night, from falling asleep to waking.
        Of(stats, 2).Duration.Should().Be(TimeSpan.FromHours(7));
        Of(stats, 2).Quality.Should().Be(4, "eighty points");

        // No entry at all: the measured night all the same.
        Of(stats, 1).Duration.Should().Be(TimeSpan.FromHours(6));
        Of(stats, 1).Quality.Should().Be(3);

        // "Fell asleep" typed, the waking measured: 01:00 to 07:00, as the day's fields show it.
        Of(stats, 0).Duration.Should().Be(TimeSpan.FromHours(6));
        Of(stats, 0).Quality.Should().Be(4, "seventy-two points: three stars and twelve over");

        stats.AverageSleepDuration.Should().Be(TimeSpan.FromHours(6.75));
        stats.AverageSleepQuality.Should().Be(4.0);
        stats.DailyData.Should().HaveCount(7);
        stats.DailyData.Count(point => point.Duration > TimeSpan.Zero).Should().Be(4);
    }

    [Fact]
    public async Task TheTypedReading_HoldsTheTypedNightsAlone_AndNeverAsksForTheMeasured()
    {
        var (service, measured) = Build();

        var stats = await service.GetSleepStatisticsAsync(StatsRange.LastDays(7));

        stats.DailyData.Count(point => point.Duration > TimeSpan.Zero).Should().Be(1);
        Of(stats, 3).Duration.Should().Be(TimeSpan.FromHours(8));
        stats.AverageSleepDuration.Should().Be(TimeSpan.FromHours(8));
        stats.AverageSleepQuality.Should().Be(5);
        measured.Asked.Should().Be(0, "this reading is what the cloud report is built from");
    }

    [Fact]
    public async Task WithoutMeasuredNights_TheTwoReadingsAreTheSame()
    {
        var diary = new Mock<IDiaryService>();
        diary.Setup(s => s.GetDiaryEntriesForStatsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>()))
             .ReturnsAsync(new List<DiaryEntryStatsDto>
             {
                 new() { Date = Today.AddDays(-1), SleepStart = At(23), SleepEnd = At(6, 30), SleepQuality = 3 },
                 new() { Date = Today, SleepQuality = 4 },
             });
        var service = new StatisticsService(diary.Object, new Mock<ITodoService>().Object, new Mock<IFinanceService>().Object);

        var typed = await service.GetSleepStatisticsAsync(StatsRange.LastDays(7));
        var shown = await service.GetShownSleepStatisticsAsync(StatsRange.LastDays(7));

        shown.Should().BeEquivalentTo(typed);
        shown.AverageSleepDuration.Should().Be(new TimeSpan(7, 30, 0));
        shown.AverageSleepQuality.Should().Be(3.5);
    }

    // ---- the period review -----------------------------------------------------

    private static readonly StatsRange Week = new(new DateTime(2026, 10, 5), new DateTime(2026, 10, 11));
    private static readonly StatsRange Before = new(new DateTime(2026, 9, 28), new DateTime(2026, 10, 4));

    private static string Day(StatsRange range, int offset) => range.Start.AddDays(offset).ToString("yyyy-MM-dd");

    [Fact]
    public void TheReview_TakesSleepAsShown_InPlaceOfTheSnapshots_ButCountsNoMeasuredNightAsADayWritten()
    {
        // The snapshot holds the one typed night; shown sleep holds it and a measured one.
        var current = new PeriodSnapshot
        {
            Sleep = new SnapshotSleep { Daily = { new SnapshotSleepDay { Date = Day(Week, 0), Hours = 6, Quality = 2 } } }
        };
        var shown = new SnapshotSleep
        {
            Daily =
            {
                new SnapshotSleepDay { Date = Day(Week, 0), Hours = 6, Quality = 2 },
                new SnapshotSleepDay { Date = Day(Week, 1), Hours = 8, Quality = 4 },
            }
        };
        var shownBefore = new SnapshotSleep { Daily = { new SnapshotSleepDay { Date = Day(Before, 3), Hours = 7.5, Quality = 5 } } };

        var review = PeriodReviewCalculator.Compare(current, new PeriodSnapshot(), Week, Before, null, shown, shownBefore);

        review.SleepHours.Should().Be(new ReviewMetric(7, 7.5));
        review.SleepQuality.Should().Be(new ReviewMetric(3, 5));
        review.DaysWritten.Current.Should().Be(1, "a night the watch measured is not a day the person wrote");
    }

    [Fact]
    public void WithoutShownSleep_TheReviewTakesTheSnapshots()
    {
        var current = new PeriodSnapshot
        {
            Sleep = new SnapshotSleep { Daily = { new SnapshotSleepDay { Date = Day(Week, 0), Hours = 6, Quality = 2 } } }
        };

        var review = PeriodReviewCalculator.Compare(current, new PeriodSnapshot(), Week, Before);

        review.SleepHours.Should().Be(new ReviewMetric(6, null));
        review.SleepQuality.Should().Be(new ReviewMetric(2, null));
    }

    [Fact]
    public async Task TheReviewService_ReadsShownSleepForBothWindows_BesideTheSnapshots()
    {
        var builder = new Mock<ISnapshotBuilder>();
        builder.Setup(b => b.BuildAsync(It.IsAny<PeriodKind>(), It.IsAny<StatsRange>(), It.IsAny<SnapshotOptions>(), It.IsAny<CancellationToken>()))
               .ReturnsAsync(new PeriodSnapshot());
        var workouts = new Mock<IWorkoutService>();
        workouts.Setup(w => w.GetSessionsAsync()).ReturnsAsync(new List<WorkoutSessionRecord>());

        var statistics = new Mock<IStatisticsService>(MockBehavior.Strict);
        statistics.Setup(s => s.GetShownSleepStatisticsAsync(Week)).ReturnsAsync(new SleepStatistics
        {
            DailyData =
            {
                new SleepDataPoint { Date = Week.Start, Duration = new TimeSpan(7, 35, 0), Quality = 4 },
                new SleepDataPoint { Date = Week.Start.AddDays(1), Duration = TimeSpan.Zero, Quality = 0 },
            }
        });
        statistics.Setup(s => s.GetShownSleepStatisticsAsync(Before)).ReturnsAsync(new SleepStatistics
        {
            DailyData = { new SleepDataPoint { Date = Before.Start, Duration = TimeSpan.FromHours(6), Quality = 2 } }
        });

        var review = await new PeriodReviewService(builder.Object, workouts.Object, statistics.Object).BuildAsync(Week);

        review.SleepHours.Should().Be(new ReviewMetric(7.58, 6), "hours to two places, as the snapshot rounds them");
        review.SleepQuality.Should().Be(new ReviewMetric(4, 2));
        statistics.VerifyAll();
    }
}
