using Foundation;
using Microsoft.Maui.ApplicationModel;
using WatchConnectivity;

namespace Diarion.Services.Workouts;

/// <summary>
/// The phone's end of the line to the Apple Watch app (spec 22, D12, R15). The watch hands the
/// record of each session to the system, which carries it to the phone and keeps it there until
/// this app runs and opens the line; then the records come in, in the order they were sent, and
/// go to <see cref="WatchSessionInbox"/>. Nothing is sent from here yet.
/// </summary>
/// <remarks>
/// The three methods about activation are required of an iOS app by WatchConnectivity: without
/// them the app would be shut down when the person changes to another watch.
/// </remarks>
public sealed class IosWatchLink : WCSessionDelegate
{
    private readonly WatchSessionInbox _inbox;

    public IosWatchLink(WatchSessionInbox inbox)
    {
        _inbox = inbox;
    }

    /// <summary>Opens the line, once, when the app starts. A phone that cannot be paired with a watch has none.</summary>
    public void Start()
    {
        if (!WCSession.IsSupported) return;

        var session = WCSession.DefaultSession;
        session.Delegate = this;
        session.ActivateSession();
    }

    public override void ActivationDidComplete(WCSession session, WCSessionActivationState activationState, NSError? error)
    {
    }

    public override void DidBecomeInactive(WCSession session)
    {
    }

    /// <summary>The person changed to another watch: the line is opened again, to that one.</summary>
    public override void DidDeactivate(WCSession session) => session.ActivateSession();

    public override void DidReceiveUserInfo(WCSession session, NSDictionary<NSString, NSObject> userInfo)
    {
        using var key = new NSString(WatchSessionMessage.EnvelopeKey);
        if (userInfo[key] is not NSString text) return;

        // This is a queue of WatchConnectivity's own. The diary's change is announced to whoever
        // listens, screens among them, so the record is taken in on the main thread; the inbox
        // never throws.
        var json = text.ToString();
        MainThread.BeginInvokeOnMainThread(() => _ = _inbox.AcceptAsync(json));
    }
}
