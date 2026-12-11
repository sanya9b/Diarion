using System.Threading.Tasks;
using Diarion.Models;

namespace Diarion.Services;

public interface IStatisticsService
{
    /// <summary>
    /// The nights a person typed into the diary, and nothing else. This is what the snapshot for
    /// the cloud report is built from: what Apple Health measured never goes into it.
    /// </summary>
    Task<SleepStatistics> GetSleepStatisticsAsync(StatsRange range);

    /// <summary>
    /// Sleep as the day screen shows it (spec 23, D18 and D19): the typed nights, and for a day
    /// with nothing typed the night Apple Health measured, with the stars its score gives. For the
    /// person's own screens only.
    /// </summary>
    Task<SleepStatistics> GetShownSleepStatisticsAsync(StatsRange range);
    Task<MoodStatistics> GetMoodStatisticsAsync(StatsRange range);
    Task<TodoStatistics> GetTodoStatisticsAsync(StatsRange range);
    /// <summary>
    /// Finance figures for <paramref name="range"/>. <paramref name="accountId"/> null means every
    /// account; a value scopes the KPIs, the category donut and the trend to that one account and
    /// leaves the per-account breakdown empty.
    /// </summary>
    Task<FinanceStatistics> GetFinanceStatisticsAsync(StatsRange range, Guid? accountId = null);
}
