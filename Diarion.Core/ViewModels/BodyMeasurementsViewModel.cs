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
using Diarion.Services.Store;

namespace Diarion.ViewModels;

/// <summary>How a measurement is put into words: the name of what was measured, its unit, a value with its unit.</summary>
public static class BodyMeasurementTexts
{
    public static string Name(BodyMetric metric) => metric switch
    {
        BodyMetric.Weight => AppResources.BodyWeight,
        BodyMetric.Waist => AppResources.BodyWaist,
        BodyMetric.Hips => AppResources.BodyHips,
        _ => AppResources.BodyChest,
    };

    public static string Unit(BodyMetric metric)
        => metric == BodyMetric.Weight ? AppResources.BodyUnitKg : AppResources.BodyUnitCm;

    /// <summary>"Вага, кг": what stands over a field.</summary>
    public static string Label(BodyMetric metric) => $"{Name(metric)}, {Unit(metric)}";

    /// <summary>"61,4 кг". The space does not break: a unit alone on the next line reads as a slip.</summary>
    public static string WithUnit(double value, BodyMetric metric)
        => $"{BodyMeasurementRules.Format(value)}\u00A0{Unit(metric)}";

    /// <summary>"Вага 61,4 кг · Талія 72 см": what a day measured, only what it did measure.</summary>
    public static string Values(BodyMeasurement measurement)
        => string.Join(" · ", BodyMeasurementRules.Metrics
            .Select(metric => (metric, value: BodyMeasurementRules.ValueOf(measurement, metric)))
            .Where(pair => pair.value is not null)
            .Select(pair => $"{Name(pair.metric)} {WithUnit(pair.value!.Value, pair.metric)}"));

    /// <summary>"20 грудня 2026".</summary>
    public static string Day(DateTime day) => day.ToString("d MMMM yyyy", CultureInfo.CurrentCulture);
}

/// <summary>One field of the form. Empty is a valid answer: nothing here has to be filled in.</summary>
public partial class BodyMeasurementField : ObservableObject
{
    public BodyMeasurementField(BodyMetric metric)
    {
        Metric = metric;
        Label = BodyMeasurementTexts.Label(metric);
    }

    public BodyMetric Metric { get; }

    public string Label { get; }

    [ObservableProperty]
    private string _text = string.Empty;
}

/// <summary>One day of the history.</summary>
public class BodyMeasurementRow
{
    public BodyMeasurementRow(BodyMeasurement measurement)
    {
        Date = measurement.Date;
        DateText = BodyMeasurementTexts.Day(measurement.Date);
        ValuesText = BodyMeasurementTexts.Values(measurement);
    }

    public DateTime Date { get; }

    public string DateText { get; }

    public string ValuesText { get; }
}

/// <summary>One of the measured things the chart can show.</summary>
public partial class BodyMetricChip : ObservableObject
{
    public BodyMetricChip(BodyMetric metric)
    {
        Metric = metric;
        Name = BodyMeasurementTexts.Name(metric);
    }

    public BodyMetric Metric { get; }

    public string Name { get; }

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>
/// The body measurements screen (spec 24, step D): a form for one day, a chart of one measured thing
/// at a time and the history by dates. Nothing is mandatory (the owner's word, 2026-12-20): any one
/// field makes a measurement, and the screen has no goals, no "ideal" and no verdicts.
/// </summary>
public partial class BodyMeasurementsViewModel : BaseViewModel
{
    /// <summary>A line needs two points: with fewer the chart of that thing is not offered.</summary>
    public const int MinChartPoints = 2;

    private readonly IBodyMeasurementService _measurements;
    private readonly IDialogService _dialogs;

    private IReadOnlyList<BodyMeasurement> _all = Array.Empty<BodyMeasurement>();

    /// <summary>What the person chose to see on the chart; until then the first thing that has a line.</summary>
    private BodyMetric? _chosenMetric;

    /// <summary>The form has been filled from the database once: a reload after that leaves typed text alone.</summary>
    private bool _isFormShown;

