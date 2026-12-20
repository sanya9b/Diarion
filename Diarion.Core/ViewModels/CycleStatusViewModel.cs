using System;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Diarion.Resources.Localization;
using Diarion.Services;

namespace Diarion.ViewModels;

/// <summary>
/// Resolves, for whichever day the diary is showing, the cycle day and — on today only — the words
/// about the next period. The health block renders both; the entry carries the day number, and the
/// calendar reads from here that tracking is on.
/// </summary>
public partial class CycleStatusViewModel : BaseViewModel
{
    private readonly ICycleLogService _cycleLogService;
    private readonly IProfileService _profileService;

    [ObservableProperty]
    private bool _isVisible;

    public string CycleDay { get; private set; } = string.Empty;

    /// <summary>
    /// The next period in words, for the health block (spec 24, A1): empty on every day but today, and
    /// on today too until the expected day is a week off or nearer. See <see cref="CycleOutlookCalculator"/>.
    /// </summary>
    public string Outlook { get; private set; } = string.Empty;

    public CycleStatusViewModel(ICycleLogService cycleLogService, IProfileService profileService)
    {
        _cycleLogService = cycleLogService;
        _profileService = profileService;
    }

    public async Task UpdateForDateAsync(DateTime date)
    {
        var profile = await _profileService.GetUserProfileAsync();
        if (profile?.IsCycleTrackingActive != true)
        {
            IsVisible = false;
            CycleDay = string.Empty;
            Outlook = string.Empty;
            return;
        }

        IsVisible = true;

        var today = DateTime.Today;
        var history = CycleForecastCalculator.BuildHistory(await _cycleLogService.GetMarkedDatesAsync());
        var forecast = CycleForecastCalculator.Describe(history, profile, date.Date, today);

        // Zero is "no such day": before the first recorded period, and on pause.
        CycleDay = forecast.IsAvailable && forecast.CycleDay > 0
            ? forecast.CycleDay.ToString(CultureInfo.CurrentCulture)
            : string.Empty;

        // The line is about now. On a past or a future day it would read as that day's news.
        Outlook = date.Date == today ? Describe(CycleOutlookCalculator.For(forecast, today)) : string.Empty;
    }

    private static string Describe(CycleOutlook outlook) => outlook.Kind switch
    {
        CycleOutlookKind.InDays => string.Format(CultureInfo.CurrentCulture, AppResources.CycleOutlookInDaysFormat, outlook.Days),
        CycleOutlookKind.Tomorrow => AppResources.CycleOutlookTomorrow,
        CycleOutlookKind.Today => AppResources.CycleOutlookToday,

        // "1 days ago" is not a sentence in either language, so the first late day has its own word.
        CycleOutlookKind.Late when outlook.Days == 1 => AppResources.CycleOutlookYesterday,
        CycleOutlookKind.Late => string.Format(CultureInfo.CurrentCulture, AppResources.CycleOutlookLateFormat, outlook.Days),
        _ => string.Empty
    };
}
