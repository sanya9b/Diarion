using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.ViewModels.Statistics;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The factor "days before a period" (spec 24, B): counted from the record, only inside cycles
/// recorded from start to start.
/// </summary>
public class CyclePrePeriodFactorTests
{
    private const string Key = CorrelationService.Factors.CyclePrePeriodDay;

    private static DateTime Day(int daysAgo) => DateTime.Today.AddDays(-daysAgo);

    /// <summary>Periods of five days that began this many days ago.</summary>
    private static List<CycleLog> Periods(params int[] startedDaysAgo) => startedDaysAgo
        .SelectMany(ago => Enumerable.Range(0, 5).Select(i => new CycleLog { Date = Day(ago).AddDays(i) }))
        .Where(l => l.Date <= DateTime.Today)
        .ToList();

    /// <summary>A mood for each of the last <paramref name="days"/> days: low on the given days, good on the rest.</summary>
    private static List<DiaryEntryStatsDto> Moods(int days, Func<DateTime, bool> isLow) => Enumerable.Range(0, days)
        .Select(Day)
        .Select(date => new DiaryEntryStatsDto { Date = date, Emotion = isLow(date) ? Emotion.Sad : Emotion.Happy })
        .ToList();

    private static CorrelationService Build(List<DiaryEntryStatsDto> entries, List<CycleLog> logs)
    {
        var diary = new Mock<IDiaryService>();
        diary.Setup(s => s.GetDiaryEntriesForStatsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>()))
            .ReturnsAsync((DateTime from, DateTime to) =>
                entries.Where(e => e.Date.Date >= from.Date && e.Date.Date <= to.Date).ToList());

        var cycle = new Mock<ICycleLogService>();
        cycle.Setup(s => s.GetLogsAsync()).ReturnsAsync(logs);

        var profile = new Mock<IProfileService>();
        profile.Setup(s => s.GetUserProfileAsync()).ReturnsAsync(new UserProfile
        {
            Gender = GenderType.Female,
            IsMenstrualTrackingEnabled = true,
            BirthDate = new DateTime(1990, 1, 1)
        });

