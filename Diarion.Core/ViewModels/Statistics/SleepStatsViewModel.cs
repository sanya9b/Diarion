using System;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Diarion.Models;
using Diarion.Services;
using Diarion.ViewModels;

namespace Diarion.ViewModels.Statistics;

public partial class SleepStatsViewModel : ObservableObject
{
    private readonly IStatisticsService _statisticsService;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotEmpty))]
    private bool _isEmpty = true;

    public bool IsNotEmpty => !IsEmpty;

    [ObservableProperty]
    private string _averageSleepDurationText = string.Empty;

    [ObservableProperty]
    private string _averageSleepQualityText = string.Empty;

    [ObservableProperty]
    private System.Collections.ObjectModel.ObservableCollection<SleepBarChartItem> _sleepChartData = new();

    /// <summary>Daily sleep hours for the KPI-tile sparkline; null marks a day with no sleep logged.</summary>
    [ObservableProperty]
    private System.Collections.ObjectModel.ObservableCollection<double?> _durationSparkline = new();

    /// <summary>Daily sleep quality for the KPI-tile sparkline; null marks a day with no quality logged.</summary>
    [ObservableProperty]
    private System.Collections.ObjectModel.ObservableCollection<double?> _qualitySparkline = new();

    public SleepStatsViewModel(IStatisticsService statisticsService)
    {
        _statisticsService = statisticsService;
    }

    public async Task LoadDataAsync(StatsRange range)
    {
        IsBusy = true;
        try
        {
            // As the day screen shows it: the nights Apple Health measured among the typed ones.
            var sleepStats = await _statisticsService.GetShownSleepStatisticsAsync(range);
            
            // Check if there's any actual sleep data > 0
            if (!sleepStats.DailyData.Any(x => x.Duration.TotalHours > 0))
            {
                IsEmpty = true;
                AverageSleepDurationText = "0h 0m";
                AverageSleepQualityText = $"0 / {DiaryEntry.MaxRating}";
                SleepChartData.Clear();
                DurationSparkline = new System.Collections.ObjectModel.ObservableCollection<double?>();
                QualitySparkline = new System.Collections.ObjectModel.ObservableCollection<double?>();
                return;
            }

            IsEmpty = false;
            AverageSleepDurationText = $"{sleepStats.AverageSleepDuration.Hours}h {sleepStats.AverageSleepDuration.Minutes}m";
            AverageSleepQualityText = $"{sleepStats.AverageSleepQuality:F1} / {DiaryEntry.MaxRating}";

            DurationSparkline = new System.Collections.ObjectModel.ObservableCollection<double?>(
                sleepStats.DailyData.Select(d => d.Duration.TotalHours > 0 ? (double?)d.Duration.TotalHours : null));
            QualitySparkline = new System.Collections.ObjectModel.ObservableCollection<double?>(
                sleepStats.DailyData.Select(d => d.Quality > 0 ? (double?)d.Quality : null));

            var sleepData = new System.Collections.ObjectModel.ObservableCollection<SleepBarChartItem>();
            
            // If less than 30 days, show daily. Else, group by week or month.
            var days = range.Normalized().Days;
            if (days <= 14)
            {
                foreach (var pt in sleepStats.DailyData)
                {
                    sleepData.Add(new SleepBarChartItem 
                    { 
                        Label = pt.Date.ToString("ddd", System.Globalization.CultureInfo.CurrentCulture), 
                        Value = pt.Duration.TotalHours 
                    });
                }
            }
            else
            {
                // Group by Week or Month
                int groupSize = days <= 90 ? 7 : 30;
                for (int i = 0; i < sleepStats.DailyData.Count; i += groupSize)
                {
                    var group = sleepStats.DailyData.Skip(i).Take(groupSize).ToList();
                    var avg = group.Any(x => x.Duration.TotalHours > 0) 
                        ? group.Where(x => x.Duration.TotalHours > 0).Average(x => x.Duration.TotalHours) 
                        : 0;
                    
                    string label = groupSize == 7 
                        ? $"W{i/7 + 1}" 
                        : group.First().Date.ToString("MMM", System.Globalization.CultureInfo.CurrentCulture);
                        
                    sleepData.Add(new SleepBarChartItem 
                    { 
                        Label = label, 
                        Value = avg 
                    });
                }
            }
            SleepChartData = sleepData;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
