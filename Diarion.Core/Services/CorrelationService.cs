using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Services.Health;
using Diarion.Services.Workouts;

namespace Diarion.Services;

/// <summary>
/// Computes Pearson correlations between daily mood (valence, and separately energy) and daily
/// factors, fully on-device.
/// <para>
/// This is the one place where keeping eight domains in a single app pays for itself: sleep, cycle,
/// habits, meals, money and tasks are all measured against the same mood series, which no
/// single-purpose competitor can do because it only holds one of them.
/// </para>
/// <para>
/// Breadth is also the danger. Testing many factors at p &lt; 0.05 manufactures a false positive on
/// most days, so every pass is corrected with Benjamini-Hochberg and the dots the user sees come from
/// the adjusted value. Only associations backed by at least <see cref="MinSampleSize"/> paired days
/// are reported at all.
/// </para>
/// </summary>
public class CorrelationService : ICorrelationService
{
    public const int MinSampleSize = 14;

    /// <summary>Factor keys, so the service and its consumers cannot disagree about spelling.</summary>
    public static class Factors
    {
        public const string SleepDuration = "SleepDuration";
        public const string SleepQuality = "SleepQuality";
        public const string CyclePeriodDay = "CyclePeriodDay";
        public const string CycleSymptomLoad = "CycleSymptomLoad";

        /// <summary>Whether the day was one of the last days before a recorded period (spec 24, B).</summary>
        public const string CyclePrePeriodDay = "CyclePrePeriodDay";

        public const string HabitCompletion = "HabitCompletion";
        public const string MealsLogged = "MealsLogged";
        public const string TaskCompletion = "TaskCompletion";
        public const string DailySpend = "DailySpend";

        /// <summary>Whether the day had a workout (spec 22, D9).</summary>
        public const string WorkoutDone = "WorkoutDone";

        /// <summary>How long the day's workouts were, on the days that had one.</summary>
        public const string WorkoutMinutes = "WorkoutMinutes";

        /// <summary>Steps of the day, as Apple Health counted them (spec 23, D7).</summary>
        public const string Steps = "Steps";

        /// <summary>
        /// Whether a factor is counted from the cycle record. Asked by what is built to leave the
        /// device: with the cycle switched off there, a coefficient about it must stay home too.
        /// </summary>
        public static bool IsCycle(string? key) =>
            key is CyclePeriodDay or CycleSymptomLoad or CyclePrePeriodDay;
    }

    private readonly IDiaryService _diaryService;
    private readonly ICycleLogService _cycleLogService;
    private readonly IProfileService _profileService;
    private readonly ITodoService _todoService;
    private readonly IFinanceService _financeService;
    private readonly IWorkoutService _workoutService;
    private readonly IHealthDayStore? _healthDays;
    private CorrelationService? _diaryOnly;

    /// <param name="healthDays">
    /// The days Apple Health gave (spec 23). Without it the engine sees the diary alone, which is
    /// how it worked before that spec and how <see cref="DiaryOnly"/> works still.
    /// </param>
    public CorrelationService(
        IDiaryService diaryService,
        ICycleLogService cycleLogService,
        IProfileService profileService,
        ITodoService todoService,
        IFinanceService financeService,
        IWorkoutService workoutService,
        IHealthDayStore? healthDays = null)
    {
        _healthDays = healthDays;
        _diaryService = diaryService;
        _cycleLogService = cycleLogService;
        _profileService = profileService;
        _todoService = todoService;
        _financeService = financeService;
        _workoutService = workoutService;
    }

    public ICorrelationService DiaryOnly => _healthDays is null
        ? this
        : _diaryOnly ??= new CorrelationService(
            _diaryService, _cycleLogService, _profileService, _todoService, _financeService, _workoutService);

