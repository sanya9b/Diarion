using Diarion.Services.Health;
using Microsoft.Maui.Storage;

namespace Diarion.Services;

/// <summary>
/// Which metrics of Apple Health are switched on, in device preferences (spec 23, D3): the device
/// remembers, not the database, so a diary restored on another phone asks again.
/// </summary>
public sealed class PreferencesHealthConsentStore : IHealthConsentStore
{
    private const string Prefix = "health_";

    public bool IsEnabled(HealthMetric metric) => Preferences.Default.Get(Key(metric), false);

    public void SetEnabled(HealthMetric metric, bool enabled) => Preferences.Default.Set(Key(metric), enabled);

    private static string Key(HealthMetric metric) => Prefix + (metric == HealthMetric.Sleep ? "sleep" : "steps");
}
