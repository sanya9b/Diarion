using System.Collections.Generic;

namespace Diarion.Services.Health;

/// <summary>
/// Which metrics the person has switched on, on this device (spec 23, D3). The device remembers, not
/// the database: a yes on one phone is not a yes on the next, the same rule as the copy in iCloud.
/// </summary>
public interface IHealthConsentStore
{
    bool IsEnabled(HealthMetric metric);

    void SetEnabled(HealthMetric metric, bool enabled);
}

/// <summary>For tests, and for a platform without Health, where nothing is ever switched on.</summary>
public sealed class InMemoryHealthConsentStore : IHealthConsentStore
{
    private readonly HashSet<HealthMetric> _enabled = new();

    public bool IsEnabled(HealthMetric metric) => _enabled.Contains(metric);

    public void SetEnabled(HealthMetric metric, bool enabled)
    {
        if (enabled)
        {
            _enabled.Add(metric);
        }
        else
        {
            _enabled.Remove(metric);
        }
    }
}