        var todos = new Mock<ITodoService>();
        todos.Setup(s => s.GetTodosForStatsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>()))
             .ReturnsAsync(Enumerable.Empty<TodoStatsDto>());

        var finance = new Mock<IFinanceService>();
        finance.Setup(s => s.GetFinanceTransactionsForStatsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>()))
               .ReturnsAsync(new List<FinanceTransaction>());

        return new CorrelationService(
            diary.Object, cycle.Object, profile.Object, todos.Object, finance.Object, WorkoutSessionDoubles.Service());
    }

    /// <summary>
    /// Three cycles of 28 days recorded from start to start, and a fourth that began six days ago.
    /// The last five days of each recorded cycle are 67..63, 39..35 and 11..7 days ago.
    /// </summary>
    private static readonly int[] FourPeriods = { 90, 62, 34, 6 };

    private static bool IsBeforeAPeriod(DateTime date)
    {
        var ago = (DateTime.Today - date).Days;
        return ago is (>= 63 and <= 67) or (>= 35 and <= 39) or (>= 7 and <= 11);
    }

    [Fact]
    public async Task TheDaysBeforeAPeriod_AreAFactorOfTheirOwn()
    {
        var service = Build(Moods(91, IsBeforeAPeriod), Periods(FourPeriods));

        var found = await service.GetMoodCorrelationsAsync(StatsRange.LastDays(91));

        var factor = found.FirstOrDefault(c => c.FactorKey == Key);
        factor.Should().NotBeNull();
        factor!.Coefficient.Should().BeLessThan(0, "the mood was low exactly on the days before a period");
        factor.SampleSize.Should().Be(84,
            "three cycles of 28 days are on record from start to start; the seven days of the one still running are not counted");
    }

    [Fact]
    public async Task OnePeriodOnRecord_AsksNothing()
    {
        var service = Build(Moods(60, date => date.Day % 2 == 0), Periods(30));

        var found = await service.GetMoodCorrelationsAsync(StatsRange.LastDays(60));

        found.Should().NotContain(c => c.FactorKey == Key,
            "which days came before the next period is known only once it is marked");
        found.Should().Contain(c => c.FactorKey == CorrelationService.Factors.CyclePeriodDay,
            "the period days themselves are still a factor");
    }

    [Fact]
    public async Task AHoleInTheRecord_IsNotGuessedAcross()
    {
        // Two periods sixty days apart: a month nobody recorded lies between them.
        var service = Build(Moods(91, date => date.Day % 2 == 0), Periods(90, 30));

        var found = await service.GetMoodCorrelationsAsync(StatsRange.LastDays(91));

        found.Should().NotContain(c => c.FactorKey == Key);
    }

    [Fact]
    public async Task AWindowWithoutASingleSuchDay_TestsNothing()
    {
        // Sixteen days in the middle of a recorded cycle: every one of them is a "no".
        var service = Build(Moods(91, IsBeforeAPeriod), Periods(FourPeriods));

        var found = await service.GetMoodCorrelationsAsync(new StatsRange(Day(60), Day(45)));

        found.Should().NotContain(c => c.FactorKey == Key,
            "a series that is all 'no' compares nothing, and must not be charged to the others in the correction");
    }

    [Fact]
    public async Task TheDaysBehindTheHypotheses_CanBeAskedFor()
    {
        var service = Build(Moods(91, IsBeforeAPeriod), Periods(FourPeriods));

        var series = await service.GetDailySeriesAsync(StatsRange.LastDays(91));

        series.Mood.Should().HaveCount(91);
        series.Mood[Day(8)].Should().BeLessThan(0);
        series.Mood[Day(20)].Should().BeGreaterThan(0);

        var before = series.Factor(Key);
        before.Should().NotBeNull();
        before!.Should().HaveCount(84);
        before.Values.Count(v => v == 1).Should().Be(15);
        before[Day(8)].Should().Be(1);
        before[Day(20)].Should().Be(0);
        before.Should().NotContainKey(Day(3));

        series.Factor("NoSuchFactor").Should().BeNull();
        series.Factor(CorrelationService.Factors.DailySpend).Should().BeNull("nothing was spent in these tests");
    }

    [Fact]
    public void TheFactor_HasANameAndCountsAsACycleFactor()
    {
        FactorNames.Display(Key).Should().Be(AppResources.FactorCyclePrePeriod);
        AppResources.FactorCyclePrePeriod.Should().NotBeNullOrWhiteSpace();

        CorrelationService.Factors.IsCycle(Key).Should().BeTrue();
        CorrelationService.Factors.IsCycle(CorrelationService.Factors.CyclePeriodDay).Should().BeTrue();
        CorrelationService.Factors.IsCycle(CorrelationService.Factors.CycleSymptomLoad).Should().BeTrue();
        CorrelationService.Factors.IsCycle(CorrelationService.Factors.SleepDuration).Should().BeFalse();
        CorrelationService.Factors.IsCycle(null).Should().BeFalse();
    }
}

/// <summary>The card "by part of the cycle" of the statistics tab (spec 24, B).</summary>
public class CyclePartsCardTests
{
    private static DateTime Day(int daysAgo) => DateTime.Today.AddDays(-daysAgo);

    /// <summary>
    /// Periods of five days that began 84, 56 and 28 days ago: two cycles of 28 days on record from
    /// start to start, from 84 to 29 days ago. In them: ten period days, eighteen "after", eighteen
    /// "middle" and ten "before".
    /// </summary>
    private static List<DateTime> ThreePeriods() => new[] { 84, 56, 28 }
        .SelectMany(ago => Enumerable.Range(0, 5).Select(i => Day(ago).AddDays(i)))
        .ToList();

    private static CyclePartDays Labelled() =>
        CyclePartCalculator.Label(CycleForecastCalculator.BuildHistory(ThreePeriods()));

