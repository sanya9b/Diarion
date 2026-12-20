using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services.Workouts;
using Diarion.ViewModels.Workouts;

namespace Diarion.ViewModels.Statistics;

/// <summary>
/// The workouts tab of the statistics screen (spec 22, D9, R12): how many workouts the window holds
/// and how many minutes, both drawn across the window, and how the sessions felt.
/// <para>
/// Under the charts stand the marks and the history (the owner's word of 2026-12-09: the history
/// leaves the module's own screen, which was overloaded, for this tab). The marks are of all time,
/// whatever the window; the history is the sessions of the window, by month, the latest first.
/// </para>
/// </summary>
public partial class WorkoutStatsViewModel : ObservableObject
{
    // The ratings are a scale of load, so they wear the three accents the planner gives to low,
    // medium and high priority. The palette cannot be told apart by hue alone: the legend beside the
    // ring names every slice and prints its number.
    private const string EasyColor = "#8FA083";
    private const string JustRightColor = "#C9985A";
    private const string HardColor = "#C26D53";

    /// <summary>Past this many bars every second label is dropped, or neighbours print over each other.</summary>
    private const int MaxBarsWithEveryLabel = 7;

    /// <summary>A weekly average over less than two weeks is one week's number said twice.</summary>
    private const int MinDaysForWeeklyAverage = 14;

    /// <summary>
    /// How many sessions the history lists before it asks: a year's window of a person who trains
    /// every other day is two hundred rows on a screen that is opened for its charts.
    /// </summary>
    public const int HistoryRowsAtFirst = 20;

