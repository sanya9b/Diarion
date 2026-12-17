using Diarion.Services.WhatsNew;
using Microsoft.Maui.Storage;

namespace Diarion.Services;

/// <summary>Keeps the release whose news was told in the install's preferences.</summary>
public sealed class MauiWhatsNewStore : IWhatsNewStore
{
    internal const string SeenReleaseKey = "WhatsNewSeenRelease";

    public string? SeenRelease
    {
        get
        {
            var value = Preferences.Default.Get(SeenReleaseKey, string.Empty);
            return value.Length == 0 ? null : value;
        }
        set
        {
            if (string.IsNullOrEmpty(value))
            {
                Preferences.Default.Remove(SeenReleaseKey);
            }
            else
            {
                Preferences.Default.Set(SeenReleaseKey, value);
            }
        }
    }
}