    private static Dictionary<DateTime, double> Values(Func<DateTime, CyclePart, double?> valueOf)
    {
        var values = new Dictionary<DateTime, double>();
        foreach (var (day, part) in Labelled().Days)
        {
            if (valueOf(day, part) is { } value) values[day] = value;
        }

        return values;
    }

    /// <summary>
    /// Mood low before a period and good otherwise; spending on period days only; a workout on every
    /// second "after" day; sleep on too few days to compare.
    /// </summary>
    private static DailySeries TypicalSeries()
    {
        var mood = Values((_, part) => part == CyclePart.BeforePeriod ? -1 : 1);

        var sleepDays = Labelled().Days
            .Where(d => d.Value == CyclePart.Period).Select(d => d.Key).OrderBy(d => d).Take(4)
            .Concat(Labelled().Days.Where(d => d.Value == CyclePart.BeforePeriod).Select(d => d.Key).OrderBy(d => d).Take(2))
            .ToDictionary(d => d, _ => 7.5);

        var spend = Values((_, part) => part == CyclePart.Period ? 100 : 0);

        var afterDays = Labelled().Days.Where(d => d.Value == CyclePart.AfterPeriod).Select(d => d.Key).OrderBy(d => d).ToList();
        var workouts = Values((day, part) => part == CyclePart.AfterPeriod && afterDays.IndexOf(day) % 2 == 0 ? 1 : 0);

        return new DailySeries(mood, new Dictionary<string, IReadOnlyDictionary<DateTime, double>>
        {
            [CorrelationService.Factors.SleepDuration] = sleepDays,
            [CorrelationService.Factors.DailySpend] = spend,
            [CorrelationService.Factors.WorkoutDone] = workouts
        });
    }

    private static (CycleStatsViewModel Vm, Mock<ICorrelationService> Engine) Build(
        DailySeries? series = null, List<DateTime>? marked = null)
    {
        var cycle = new Mock<ICycleLogService>();
        cycle.Setup(s => s.GetMarkedDatesAsync()).ReturnsAsync(marked ?? ThreePeriods());
        cycle.Setup(s => s.GetLogsAsync()).ReturnsAsync(new List<CycleLog>());

        var profile = new Mock<IProfileService>();
        profile.Setup(s => s.GetUserProfileAsync()).ReturnsAsync(new UserProfile
        {
            Gender = GenderType.Female,
            IsMenstrualTrackingEnabled = true,
            BirthDate = new DateTime(1990, 1, 1),
            CurrencyCode = "UAH"
        });

        var engine = new Mock<ICorrelationService>();
        engine.Setup(e => e.GetDailySeriesAsync(It.IsAny<StatsRange>())).ReturnsAsync(series ?? TypicalSeries());

        return (new CycleStatsViewModel(cycle.Object, profile.Object, engine.Object), engine);
    }

    private static CyclePartMetricItem Chip(CycleStatsViewModel vm, CyclePartMetric metric) =>
        vm.PartMetrics.Single(m => m.Metric == metric);

    [Fact]
    public async Task WithoutTheEngine_TheCardStaysHidden()
    {
        var cycle = new Mock<ICycleLogService>();
        cycle.Setup(s => s.GetMarkedDatesAsync()).ReturnsAsync(ThreePeriods());
        cycle.Setup(s => s.GetLogsAsync()).ReturnsAsync(new List<CycleLog>());
        var vm = new CycleStatsViewModel(cycle.Object, new Mock<IProfileService>().Object);

        await vm.LoadDataAsync(StatsRange.LastDays(7));

        vm.IsEmpty.Should().BeFalse();
        vm.HasParts.Should().BeFalse();
        vm.PartChartData.Should().BeEmpty();
    }