    private readonly IWorkoutService _workouts;
    private readonly TimeProvider _time;
    private readonly IWorkoutLoadService _loads;
    private IReadOnlyList<WorkoutHistoryMonth> _months = [];

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotEmpty))]
    private bool _isEmpty = true;

    public bool IsNotEmpty => !IsEmpty;

    /// <summary>How many workouts were done in the window.</summary>
    [ObservableProperty]
    private string _sessionsText = string.Empty;

    /// <summary>"2.5 a week", once the window is long enough for an average to mean something; empty before.</summary>
    [ObservableProperty]
    private string _perWeekText = string.Empty;

    /// <summary>The minutes of the window, pauses left out.</summary>
    [ObservableProperty]
    private string _minutesText = string.Empty;

    /// <summary>"7:40 on average": the length of one workout.</summary>
    [ObservableProperty]
    private string _averageLengthText = string.Empty;

    /// <summary>"By day", "By week" or "By month": what one bar of the two charts spans.</summary>
    [ObservableProperty]
    private string _barsCaption = string.Empty;

    [ObservableProperty]
    private ObservableCollection<SleepBarChartItem> _sessionBars = new();

    /// <summary>The tallest bar of <see cref="SessionBars"/>; the chart scales to it.</summary>
    [ObservableProperty]
    private double _sessionBarsPeak = 1;

    [ObservableProperty]
    private ObservableCollection<SleepBarChartItem> _minuteBars = new();

    [ObservableProperty]
    private double _minuteBarsPeak = 1;

    /// <summary>Easy, just right, hard: always the three, in that order, so each keeps its place.</summary>
    [ObservableProperty]
    private ObservableCollection<WorkoutRatingChartItem> _ratings = new();

    /// <summary>The ring is shown once at least one session of the window was rated.</summary>
    [ObservableProperty]
    private bool _hasRatings;

    /// <summary>How many sessions were rated: the number in the middle of the ring.</summary>
    [ObservableProperty]
    private string _ratedText = string.Empty;

    /// <summary>"Not rated: 2", when some sessions were left without an answer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnratedText))]
    private string _unratedText = string.Empty;

    public bool HasUnratedText => UnratedText.Length > 0;

    /// <summary>The marks (spec 22, "Досягнення"): the earned ones and how far the others are. Of all time, not of the window.</summary>
    [ObservableProperty]
    private ObservableCollection<WorkoutMarkRow> _marks = new();

    /// <summary>"2 of 8": how many of the marks are earned.</summary>
    [ObservableProperty]
    private string _marksText = string.Empty;

    /// <summary>The marks are shown to a person who has done a workout: before the first one they are a row of empty rings.</summary>
    [ObservableProperty]
    private bool _hasMarks;

    /// <summary>
    /// The sessions of the window, by month, the latest first; at first the latest months only
    /// (see <see cref="HistoryRowsAtFirst"/>). A session done with weights lists them under its line.
    /// </summary>
    [ObservableProperty]
    private ObservableCollection<WorkoutHistoryMonth> _history = new();

    [ObservableProperty]
    private bool _hasHistory;

    /// <summary>"Show all (64)" while some months of the window are not listed; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMoreHistory))]
    private string _moreHistoryText = string.Empty;

    public bool HasMoreHistory => MoreHistoryText.Length > 0;

    public WorkoutStatsViewModel(IWorkoutService workouts, TimeProvider time, IWorkoutLoadService loads)
    {
        _workouts = workouts;
        _time = time;
        _loads = loads;
    }

    public async Task LoadDataAsync(StatsRange range)
    {
        IsBusy = true;
        try
        {
            range = range.Normalized();
            var sessions = await _workouts.GetSessionsAsync(range.Start, range.End) ?? new();
            Show(WorkoutStatisticsCalculator.Of(sessions, range));

            // The weights are few and read whole; a window without a session asks for none.
            List<WorkoutLoadRecord> loads = sessions.Count == 0 ? [] : await _loads.GetAllAsync() ?? [];
            _months = WorkoutHistory.Months(sessions, loads);
            ShowHistory(all: false);

            ShowMarks(await _workouts.GetOverviewAsync(_time.GetLocalNow().Date));
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>The whole history of the window, at the person's asking.</summary>
    [RelayCommand]
    private void ShowAllHistory() => ShowHistory(all: true);

    private void Show(WorkoutStatistics stats)
    {
        var culture = CultureInfo.CurrentCulture;

        if (stats.Sessions == 0)
        {
            IsEmpty = true;
            SessionsText = "0";
            MinutesText = "0";
            PerWeekText = string.Empty;
            AverageLengthText = string.Empty;
            BarsCaption = string.Empty;
            SessionBars = new ObservableCollection<SleepBarChartItem>();
            MinuteBars = new ObservableCollection<SleepBarChartItem>();
            SessionBarsPeak = 1;
            MinuteBarsPeak = 1;
            Ratings = new ObservableCollection<WorkoutRatingChartItem>();
            HasRatings = false;
            RatedText = string.Empty;
            UnratedText = string.Empty;
            return;
        }

        IsEmpty = false;

        SessionsText = stats.Sessions.ToString(culture);
        PerWeekText = stats.Range.Days >= MinDaysForWeeklyAverage
            ? string.Format(culture, AppResources.StatsWorkoutsPerWeekFormat,
                (stats.Sessions * 7.0 / stats.Range.Days).ToString("0.#", culture))
            : string.Empty;

        MinutesText = WorkoutStatisticsCalculator.WholeMinutes(stats.ActiveSeconds).ToString(culture);
        AverageLengthText = string.Format(culture, AppResources.StatsWorkoutAverageFormat,
            WorkoutText.Clock((double)stats.ActiveSeconds / stats.Sessions));

        BarsCaption = stats.Unit switch
        {
            WorkoutStatsUnit.Day => AppResources.StatsTrendByDay,
            WorkoutStatsUnit.Week => AppResources.StatsTrendByWeek,
            _ => AppResources.StatsTrendByMonth
        };

        var sessionBars = new ObservableCollection<SleepBarChartItem>();
        var minuteBars = new ObservableCollection<SleepBarChartItem>();
        for (var i = 0; i < stats.Buckets.Count; i++)
        {
            var bucket = stats.Buckets[i];
            var label = LabelOf(bucket, stats.Unit, i, stats.Buckets.Count, culture);
            sessionBars.Add(new SleepBarChartItem { Label = label, Value = bucket.Sessions });
            // Whole minutes, as on the tile above: two numbers for one thing on one screen must agree.
            minuteBars.Add(new SleepBarChartItem { Label = label, Value = WorkoutStatisticsCalculator.WholeMinutes(bucket.ActiveSeconds) });
        }

        // The peaks first: a chart redraws when its bars are replaced, and it must find its scale there.
        SessionBarsPeak = Math.Max(1, sessionBars.Max(bar => bar.Value));
        MinuteBarsPeak = Math.Max(1, minuteBars.Max(bar => bar.Value));
        SessionBars = sessionBars;
        MinuteBars = minuteBars;

        ShowRatings(stats, culture);
    }

    private void ShowRatings(WorkoutStatistics stats, CultureInfo culture)
    {
        var rated = stats.Rated;

        Ratings = new ObservableCollection<WorkoutRatingChartItem>
        {
            Slice(WorkoutRating.Easy, stats.Easy, rated, EasyColor),
            Slice(WorkoutRating.JustRight, stats.JustRight, rated, JustRightColor),
            Slice(WorkoutRating.Hard, stats.Hard, rated, HardColor)
        };
        HasRatings = rated > 0;
        RatedText = rated > 0 ? rated.ToString(culture) : string.Empty;

        var unrated = stats.Sessions - rated;
        UnratedText = rated > 0 && unrated > 0
            ? string.Format(culture, AppResources.StatsWorkoutUnratedFormat, unrated)
            : string.Empty;
    }

    /// <summary>
    /// The history of the window. At first whole months from the latest back, until the rows listed
    /// reach <see cref="HistoryRowsAtFirst"/>: a month cut in the middle would say "3 · 24 min"
    /// over two rows. The rest comes at the person's asking.
    /// </summary>
    private void ShowHistory(bool all)
    {
        var total = _months.Sum(month => month.Rows.Count);
        var shown = new ObservableCollection<WorkoutHistoryMonth>();
        var rows = 0;
        foreach (var month in _months)
        {
            if (!all && rows >= HistoryRowsAtFirst) break;

            shown.Add(month);
            rows += month.Rows.Count;
        }

        History = shown;
        HasHistory = shown.Count > 0;
        MoreHistoryText = rows < total
            ? string.Format(AppResources.Culture ?? CultureInfo.CurrentCulture, AppResources.StatsWorkoutHistoryShowAllFormat, total)
            : string.Empty;
    }

    private void ShowMarks(WorkoutOverview? overview)
    {
        var marks = WorkoutHistory.Marks(overview?.Achievements ?? []);
        Marks = new ObservableCollection<WorkoutMarkRow>(marks);
        MarksText = string.Format(
            AppResources.Culture ?? CultureInfo.CurrentCulture,
            AppResources.WorkoutMarksProgressFormat, marks.Count(mark => mark.IsEarned), marks.Count);
        HasMarks = marks.Count > 0 && (overview?.SessionsDone ?? 0) > 0;
    }

    private static WorkoutRatingChartItem Slice(WorkoutRating rating, int count, int rated, string colorHex) => new()
    {
        Name = WorkoutText.RatingName(rating),
        Count = count,
        Percentage = rated > 0 ? (double)count / rated : 0,
        Color = Microsoft.Maui.Graphics.Color.FromArgb(colorHex)
    };

    /// <summary>
    /// What stands under a bar: the weekday of a day, the first day of a week, the month. A long row
    /// of bars keeps every second label, counted from the last bar, which is the one next to today.
    /// </summary>
    private static string LabelOf(WorkoutStatsBucket bucket, WorkoutStatsUnit unit, int index, int count, CultureInfo culture)
    {
        if (unit != WorkoutStatsUnit.Day && count > MaxBarsWithEveryLabel && (count - 1 - index) % 2 != 0)
        {
            return string.Empty;
        }

        return unit switch
        {
            WorkoutStatsUnit.Day => bucket.Start.ToString("ddd", culture),
            WorkoutStatsUnit.Week => bucket.Start.ToString("d.MM", culture),
            _ => bucket.Start.ToString("MMM", culture)
        };
    }
}