    /// <summary>
    /// Loads the mood series and every factor series for the window. Shared by the correlation pass
    /// and the readiness check so the two can never disagree about how much data there is.
    /// </summary>
    /// <remarks>
    /// <paramref name="axis"/> only changes which number each mood day carries. The set of days is
    /// the same for both axes — a day either has observations or it does not — which is why
    /// readiness can be reported once and why the two passes always test the same factors.
    /// </remarks>
    private async Task<(Dictionary<DateTime, double> Mood, List<(string Key, Dictionary<DateTime, double> Values)> Factors)>
        BuildSeriesAsync(StatsRange range, int lagDays, MoodAxis axis = MoodAxis.Valence)
    {
        // Fetch enough history to pair each factor day with a mood day `lagDays` later.
        var start = range.Start.AddDays(-lagDays);
        var entries = (await _diaryService.GetDiaryEntriesForStatsAsync(start, range.End)).ToList();

        var moodByDate = new Dictionary<DateTime, double>();
        foreach (var e in entries)
        {
            // Day-keyed, so this does not add samples — it makes each day's value the mean of the
            // hours actually logged instead of a single snapshot.
            if (MoodAggregate.HasAny(e.Emotion, e.HourlyMood))
            {
                moodByDate[e.Date.Date] = axis == MoodAxis.Energy
                    ? MoodAggregate.Energy(e.Emotion, e.HourlyMood)
                    : MoodAggregate.Valence(e.Emotion, e.HourlyMood);
            }
        }

        var factors = BuildDiaryFactors(entries);
        factors.AddRange(await BuildCycleFactorsAsync(start, range.End));
        factors.AddRange(await BuildTaskFactorAsync(start, range.End));
        factors.AddRange(await BuildSpendFactorAsync(start, range.End));
        factors.AddRange(await BuildWorkoutFactorsAsync(start, range.End));
        await AddHealthAsync(factors, entries, start, range.End);

        return (moodByDate, factors);
    }

    /// <summary>Days where this factor and a mood were both recorded, after applying the lag.</summary>
    private static (List<double> Xs, List<double> Ys) Pair(
        Dictionary<DateTime, double> values,
        Dictionary<DateTime, double> mood,
        int lagDays)
    {
        var xs = new List<double>();
        var ys = new List<double>();

        foreach (var kv in values)
        {
            if (mood.TryGetValue(kv.Key.AddDays(lagDays), out var m))
            {
                xs.Add(kv.Value);
                ys.Add(m);
            }
        }

        return (xs, ys);
    }

    public async Task<CorrelationReadiness> GetReadinessAsync(StatsRange range, int lagDays = 0)
    {
        range = range.Normalized();
        lagDays = Math.Max(0, lagDays);

        var (moodByDate, factors) = await BuildSeriesAsync(range, lagDays);

        // The best any single factor manages, because one factor clearing the bar is enough to show
        // a first insight.
        //
        // The key travels with the count so a screen can name what to log. A tie keeps the earlier
        // factor: the series are built sleep first, and sleep is the cheapest pair a hint can ask for.
        var best = 0;
        string? bestKey = null;
        foreach (var (key, values) in factors)
        {
            var (xs, _) = Pair(values, moodByDate, lagDays);
            if (xs.Count > best)
            {
                best = xs.Count;
                bestKey = key;
            }
        }

        return new CorrelationReadiness(best, MinSampleSize, bestKey);
    }

    public async Task<DailySeries> GetDailySeriesAsync(StatsRange range)
    {
        range = range.Normalized();

        var (moodByDate, factors) = await BuildSeriesAsync(range, lagDays: 0);

        var byKey = new Dictionary<string, IReadOnlyDictionary<DateTime, double>>();
        foreach (var (key, values) in factors)
        {
            byKey[key] = values;
        }

        return new DailySeries(moodByDate, byKey);
    }

    public Task<IReadOnlyList<MoodCorrelation>> GetMoodCorrelationsAsync(StatsRange range, int lagDays = 0) =>
        ComputeAsync(range, lagDays, MoodAxis.Valence);

    public Task<IReadOnlyList<MoodCorrelation>> GetEnergyCorrelationsAsync(StatsRange range, int lagDays = 0) =>
        ComputeAsync(range, lagDays, MoodAxis.Energy);

    /// <summary>
    /// One pass, one axis, one Benjamini-Hochberg family. Each public entry point calls this
    /// separately on purpose: the correction below spans only the hypotheses of this call.
    /// </summary>
    private async Task<IReadOnlyList<MoodCorrelation>> ComputeAsync(StatsRange range, int lagDays, MoodAxis axis)
    {
        range = range.Normalized();
        lagDays = Math.Max(0, lagDays);

        var (moodByDate, factors) = await BuildSeriesAsync(range, lagDays, axis);

        var candidates = new List<MoodCorrelation>();
        foreach (var (key, values) in factors)
        {
            var (xs, ys) = Pair(values, moodByDate, lagDays);

            if (xs.Count < MinSampleSize)
            {
                continue;
            }

            var r = CorrelationStatistics.Pearson(xs, ys);
            candidates.Add(new MoodCorrelation
            {
                FactorKey = key,
                Axis = axis,
                Coefficient = r,
                SampleSize = xs.Count,
                LagDays = lagDays,
                Strength = ToStrength(r),
                PValue = CorrelationStatistics.PValue(r, xs.Count)
            });
        }

        // Correction spans exactly the factors that had enough data to be tested. Including the ones
        // that were skipped would penalise findings for tests that never ran.
        var adjusted = CorrelationStatistics.BenjaminiHochberg(candidates.Select(c => c.PValue).ToList());
        for (var i = 0; i < candidates.Count; i++)
        {
            candidates[i].AdjustedPValue = adjusted[i];
            candidates[i].Confidence = CorrelationStatistics.ConfidenceDots(adjusted[i]);
        }

        return candidates.OrderByDescending(c => Math.Abs(c.Coefficient)).ToList();
    }

