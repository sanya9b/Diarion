using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Diarion.Models;
using Diarion.Resources.Localization;
using Diarion.Services;

namespace Diarion.ViewModels.Statistics;

/// <summary>One symptom row: the localized label and how often it was logged.</summary>
public class CycleSymptomItemViewModel
{
    public string Label { get; init; } = string.Empty;
    public string CountText { get; init; } = string.Empty;
}

/// <summary>Which daily number the card "by part of the cycle" draws (spec 24, B).</summary>
public enum CyclePartMetric
{
    Mood,
    Sleep,
    Spending,
    Workouts
}

/// <summary>One chip of that card's switch.</summary>
public partial class CyclePartMetricItem : ObservableObject
{
    public CyclePartMetric Metric { get; init; }

    public string Name { get; init; } = string.Empty;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>
/// The cycle tab. Unlike every other tab this one ignores the selected period: the shortest range on offer
/// is a week, and a week cannot contain a cycle — the section would read as empty for anyone who had not
/// changed the range first. It describes the whole log instead, and says so on the card. That holds for a
/// hand-picked range too: an arbitrary fortnight is no better a container for a cycle than a preset one.
/// </summary>
public partial class CycleStatsViewModel : ObservableObject
{
    private readonly ICycleLogService _cycleLogService;
    private readonly IProfileService _profileService;
    private readonly ICorrelationService? _correlations;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotEmpty))]
    private bool _isEmpty = true;

    public bool IsNotEmpty => !IsEmpty;

    [ObservableProperty]
    private string _averageCycleText = "—";

    [ObservableProperty]
    private string _shortestCycleText = "—";

    [ObservableProperty]
    private string _longestCycleText = "—";

    [ObservableProperty]
    private string _averagePeriodText = "—";

    /// <summary>Names the base the averages stand on, the way the forecast card does.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBasis))]
    private string _basisText = string.Empty;

    public bool HasBasis => !string.IsNullOrEmpty(BasisText);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCycles))]
    private ObservableCollection<SleepBarChartItem> _cycleChartData = new();

    public bool HasCycles => CycleChartData.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSymptoms))]
    private ObservableCollection<CycleSymptomItemViewModel> _symptoms = new();

    public bool HasSymptoms => Symptoms.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCalendar))]
    private ObservableCollection<DateTime> _markedDates = new();

    /// <summary>The heatmap needs a stretch of history to say anything; below that it is just noise.</summary>
    public bool HasCalendar => MarkedDates.Count >= 5;

    [ObservableProperty]
    private DateTime _calendarStart = DateTime.Today.AddDays(-364);

    [ObservableProperty]
    private DateTime _calendarEnd = DateTime.Today;

    // ----- By part of the cycle (spec 24, B) -----

    private readonly Dictionary<CyclePartMetric, IReadOnlyList<CyclePartAverage>> _partAverages = new();
    private CyclePartMetric _partMetric = CyclePartMetric.Mood;
    private int _partCycleCount;
    private string _currencyCode = MoneyFormatter.FallbackCode;

    /// <summary>
    /// The numbers that can be compared across the cycle, as chips. Only those that have the days for
    /// it: a chip that opens an empty chart teaches nothing but distrust of the card.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasParts))]
    [NotifyPropertyChangedFor(nameof(HasPartMetricChoice))]
    private ObservableCollection<CyclePartMetricItem> _partMetrics = new();

    /// <summary>Whether the card is shown at all.</summary>
    public bool HasParts => PartMetrics.Count > 0;

    /// <summary>One number alone needs no switch.</summary>
    public bool HasPartMetricChoice => PartMetrics.Count > 1;

    /// <summary>Four bars, one for each part of the cycle, for the chosen number.</summary>
    [ObservableProperty]
    private ObservableCollection<SleepBarChartItem> _partChartData = new();

    [ObservableProperty]
    private double _partChartMax = 1;

    /// <summary>Says what the number over the bars is.</summary>
    [ObservableProperty]
    private string _partCaption = string.Empty;

    /// <summary>How many days each bar stands on, and how many cycles they came from.</summary>
    [ObservableProperty]
    private string _partBasisText = string.Empty;

    /// <summary>What a part of the cycle with too few days prints in place of a number.</summary>
    public const string TooFewDays = "—";

    /// <summary>
    /// How a cycle is cut and what the dash means. The two numbers in it come from the rule itself,
    /// so the sentence cannot go on saying "five days" after the rule has changed.
    /// </summary>
    public string PartHowNote => string.Format(
        CultureInfo.CurrentCulture,
        AppResources.CyclePartsHowNoteFormat,
        CyclePartCalculator.DaysBeforePeriod,
        CyclePartCalculator.MinDaysPerPart);

    /// <param name="correlations">
    /// Where the days behind the hypotheses come from. Without it the tab is what it was before
    /// spec 24 B: the card "by part of the cycle" stays hidden.
    /// </param>
    public CycleStatsViewModel(
        ICycleLogService cycleLogService,
        IProfileService profileService,
        ICorrelationService? correlations = null)
    {
        _cycleLogService = cycleLogService;
        _profileService = profileService;
        _correlations = correlations;
    }

    /// <summary>Whether the tab may be shown at all — same gate the rest of the feature honours.</summary>
    public async Task<bool> IsAvailableAsync()
    {
        var profile = await _profileService.GetUserProfileAsync();
        return profile?.IsCycleTrackingActive == true;
    }

    public async Task LoadDataAsync(StatsRange range)
    {
        IsBusy = true;
        try
        {
            var marked = await _cycleLogService.GetMarkedDatesAsync();
            var logs = await _cycleLogService.GetLogsAsync();

            var history = CycleForecastCalculator.BuildHistory(marked);
            var stats = CycleStatisticsCalculator.Compute(history, logs, DateTime.Today);

            IsEmpty = stats.IsEmpty;
            if (IsEmpty)
            {
                CycleChartData = new ObservableCollection<SleepBarChartItem>();
                Symptoms = new ObservableCollection<CycleSymptomItemViewModel>();
                MarkedDates = new ObservableCollection<DateTime>();
                BasisText = string.Empty;
                ShowParts(CyclePartDays.Empty, null);
                return;
            }

            await LoadPartsAsync(history);

            AverageCycleText = FormatDays(stats.AverageCycleLength);
            ShortestCycleText = FormatDays(stats.ShortestCycle);
            LongestCycleText = FormatDays(stats.LongestCycle);
            AveragePeriodText = stats.AveragePeriodLength.HasValue
                ? stats.AveragePeriodLength.Value.ToString("0.#", CultureInfo.CurrentCulture)
                : "—";

            BasisText = BuildBasis(stats);

            CycleChartData = new ObservableCollection<SleepBarChartItem>(
                stats.Cycles.Select(c => new SleepBarChartItem
                {
                    Label = c.Start.ToString("MMM", CultureInfo.CurrentCulture),
                    Value = c.Days
                }));

            Symptoms = new ObservableCollection<CycleSymptomItemViewModel>(
                stats.Symptoms.Select(s => new CycleSymptomItemViewModel
                {
                    Label = ResolveSymptom(s.Key),
                    CountText = s.Count.ToString(CultureInfo.CurrentCulture)
                }));

            MarkedDates = new ObservableCollection<DateTime>(stats.MarkedDates);
            CalendarEnd = DateTime.Today;
            CalendarStart = DateTime.Today.AddDays(-364);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Reads the days of the latest complete cycles and averages each number over the parts of the
    /// cycle. The days come from the correlation engine, so a bar here and a hypothesis on the mood
    /// tab read a day's mood, night or spending the same way.
    /// </summary>
    private async Task LoadPartsAsync(CycleHistory history)
    {
        var labelled = CyclePartCalculator.Label(history, CyclePartCalculator.ChartedCycles);
        if (_correlations is null || labelled.From is not DateTime from || labelled.To is not DateTime to)
        {
            ShowParts(CyclePartDays.Empty, null);
            return;
        }

        _currencyCode = (await _profileService.GetUserProfileAsync())?.GetEffectiveCurrencyCode()
                        ?? MoneyFormatter.FallbackCode;

        ShowParts(labelled, await _correlations.GetDailySeriesAsync(new StatsRange(from, to)));
    }

    private void ShowParts(CyclePartDays labelled, DailySeries? series)
    {
        _partAverages.Clear();
        _partCycleCount = labelled.CycleCount;

        if (series is not null)
        {
            Consider(CyclePartMetric.Mood, series.Mood);
            Consider(CyclePartMetric.Sleep, series.Factor(CorrelationService.Factors.SleepDuration));
            Consider(CyclePartMetric.Spending, series.Factor(CorrelationService.Factors.DailySpend));
            Consider(CyclePartMetric.Workouts, series.Factor(CorrelationService.Factors.WorkoutDone));
        }

        // The number she was looking at stays chosen across a reload while it still has its days.
        if (!_partAverages.ContainsKey(_partMetric))
        {
            _partMetric = _partAverages.Keys.OrderBy(m => m).FirstOrDefault();
        }

        PartMetrics = new ObservableCollection<CyclePartMetricItem>(
            _partAverages.Keys.OrderBy(m => m).Select(m => new CyclePartMetricItem
            {
                Metric = m,
                Name = MetricName(m),
                IsSelected = m == _partMetric
            }));

        ShowPartMetric();

        void Consider(CyclePartMetric metric, IReadOnlyDictionary<DateTime, double>? values)
        {
            var averages = CyclePartCalculator.Average(labelled, values);
            if (CyclePartCalculator.CanCompare(averages))
            {
                _partAverages[metric] = averages;
            }
        }
    }

    [RelayCommand]
    private void SelectPartMetric(CyclePartMetricItem? item)
    {
        if (item is null || !_partAverages.ContainsKey(item.Metric)) return;

        _partMetric = item.Metric;
        foreach (var chip in PartMetrics)
        {
            chip.IsSelected = chip.Metric == _partMetric;
        }

        ShowPartMetric();
    }

    private void ShowPartMetric()
    {
        if (!_partAverages.TryGetValue(_partMetric, out var averages))
        {
            PartChartData = new ObservableCollection<SleepBarChartItem>();
            PartChartMax = 1;
            PartCaption = string.Empty;
            PartBasisText = string.Empty;
            return;
        }

        var metric = _partMetric;
        var items = new List<SleepBarChartItem>();
        double highest = 0;

        foreach (var average in averages)
        {
            // A part with too few days prints a dash and draws no bar: a mean of two days is a
            // coincidence, and drawn beside a mean of thirty it would look like a finding.
            var enough = average.Days >= CyclePartCalculator.MinDaysPerPart;
            var shown = enough ? Shown(metric, average.Mean) : 0;
            highest = Math.Max(highest, shown);

            items.Add(new SleepBarChartItem
            {
                Label = PartName(average.Part),
                Value = shown,
                ValueText = enough ? ValueText(metric, shown) : TooFewDays
            });
        }

        PartChartMax = ChartMax(metric, highest);
        PartChartData = new ObservableCollection<SleepBarChartItem>(items);
        PartCaption = Caption(metric);
        PartBasisText = string.Format(
            CultureInfo.CurrentCulture,
            AppResources.CyclePartsBasisFormat,
            averages[0].Days, averages[1].Days, averages[2].Days, averages[3].Days,
            _partCycleCount);
    }

    /// <summary>
    /// The number as the card shows it. Mood is stored from −2 to +2, and a bar cannot be drawn
    /// below nothing, so it is moved to 1..5, which also reads the way a rating does. A workout is a
    /// yes or a no for a day, so its mean is the share of days, shown in percent.
    /// </summary>
    private static double Shown(CyclePartMetric metric, double mean) => metric switch
    {
        CyclePartMetric.Mood => mean + 3,
        CyclePartMetric.Workouts => mean * 100,
        _ => mean
    };

    private string ValueText(CyclePartMetric metric, double shown)
    {
        var culture = CultureInfo.CurrentCulture;
        return metric switch
        {
            // With its two decimals, as money is written everywhere in the app.
            CyclePartMetric.Spending => MoneyFormatter.Format((decimal)shown, _currencyCode),
            CyclePartMetric.Workouts => Math.Round(shown).ToString("0", culture) + "%",
            _ => shown.ToString("0.0", culture)
        };
    }

    /// <summary>
    /// The top of the chart. Mood has a scale with an end, so the bars are measured against it; the
    /// others are measured against the tallest bar with some air over it, never past 100 for a share.
    /// </summary>
    private static double ChartMax(CyclePartMetric metric, double highest) => metric switch
    {
        CyclePartMetric.Mood => 5,
        CyclePartMetric.Workouts => highest <= 0 ? 100 : Math.Min(100, highest * 1.25),
        _ => highest <= 0 ? 1 : highest * 1.25
    };

    private static string MetricName(CyclePartMetric metric) => metric switch
    {
        CyclePartMetric.Mood => AppResources.CyclePartsMetricMood,
        CyclePartMetric.Sleep => AppResources.CyclePartsMetricSleep,
        CyclePartMetric.Spending => AppResources.CyclePartsMetricSpending,
        _ => AppResources.CyclePartsMetricWorkouts
    };

    private static string Caption(CyclePartMetric metric) => metric switch
    {
        CyclePartMetric.Mood => AppResources.CyclePartsCaptionMood,
        CyclePartMetric.Sleep => AppResources.CyclePartsCaptionSleep,
        CyclePartMetric.Spending => AppResources.CyclePartsCaptionSpending,
        _ => AppResources.CyclePartsCaptionWorkouts
    };

    private static string PartName(CyclePart part) => part switch
    {
        CyclePart.Period => AppResources.CyclePartPeriod,
        CyclePart.AfterPeriod => AppResources.CyclePartAfter,
        CyclePart.Middle => AppResources.CyclePartMiddle,
        _ => AppResources.CyclePartBefore
    };

    private static string FormatDays(int? value) =>
        value.HasValue ? value.Value.ToString(CultureInfo.CurrentCulture) : "—";

    private static string BuildBasis(CycleStatistics stats)
    {
        if (stats.RecordedCycleCount == 0)
        {
            return AppResources.CycleStatsNoCompleteCycle;
        }

        var basis = string.Format(
            CultureInfo.CurrentCulture,
            AppResources.CycleStatsBasisFormat,
            stats.RecordedCycleCount);

        if (stats.DiscardedCycleCount > 0)
        {
            basis += " " + string.Format(
                CultureInfo.CurrentCulture,
                AppResources.CycleStatsDiscardedFormat,
                stats.DiscardedCycleCount);
        }

        return basis;
    }

    private static string ResolveSymptom(string key) =>
        AppResources.ResourceManager.GetString(key, AppResources.Culture ?? CultureInfo.CurrentUICulture) ?? key;
}
