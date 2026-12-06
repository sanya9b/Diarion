using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using UIKit;

namespace Diarion.Services.Widgets;

/// <summary>
/// Where a diarion:// link from a home-screen widget enters the app on iOS (spec 20, D3).
/// </summary>
/// <remarks>
/// With scenes UIKit no longer calls the application's openURL. A link that starts the app comes
/// with the scene's connection options, a link to a running app through the scene's openURLContexts,
/// and neither is replayed through the other, so MauiProgram registers this for all three ways in.
/// The deep-link service keeps the link until the Shell is up and the lock is down, which is what
/// makes the earliest of them, before any window exists, safe.
/// </remarks>
internal static class IosWidgetLinkEntry
{
    public static bool Open(NSUrl? url)
    {
        var link = url?.AbsoluteString;
        if (string.IsNullOrEmpty(link) || !WidgetDeepLink.TryParse(link, out _)) return false;

        IPlatformApplication.Current?.Services.GetService<IDeepLinkService>()?.Open(link);
        return true;
    }

    public static bool Open(NSSet<UIOpenUrlContext>? contexts)
    {
        if (contexts is null) return false;

        var opened = false;
        foreach (var context in contexts)
        {
            opened |= Open(context.Url);
        }

        return opened;
    }
}