    /// <summary>
    /// Factors that come straight off the diary entries already loaded. Each series only carries the
    /// days that actually recorded the thing — a day with no habits configured is not a day with zero
    /// habits done, and treating it as one would drag every coefficient toward nothing.
    /// </summary>
    private static List<(string Key, Dictionary<DateTime, double> Values)> BuildDiaryFactors(
        IReadOnlyList<DiaryEntryStatsDto> entries)
    {
        var sleepDuration = new Dictionary<DateTime, double>();
        var sleepQuality = new Dictionary<DateTime, double>();
        var habitCompletion = new Dictionary<DateTime, double>();
        var mealsLogged = new Dictionary<DateTime, double>();

        foreach (var e in entries)
        {
            var d = e.Date.Date;

            if (e.HasSleepStart && e.HasSleepEnd)
            {
                sleepDuration[d] = SleepHours(e.SleepStart!.Value, e.SleepEnd!.Value);
            }

            if (e.SleepQuality > 0)
            {
                sleepQuality[d] = e.SleepQuality;
            }

            if (e.HabitCompletion is { } completion)
            {
                habitCompletion[d] = completion;
            }

            if (e.MealsLogged > 0)
            {
                // Zero is ambiguous — it means both "ate nothing" and "did not fill this in" — so days
                // without a single meal ticked stay out rather than being counted as fasting.
                mealsLogged[d] = e.MealsLogged;
            }
        }

        return new List<(string, Dictionary<DateTime, double>)>
        {
            (Factors.SleepDuration, sleepDuration),
            (Factors.SleepQuality, sleepQuality),
            (Factors.HabitCompletion, habitCompletion),
            (Factors.MealsLogged, mealsLogged),
        };
    }

    /// <summary>
    /// Share of the day's planned tasks that got done. Only days that had at least one task count —
    /// a day with nothing planned has no completion rate, and scoring it zero would say the user
    /// failed at something they never set out to do.
    /// </summary>
    private async Task<List<(string Key, Dictionary<DateTime, double> Values)>> BuildTaskFactorAsync(DateTime start, DateTime end)
    {
        var todos = (await _todoService.GetTodosForStatsAsync(start, end)).ToList();
        if (todos.Count == 0)
        {
            return new List<(string, Dictionary<DateTime, double>)>();
        }

        var byDate = todos
            .GroupBy(t => t.TargetDate.Date)
            .ToDictionary(g => g.Key, g => (double)g.Count(t => t.IsCompleted) / g.Count());

        return new List<(string, Dictionary<DateTime, double>)>
        {
            (Factors.TaskCompletion, byDate),
        };
    }

    /// <summary>
    /// Money spent per day. Unlike the other factors a day with no rows is a real zero, so the series
    /// is filled in — but only from the first transaction the user ever recorded. Padding zeros back
    /// before that would invent frugal days out of days when the feature was simply unused.
    /// </summary>
    private async Task<List<(string Key, Dictionary<DateTime, double> Values)>> BuildSpendFactorAsync(DateTime start, DateTime end)
    {
        var transactions = (await _financeService.GetFinanceTransactionsForStatsAsync(start, end))
            .Where(t => t.Type == TransactionType.Expense)
            .ToList();

        if (transactions.Count == 0)
        {
            return new List<(string, Dictionary<DateTime, double>)>();
        }

        var spentByDate = transactions
            .GroupBy(t => t.Date.Date)
            .ToDictionary(g => g.Key, g => (double)g.Sum(t => t.Amount));

        var from = transactions.Min(t => t.Date.Date);
        if (from < start.Date)
        {
            from = start.Date;
        }

        var series = new Dictionary<DateTime, double>();
        for (var d = from; d <= DateTime.Today; d = d.AddDays(1))
        {
            series[d] = spentByDate.TryGetValue(d, out var amount) ? amount : 0;
        }

        return new List<(string, Dictionary<DateTime, double>)>
        {
            (Factors.DailySpend, series),
        };
    }