    public BodyMeasurementsViewModel(IBodyMeasurementService measurements, IDialogService dialogs)
    {
        _measurements = measurements;
        _dialogs = dialogs;
        Title = AppResources.BodyTitle;
        Fields = BodyMeasurementRules.Metrics.Select(metric => new BodyMeasurementField(metric)).ToList();
    }

    public IReadOnlyList<BodyMeasurementField> Fields { get; }

    public ObservableCollection<BodyMeasurementRow> History { get; } = new();

    public ObservableCollection<BodyMetricChip> ChartMetrics { get; } = new();

    [ObservableProperty]
    private DateTime _date = DateTime.Today;

    /// <summary>The chosen day already has a measurement: the form shows it, saving replaces it, it can be deleted.</summary>
    [ObservableProperty]
    private bool _isDayMeasured;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationMessage))]
    private string _validationMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHistoryEmpty))]
    private bool _hasHistory;

    [ObservableProperty]
    private bool _hasChart;

    [ObservableProperty]
    private IReadOnlyList<MoodTrendPoint> _chartPoints = Array.Empty<MoodTrendPoint>();

    [ObservableProperty]
    private double _chartMin;

    [ObservableProperty]
    private double _chartMax = 1;

    [ObservableProperty]
    private string _chartLatestText = string.Empty;

    [ObservableProperty]
    private string _chartChangeText = string.Empty;

    public bool HasValidationMessage => !string.IsNullOrWhiteSpace(ValidationMessage);

    public bool IsHistoryEmpty => !HasHistory;

    /// <summary>A measurement is of a day that has come.</summary>
    public DateTime MaxDate => DateTime.Today;

    public async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            await RefreshAsync();

            // Once: the page appears again when the app comes back from the background, and what was
            // typed and not yet saved has to be still there.
            if (!_isFormShown)
            {
                _isFormShown = true;
                ShowDay(Date);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    partial void OnDateChanged(DateTime value)
    {
        if (_isFormShown) ShowDay(value);
    }

    /// <summary>A day of the history, tapped: the form takes it, to be changed or deleted.</summary>
    [RelayCommand]
    private void ShowRow(BodyMeasurementRow? row)
    {
        if (row is null) return;

        if (Date.Date == row.Date) ShowDay(row.Date);
        else Date = row.Date;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        var measurement = new BodyMeasurement { Id = BodyMeasurement.KeyOf(Date) };
        foreach (var field in Fields)
        {
            if (!BodyMeasurementRules.TryRead(field.Text, field.Metric, out var value))
            {
                ValidationMessage = InvalidMessage(field.Metric);
                return;
            }

            BodyMeasurementRules.Set(measurement, field.Metric, value);
        }

        // Any one value is a measurement; none at all is not one, and is not saved as one.
        if (measurement.IsEmpty)
        {
            ValidationMessage = AppResources.BodyNothingTyped;
            return;
        }

        ValidationMessage = string.Empty;
        if (!await WriteGate.TryAsync(() => _measurements.SaveAsync(measurement))) return;

        await RefreshAsync();
        ShowDay(measurement.Date);
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (!IsDayMeasured) return;

        var day = Date.Date;
        var confirm = await _dialogs.ShowConfirmationAsync(
            AppResources.BodyDeleteConfirmTitle,
            string.Format(AppResources.BodyDeleteConfirmMessageFormat, BodyMeasurementTexts.Day(day)),
            AppResources.DeleteConfirmYes,
            AppResources.DeleteConfirmNo);
        if (!confirm) return;

        if (!await WriteGate.TryAsync(() => _measurements.DeleteAsync(day))) return;

        await RefreshAsync();
        ShowDay(day);
    }

    [RelayCommand]
    private void ChooseMetric(BodyMetricChip? chip)
    {
        if (chip is null) return;

        _chosenMetric = chip.Metric;
        RebuildChart();
    }

    private async Task RefreshAsync()
    {
        _all = await _measurements.GetAllAsync();

        History.Clear();
        foreach (var measurement in _all.OrderByDescending(m => m.Id))
        {
            History.Add(new BodyMeasurementRow(measurement));
        }

        HasHistory = History.Count > 0;
        RebuildChart();
    }

    /// <summary>
    /// Puts a day into the form. A day that has a measurement shows it. A day that has none empties
    /// the form only when the form was showing another day's measurement: numbers typed before the
    /// date was chosen are the person's and stay.
    /// </summary>
    private void ShowDay(DateTime day)
    {
        var key = BodyMeasurement.KeyOf(day);
        var kept = _all.FirstOrDefault(m => m.Id == key);
        var wasShowingAMeasurement = IsDayMeasured;

        if (kept is not null)
        {
            foreach (var field in Fields)
            {
                field.Text = BodyMeasurementRules.ValueOf(kept, field.Metric) is { } value
                    ? BodyMeasurementRules.Format(value)
                    : string.Empty;
            }
        }
        else if (wasShowingAMeasurement)
        {
            foreach (var field in Fields) field.Text = string.Empty;
        }

        IsDayMeasured = kept is not null;
        ValidationMessage = string.Empty;
    }

    private void RebuildChart()
    {
        var series = BodyMeasurementRules.Metrics.ToDictionary(
            metric => metric,
            metric => _all
                .Where(m => BodyMeasurementRules.ValueOf(m, metric) is not null)
                .OrderBy(m => m.Id)
                .Select(m => (m.Date, Value: BodyMeasurementRules.ValueOf(m, metric)!.Value))
                .ToList());

        var drawable = BodyMeasurementRules.Metrics.Where(metric => series[metric].Count >= MinChartPoints).ToList();
        if (drawable.Count == 0)
        {
            ChartMetrics.Clear();
            HasChart = false;
            ChartPoints = Array.Empty<MoodTrendPoint>();
            ChartLatestText = string.Empty;
            ChartChangeText = string.Empty;
            return;
        }

        var shown = _chosenMetric is { } chosen && drawable.Contains(chosen) ? chosen : drawable[0];

        // The chips are replaced only when the set of them changed: a tap on one must not flicker the row.
        if (!ChartMetrics.Select(chip => chip.Metric).SequenceEqual(drawable))
        {
            ChartMetrics.Clear();
            foreach (var metric in drawable) ChartMetrics.Add(new BodyMetricChip(metric));
        }

        foreach (var chip in ChartMetrics) chip.IsSelected = chip.Metric == shown;

        var points = series[shown];
        var min = points.Min(p => p.Value);
        var max = points.Max(p => p.Value);

        // Room above and below, so that the highest point is not on the edge and a flat run is a line
        // in the middle, not on the floor.
        var room = Math.Max((max - min) * 0.15, 0.5);
        ChartMin = min - room;
        ChartMax = max + room;
        ChartPoints = points
            .Select(p => new MoodTrendPoint { Date = p.Date, Valence = p.Value, HasData = true })
            .ToList();

        var first = points[0];
        var last = points[^1];
        ChartLatestText = string.Format(
            AppResources.BodyChartLatestFormat,
            BodyMeasurementTexts.WithUnit(last.Value, shown),
            BodyMeasurementTexts.Day(last.Date));

        // The difference is arithmetic and is said as such: no colour, no "better" and no "worse".
        var change = Math.Round(last.Value - first.Value, 1);
        ChartChangeText = change == 0
            ? string.Format(AppResources.BodyChartNoChangeFormat, BodyMeasurementTexts.Day(first.Date))
            : string.Format(
                AppResources.BodyChartChangeFormat,
                BodyMeasurementTexts.Day(first.Date),
                (change > 0 ? "+" : "−") + BodyMeasurementTexts.WithUnit(Math.Abs(change), shown));

        HasChart = true;
    }

    private static string InvalidMessage(BodyMetric metric)
    {
        var (min, max) = metric == BodyMetric.Weight
            ? (BodyMeasurementRules.MinWeightKg, BodyMeasurementRules.MaxWeightKg)
            : (BodyMeasurementRules.MinGirthCm, BodyMeasurementRules.MaxGirthCm);

        return string.Format(
            AppResources.BodyInvalidFormat,
            BodyMeasurementTexts.Name(metric),
            BodyMeasurementRules.Format(min),
            BodyMeasurementTexts.WithUnit(max, metric));
    }
}