    [Fact]
    public async Task TheCard_OpensOnMoodWithFourBars()
    {
        var (vm, _) = Build();

        await vm.LoadDataAsync(StatsRange.LastDays(7));

        vm.HasParts.Should().BeTrue();
        Chip(vm, CyclePartMetric.Mood).IsSelected.Should().BeTrue();
        vm.PartCaption.Should().Be(AppResources.CyclePartsCaptionMood);
        vm.PartChartMax.Should().Be(5, "mood is drawn against the end of its scale");

        vm.PartChartData.Select(b => b.Label).Should().Equal(
            AppResources.CyclePartPeriod, AppResources.CyclePartAfter,
            AppResources.CyclePartMiddle, AppResources.CyclePartBefore);

        // Stored from −2 to +2, shown from 1 to 5: good is 4, low is 2.
        vm.PartChartData.Select(b => b.Value).Should().Equal(4, 4, 4, 2);
        vm.PartChartData[3].ValueText.Should().Be(2.0.ToString("0.0", CultureInfo.CurrentCulture));
    }

    [Fact]
    public async Task TheCard_SaysHowManyDaysAndCyclesItStandsOn()
    {
        var (vm, _) = Build();

        await vm.LoadDataAsync(StatsRange.LastDays(7));

        vm.PartBasisText.Should().Be(string.Format(
            CultureInfo.CurrentCulture, AppResources.CyclePartsBasisFormat, 10, 18, 18, 10, 2));
        vm.PartHowNote.Should()
            .Contain(CyclePartCalculator.DaysBeforePeriod.ToString(CultureInfo.CurrentCulture))
            .And.Contain(CyclePartCalculator.MinDaysPerPart.ToString(CultureInfo.CurrentCulture))
            .And.NotContain("{");
    }

    [Fact]
    public async Task OnlyNumbersWithEnoughDays_AreOffered()
    {
        var (vm, _) = Build();

        await vm.LoadDataAsync(StatsRange.LastDays(7));

        vm.PartMetrics.Select(m => m.Metric).Should().Equal(
            new[] { CyclePartMetric.Mood, CyclePartMetric.Spending, CyclePartMetric.Workouts },
            "sleep was recorded on four period days and two others: one part alone compares nothing");
        vm.HasPartMetricChoice.Should().BeTrue();
        vm.PartMetrics.Select(m => m.Name).Should().OnlyContain(n => !string.IsNullOrWhiteSpace(n));
    }

    [Fact]
    public async Task ChoosingANumber_RedrawsTheChart()
    {
        var (vm, _) = Build();
        await vm.LoadDataAsync(StatsRange.LastDays(7));

        vm.SelectPartMetricCommand.Execute(Chip(vm, CyclePartMetric.Workouts));

        Chip(vm, CyclePartMetric.Workouts).IsSelected.Should().BeTrue();
        Chip(vm, CyclePartMetric.Mood).IsSelected.Should().BeFalse();
        vm.PartCaption.Should().Be(AppResources.CyclePartsCaptionWorkouts);

        // A workout on nine of the eighteen "after" days and on no other day.
        vm.PartChartData.Select(b => b.ValueText).Should().Equal("0%", "50%", "0%", "0%");
        vm.PartChartData.Select(b => b.Value).Should().Equal(0, 50, 0, 0);
        vm.PartChartMax.Should().Be(62.5, "the tallest bar with some air over it");
    }

    [Fact]
    public async Task Spending_IsWrittenAsMoney()
    {
        var (vm, _) = Build();
        await vm.LoadDataAsync(StatsRange.LastDays(7));

        vm.SelectPartMetricCommand.Execute(Chip(vm, CyclePartMetric.Spending));

        vm.PartChartData[0].ValueText.Should().Be(MoneyFormatter.Format(100m, "UAH"));
        vm.PartChartData[1].ValueText.Should().Be(MoneyFormatter.Format(0m, "UAH"),
            "a day without spending is a real zero, and the zero is printed");
        vm.PartCaption.Should().Be(AppResources.CyclePartsCaptionSpending);
    }