    /// <summary>
    /// Two questions about training (spec 22, D9), or nothing when the window holds no workout.
    ///
    /// "Was there a workout" is a yes or a no for every day from the first workout ever recorded: from
    /// then on a day without one is a real "no", and before then the module was simply not in use,
    /// which is the reasoning of the spending series above.
    ///
    /// "How long" is asked only of the days that had a workout. A day off is not a workout of zero
    /// minutes, and filling the zeros in would make this series a copy of the first one, testing one
    /// guess twice and charging the other factors for it in the correction.
    ///
    /// A workout here is a session that counts as done, the same rule the streak goes by: one broken
    /// off, or skipped through, is not training.
    /// </summary>
    private async Task<List<(string Key, Dictionary<DateTime, double> Values)>> BuildWorkoutFactorsAsync(DateTime start, DateTime end)
    {
        var empty = new List<(string, Dictionary<DateTime, double>)>();

        var sessions = await _workoutService.GetSessionsAsync();
        var counted = sessions?.Where(s => s.Counts).ToList();
        if (counted is not { Count: > 0 })
        {
            return empty;
        }

        var minutes = counted
            .Where(s => s.Date >= start.Date && s.Date <= end.Date)
            .GroupBy(s => s.Date)
            .ToDictionary(g => g.Key, g => g.Sum(s => s.ActiveSeconds) / 60.0);

        if (minutes.Count == 0)
        {
            return empty;
        }

        var first = counted.Min(s => s.Date);
        var from = first > start.Date ? first : start.Date;

        var done = new Dictionary<DateTime, double>();
        for (var d = from; d <= end.Date; d = d.AddDays(1))
        {
            done[d] = minutes.ContainsKey(d) ? 1 : 0;
        }

        return new List<(string, Dictionary<DateTime, double>)>
        {
            (Factors.WorkoutDone, done),
            (Factors.WorkoutMinutes, minutes),
        };
    }

    /// <summary>
    /// What Apple Health measured (spec 23), read from the database and never from Health itself.
    ///
    /// Sleep joins the series that are already there (D5, D18): a day whose night the person typed
    /// keeps the typed one, and the other days take the measured one, counted the way the day
    /// screen counts it (<see cref="ShownNight"/>): from falling asleep to waking. The stars a
    /// measured night's score gives (D19) join the sleep quality the same way. One factor each, so
    /// there are not two hypotheses about the same thing, and its fourteen days fill up sooner.
    ///
    /// Steps are a series of their own, of the days that have a count (D7): a day without one is a
    /// day the phone stayed at home, not a day of standing still.
    /// </summary>
    private async Task AddHealthAsync(
        List<(string Key, Dictionary<DateTime, double> Values)> factors,
        IReadOnlyList<DiaryEntryStatsDto> entries,
        DateTime start,
        DateTime end)
    {
        if (_healthDays is null)
        {
            return;
        }

        // Further back than the window: the score of a night looks at the bedtimes before it.
        var days = await _healthDays.GetRangeAsync(start.AddDays(-SleepScore.BedtimeNights), end);
        if (days is not { Count: > 0 })
        {
            return;
        }

        var sleep = factors.First(f => f.Key == Factors.SleepDuration).Values;
        var quality = factors.First(f => f.Key == Factors.SleepQuality).Values;
        var typed = new Dictionary<DateTime, DiaryEntryStatsDto>();
        foreach (var e in entries)
        {
            typed[e.Date.Date] = e;
        }

        foreach (var (d, night) in MeasuredSleep.Nights(days, start, end))
        {
            typed.TryGetValue(d, out var entry);

            if (!sleep.ContainsKey(d) && ShownNight.Length(entry?.SleepStart, entry?.SleepEnd, night) is { } length)
            {
                sleep[d] = length.TotalHours;
            }

            if (!quality.ContainsKey(d) && night.Stars > 0)
            {
                quality[d] = night.Stars;
            }
        }

        var steps = new Dictionary<DateTime, double>();
        foreach (var day in days)
        {
            if (day.Steps is { } count && day.Date >= start.Date && day.Date <= end.Date)
            {
                steps[day.Date] = count;
            }
        }

        if (steps.Count > 0)
        {
            factors.Add((Factors.Steps, steps));
        }
    }

