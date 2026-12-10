using Foundation;
using Microsoft.Maui.ApplicationModel;
using WatchConnectivity;

namespace Diarion.Services.Workouts;

/// <summary>
/// The phone's end of the line to the Apple Watch app (spec 22, D12, R15), both ways.
/// <para>
/// From the watch: it hands the record of each session to the system, which carries it to the
/// phone and keeps it there until this app runs and opens the line; then the records come in, in
/// the order they were sent, and go to <see cref="WatchSessionInbox"/>.
/// </para>
/// <para>
/// To the watch: the state it follows the phone in (<see cref="WatchStateMessage"/>), as the
/// "application context" of WatchConnectivity, where the latest stands for all before it and
/// waits for the watch app's next run.
/// </para>
/// </summary>
/// <remarks>
/// The three methods about activation are required of an iOS app by WatchConnectivity: without
/// them the app would be shut down when the person changes to another watch.
/// </remarks>
public sealed class IosWatchLink : WCSessionDelegate, IWatchStateSink
{
    private readonly WatchSessionInbox _inbox;
    private readonly object _gate = new();

    // The state the watch is to have; kept until the line is open and a watch app is there.
    private string? _state;

    public IosWatchLink(WatchSessionInbox inbox)
    {
        _inbox = inbox;
    }

    /// <summary>False on a device that cannot be paired with a watch (an iPad).</summary>
    public bool IsSupported => WCSession.IsSupported;

    /// <summary>Opens the line, once, when the app starts.</summary>
    public void Start()
    {
        if (!WCSession.IsSupported) return;

        var session = WCSession.DefaultSession;
        session.Delegate = this;
        session.ActivateSession();
    }

    public void Send(string json)
    {
        lock (_gate)
        {
            _state = json;
        }

        Push();
    }

    /// <summary>
    /// Hands the state to the system, when there is a watch app to have it and it does not have
    /// these very words already. Called again whenever one of the two may have changed.
    /// </summary>
    private void Push()
    {
        if (!WCSession.IsSupported) return;

        var session = WCSession.DefaultSession;
        // What follows is known only on an open line.
        if (session.ActivationState != WCSessionActivationState.Activated) return;
        if (!session.Paired || !session.WatchAppInstalled) return;

        lock (_gate)
        {
            if (_state is null) return;

            using var key = new NSString(WatchSessionMessage.EnvelopeKey);
            if (session.ApplicationContext?[key] is NSString handed && handed.ToString() == _state) return;

            using var text = new NSString(_state);
            using var context = new NSDictionary<NSString, NSObject>(key, text);
            session.UpdateApplicationContext(context, out _);
        }
    }

    public override void ActivationDidComplete(WCSession session, WCSessionActivationState activationState, NSError? error) => Push();

    public override void DidBecomeInactive(WCSession session)
    {
    }

    /// <summary>The person changed to another watch: the line is opened again, to that one.</summary>
    public override void DidDeactivate(WCSession session) => session.ActivateSession();

    /// <summary>A watch was paired, or the watch app was installed on it: now there is someone to tell.</summary>
    public override void SessionWatchStateDidChange(WCSession session) => Push();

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