    [Fact]
    public async Task APartWithTooFewDays_PrintsADashAndDrawsNoBar()
    {
        // Mood on every day of the cycles except the days before a period, where only two have one.
        var kept = 0;
        var mood = Values((_, part) => part != CyclePart.BeforePeriod ? 1 : kept++ < 2 ? -2 : null);
        var (vm, _) = Build(new DailySeries(mood, new Dictionary<string, IReadOnlyDictionary<DateTime, double>>()));

        await vm.LoadDataAsync(StatsRange.LastDays(7));

        vm.PartMetrics.Select(m => m.Metric).Should().Equal(CyclePartMetric.Mood);
        vm.HasPartMetricChoice.Should().BeFalse("one number alone needs no switch");
        vm.PartChartData[3].Value.Should().Be(0);
        vm.PartChartData[3].ValueText.Should().Be(CycleStatsViewModel.TooFewDays);
        vm.PartChartData[0].Value.Should().Be(4);
    }

    [Fact]
    public async Task TheChosenNumber_StaysChosenAcrossAReload()
    {
        var (vm, _) = Build();
        await vm.LoadDataAsync(StatsRange.LastDays(7));
        vm.SelectPartMetricCommand.Execute(Chip(vm, CyclePartMetric.Spending));

        await vm.LoadDataAsync(StatsRange.LastDays(30));

        Chip(vm, CyclePartMetric.Spending).IsSelected.Should().BeTrue();
        vm.PartCaption.Should().Be(AppResources.CyclePartsCaptionSpending);
    }

    [Fact]
    public async Task TheEngine_IsAskedForTheDaysOfTheRecordedCyclesAndNoOthers()
    {
        var (vm, engine) = Build();

        await vm.LoadDataAsync(StatsRange.LastDays(7));   // the tab ignores the chosen period

        engine.Verify(e => e.GetDailySeriesAsync(new StatsRange(Day(84), Day(29))), Times.Once);
    }

    [Fact]
    public async Task NoCycleRecordedFromStartToStart_NoCard()
    {
        var onePeriod = Enumerable.Range(0, 5).Select(i => Day(20).AddDays(i)).ToList();
        var (vm, engine) = Build(marked: onePeriod);

        await vm.LoadDataAsync(StatsRange.LastDays(30));

        vm.IsEmpty.Should().BeFalse();
        vm.HasParts.Should().BeFalse();
        engine.Verify(e => e.GetDailySeriesAsync(It.IsAny<StatsRange>()), Times.Never);
    }

    [Fact]
    public async Task NothingToCompare_NoCard()
    {
        var (vm, _) = Build(new DailySeries(
            new Dictionary<DateTime, double>(),
            new Dictionary<string, IReadOnlyDictionary<DateTime, double>>()));

        await vm.LoadDataAsync(StatsRange.LastDays(30));

        vm.HasParts.Should().BeFalse();
        vm.PartChartData.Should().BeEmpty();
        vm.PartBasisText.Should().BeEmpty();
    }

    [Theory]
    [InlineData("uk")]
    [InlineData("en")]
    public void TheWordsOfTheCard_ExistInBothLanguages(string language)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        foreach (var key in new[]
        {
            "FactorCyclePrePeriod", "CyclePartsTitle",
            "CyclePartsMetricMood", "CyclePartsMetricSleep", "CyclePartsMetricSpending", "CyclePartsMetricWorkouts",
            "CyclePartPeriod", "CyclePartAfter", "CyclePartMiddle", "CyclePartBefore",
            "CyclePartsCaptionMood", "CyclePartsCaptionSleep", "CyclePartsCaptionSpending", "CyclePartsCaptionWorkouts",
            "CyclePartsBasisFormat", "CyclePartsHowNoteFormat"
        })
        {
            AppResources.ResourceManager.GetString(key, culture).Should().NotBeNullOrWhiteSpace(key);
        }

        // The words under the bars have to fit a quarter of the card's width.
        foreach (var key in new[] { "CyclePartPeriod", "CyclePartAfter", "CyclePartMiddle", "CyclePartBefore" })
        {
            AppResources.ResourceManager.GetString(key, culture)!.Length.Should().BeLessThanOrEqualTo(10, key);
        }
    }
}
