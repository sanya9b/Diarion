#if HEALTHKIT
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Diarion.Services.Health;
using Foundation;
using HealthKit;

namespace Diarion.Services;

/// <summary>
/// Apple Health on an iPhone (spec 23, R8): sleep and steps, read only. The share set of every
/// request here is empty: reading is all this class does. Writing the workouts done on the phone
/// is <c>IosWorkoutHealthStore</c>'s (spec 22, R16), and what a watch workout writes to Health is
/// the watch app's own business.
/// <para>
/// Compiled only with the HEALTHKIT symbol, which Diarion.csproj defines together with the
/// entitlement and the purpose string: Apple scans a binary for HealthKit references, and a
/// reference without those two is a refused upload.
/// </para>
/// </summary>
public sealed class IosHealthMetricsSource : IHealthMetricsSource
{
    // What a sleep sample says, by the numbers Health stores (HKCategoryValueSleepAnalysis). Numbers
    // and not the enum's names: one of the names is deprecated, and the build treats that as an error.
    private const long InBed = 0;
    private const long AsleepUnspecified = 1;
    private const long Awake = 2;
    private const long AsleepCore = 3;
    private const long AsleepDeep = 4;
    private const long AsleepRem = 5;

    private readonly Lazy<HKHealthStore> _store = new(() => new HKHealthStore());

    public bool IsAvailable => HKHealthStore.IsHealthDataAvailable;

    public Task<bool> RequestReadAccessAsync(HealthMetric metric, CancellationToken cancellationToken = default)
    {
        if (!IsAvailable || TypeOf(metric) is not { } type)
        {
            return Task.FromResult(false);
        }

        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        // One type per sheet: the person is asked about the metric they have just switched on and
        // nothing else. "Success" is that the sheet was dealt with, not that reading was allowed:
        // the system does not tell an app that.
        _store.Value.RequestAuthorizationToShare(new NSSet(), new NSSet(type), (success, error) =>
        {
            if (error is not null)
            {
                System.Diagnostics.Debug.WriteLine($"Health authorization failed: {error.LocalizedDescription}");
            }

            done.TrySetResult(success);
        });

        return done.Task;
    }

    public async Task<IReadOnlyList<SleepSpan>> GetSleepAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default)
    {
        var type = HKCategoryType.Create(HKCategoryTypeIdentifier.SleepAnalysis);
        if (!IsAvailable || type is null)
        {
            return Array.Empty<SleepSpan>();
        }

        var predicate = HKQuery.GetPredicateForSamples((NSDate)from.UtcDateTime, (NSDate)to.UtcDateTime, HKQueryOptions.None);
        var done = new TaskCompletionSource<IReadOnlyList<SleepSpan>>(TaskCreationOptions.RunContinuationsAsynchronously);

        // No limit: a year of nights from a watch is a few thousand short stretches.
        var query = new HKSampleQuery(type, predicate, 0, null, (_, results, error) =>
        {
            if (error is not null)
            {
                // A locked phone answers with an error. The caller keeps what it has and tries again.
                done.TrySetException(new InvalidOperationException(error.LocalizedDescription));
                return;
            }

            var spans = new List<SleepSpan>();
            foreach (var sample in results ?? Array.Empty<HKSample>())
            {
                if (sample is not HKCategorySample category)
                {
                    continue;
                }

                bool asleep;
                switch ((long)category.Value)
                {
                    case AsleepUnspecified:
                    case AsleepCore:
                    case AsleepDeep:
                    case AsleepRem:
                        asleep = true;
                        break;
                    case InBed:
                        asleep = false;
                        break;
                    case Awake:
                    default:
                        // Awake in bed is neither; a value this build does not know is not guessed at.
                        continue;
                }

                spans.Add(new SleepSpan(Moment(sample.StartDate), Moment(sample.EndDate), asleep));
            }

            done.TrySetResult(spans);
        });

        _store.Value.ExecuteQuery(query);
        using (cancellationToken.Register(() =>
               {
                   _store.Value.StopQuery(query);
                   done.TrySetCanceled(cancellationToken);
               }))
        {
            return await done.Task.ConfigureAwait(false);
        }
    }

    public async Task<IReadOnlyDictionary<DateTime, int>> GetStepsAsync(DateTime firstDay, DateTime lastDay, CancellationToken cancellationToken = default)
    {
        var type = HKQuantityType.Create(HKQuantityTypeIdentifier.StepCount);
        if (!IsAvailable || type is null || lastDay.Date < firstDay.Date)
        {
            return new Dictionary<DateTime, int>();
        }

        // Whole days of the phone's own clock, from the first midnight to the one after the last day.
        var start = (NSDate)DateTime.SpecifyKind(firstDay.Date, DateTimeKind.Local);
        var end = (NSDate)DateTime.SpecifyKind(lastDay.Date.AddDays(1), DateTimeKind.Local);
        var predicate = HKQuery.GetPredicateForSamples(start, end, HKQueryOptions.StrictStartDate);
        var done = new TaskCompletionSource<IReadOnlyDictionary<DateTime, int>>(TaskCreationOptions.RunContinuationsAsynchronously);

        // Health adds the days up itself, and in its sum the phone and the watch are not counted twice.
        var query = new HKStatisticsCollectionQuery(type, predicate, HKStatisticsOptions.CumulativeSum, start, new NSDateComponents { Day = 1 })
        {
            InitialResultsHandler = (_, results, error) =>
            {
                if (error is not null)
                {
                    done.TrySetException(new InvalidOperationException(error.LocalizedDescription));
                    return;
                }

                var steps = new Dictionary<DateTime, int>();
                foreach (var day in results?.Statistics ?? Array.Empty<HKStatistics>())
                {
                    if (day.SumQuantity() is { } sum)
                    {
                        steps[((DateTime)day.StartDate).ToLocalTime().Date] = (int)Math.Round(sum.GetDoubleValue(HKUnit.Count));
                    }
                }

                done.TrySetResult(steps);
            },
        };

        _store.Value.ExecuteQuery(query);
        using (cancellationToken.Register(() =>
               {
                   _store.Value.StopQuery(query);
                   done.TrySetCanceled(cancellationToken);
               }))
        {
            return await done.Task.ConfigureAwait(false);
        }
    }

    private static HKObjectType? TypeOf(HealthMetric metric) => metric switch
    {
        HealthMetric.Sleep => HKCategoryType.Create(HKCategoryTypeIdentifier.SleepAnalysis),
        HealthMetric.Steps => HKQuantityType.Create(HKQuantityTypeIdentifier.StepCount),
        _ => null,
    };

    private static DateTimeOffset Moment(NSDate date) => new((DateTime)date);
}
#endif