    /// <summary>
    /// Cycle factors, or nothing at all when the feature is off — a correlation against a period the
    /// user is not tracking would be built from an all-zero series anyway.
    ///
    /// The period-day and symptom series are keyed on every day in the window, not only on the days
    /// with a log row: a period day is only meaningful against the days that were not one, and a
    /// dictionary of nothing but ones has no variance for Pearson to work with. The days before a
    /// period are a series of their own with a narrower rule, see <see cref="BuildPrePeriodSeries"/>.
    /// </summary>
    private async Task<List<(string Key, Dictionary<DateTime, double> Values)>> BuildCycleFactorsAsync(DateTime start, DateTime end)
    {
        var empty = new List<(string, Dictionary<DateTime, double>)>();

        var profile = await _profileService.GetUserProfileAsync();
        if (profile?.IsCycleTrackingActive != true)
        {
            return empty;
        }

        var logs = await _cycleLogService.GetLogsAsync();
        if (logs is not { Count: > 0 })
        {
            return empty;
        }

        var byDate = logs.GroupBy(l => l.Date.Date).ToDictionary(g => g.Key, g => g.First());

        // Only span days the user has actually been logging; padding zeros back to the start of the
        // window before they ever opened the feature would invent "not a period day" observations.
        var firstLogged = logs.Min(l => l.Date.Date);
        var from = firstLogged > start.Date ? firstLogged : start.Date;

        var periodDay = new Dictionary<DateTime, double>();
        var symptomLoad = new Dictionary<DateTime, double>();

        for (var d = from; d <= end; d = d.AddDays(1))
        {
            byDate.TryGetValue(d, out var log);
            periodDay[d] = log is { IsSymptomOnly: false } ? 1 : 0;
            symptomLoad[d] = log?.Symptoms?.Count ?? 0;
        }

        var factors = new List<(string, Dictionary<DateTime, double>)>
        {
            (Factors.CyclePeriodDay, periodDay),
            (Factors.CycleSymptomLoad, symptomLoad),
        };

        if (BuildPrePeriodSeries(logs, from, end) is { } prePeriod)
        {
            factors.Add((Factors.CyclePrePeriodDay, prePeriod));
        }

        return factors;
    }

    /// <summary>
    /// "Was this one of the last days before a period" (spec 24, B): a yes or a no for every day of
    /// the cycles recorded from start to start, as <see cref="CyclePartCalculator"/> cuts them.
    ///
    /// Read from the record and never from the forecast: a guessed period would test the app's guess
    /// against her mood, not her cycle. So the days of the cycle still running are left out, since
    /// which of them were the last five is known only once the next period is marked, and so is a
    /// stretch with holes in the record. Unlike the period-day series above, an unmarked day here is
    /// not a "no": it is a day nobody can place.
    ///
    /// Null when the window holds no such day of each kind. A series that is all "no" has nothing to
    /// compare, and a hypothesis that cannot be tested should not be charged to the others in the
    /// correction.
    /// </summary>
    private static Dictionary<DateTime, double>? BuildPrePeriodSeries(
        IReadOnlyList<CycleLog> logs, DateTime from, DateTime end)
    {
        var marked = logs.Where(l => !l.IsSymptomOnly).Select(l => l.Date.Date).ToList();
        var labelled = CyclePartCalculator.Label(CycleForecastCalculator.BuildHistory(marked));

        var series = new Dictionary<DateTime, double>();
        var before = 0;
        foreach (var (day, part) in labelled.Days)
        {
            if (day < from.Date || day > end.Date) continue;

            var isBefore = part == CyclePart.BeforePeriod;
            series[day] = isBefore ? 1 : 0;
            if (isBefore) before++;
        }

        return before > 0 && before < series.Count ? series : null;
    }

    private static double SleepHours(TimeSpan start, TimeSpan end)
    {
        var duration = end - start;
        if (duration.TotalHours < 0)
        {
            duration = duration.Add(TimeSpan.FromHours(24));
        }
        return duration.TotalHours;
    }

    private static CorrelationStrength ToStrength(double r)
    {
        var a = Math.Abs(r);
        if (a < 0.1) return CorrelationStrength.Negligible;
        if (a < 0.3) return CorrelationStrength.Weak;
        if (a < 0.5) return CorrelationStrength.Moderate;
        return CorrelationStrength.Strong;
    }
}
