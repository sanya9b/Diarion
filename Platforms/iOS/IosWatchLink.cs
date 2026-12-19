using System;
using System.Collections.Generic;
using Foundation;
#if HEALTHKIT
using HealthKit;
#endif
using Microsoft.Maui.ApplicationModel;
using WatchConnectivity;

namespace Diarion.Services.Workouts;

/// <summary>
/// The phone's end of the line to the Apple Watch app (spec 22, D12, R15, R17), both ways.
/// <para>
/// From the watch: it hands the record of each session to the system, which carries it to the
/// phone and keeps it there until this app runs and opens the line; then the records come in, in
/// the order they were sent, and go to <see cref="WatchSessionInbox"/>. What the watch measured of
/// a session the phone led comes the same way.
/// </para>
/// <para>
/// To the watch: the state it follows the phone in (<see cref="WatchStateMessage"/>), as the
/// "application context" of WatchConnectivity, where the latest stands for all before it and
/// waits for the watch app's next run. And the static poses of the exercises (<see cref="WatchPoses"/>),
/// as one file that the system carries in the background; the watch says which pack it holds, as
/// its own application context.
/// </para>
/// <para>
/// A session in progress on the phone (<see cref="WatchLiveMessage"/>, R17) lies beside the state
/// in the same context, so that a watch app opened in the middle of it finds it, and is sent as a
/// message at once whenever the watch can hear. The watch app is started as the system starts the
/// app of a workout begun on the phone. Taps on the wrist come back as messages.
/// </para>
/// </summary>
/// <remarks>
/// The three methods about activation are required of an iOS app by WatchConnectivity: without
/// them the app would be shut down when the person changes to another watch.
/// </remarks>
public sealed class IosWatchLink : WCSessionDelegate, IWatchStateSink, IWatchPoseSink, IWatchLiveLink
{
    private readonly WatchSessionInbox _inbox;
    private readonly object _gate = new();

#if HEALTHKIT
    private readonly Lazy<HKHealthStore> _health = new(() => new HKHealthStore());
#endif

    // The state the watch is to have; kept until the line is open and a watch app is there.
    private string? _state;

    // The latest word about the session the phone leads; null until one has been led in this run.
    private string? _live;

    // The session the watch last said, in a message, that it measures.
    private Guid? _following;

    public IosWatchLink(WatchSessionInbox inbox)
    {
        _inbox = inbox;
    }

    public event Action<WatchLiveCommand>? Command;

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

    public void Show(string json, bool wake)
    {
        lock (_gate)
        {
            _live = json;
        }

        // For a watch app that opens later, or cannot hear right now.
        Push();
        // For one that can.
        Tell();

#if HEALTHKIT
        if (wake) Wake();
#endif
    }

    public bool IsFollowing(Guid sessionId)
    {
        lock (_gate)
        {
            if (_following == sessionId) return true;
        }

        if (!WCSession.IsSupported) return false;

        var session = WCSession.DefaultSession;
        if (session.ActivationState != WCSessionActivationState.Activated) return false;

        using var key = new NSString(WatchLiveMessage.FollowingKey);
        return Guid.TryParse((session.ReceivedApplicationContext?[key] as NSString)?.ToString(), out var said) && said == sessionId;
    }

    /// <summary>
    /// Hands the state, and the session in progress beside it, to the system, when there is a
    /// watch app to have them and it does not have these very words already. Called again whenever
    /// one of them may have changed.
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
            if (_state is null && _live is null) return;

            using var stateKey = new NSString(WatchSessionMessage.EnvelopeKey);
            using var liveKey = new NSString(WatchLiveMessage.ContextKey);
            var handed = session.ApplicationContext;
            if ((handed?[stateKey] as NSString)?.ToString() == _state
                && (handed?[liveKey] as NSString)?.ToString() == _live)
            {
                return;
            }

            var keys = new List<NSString>();
            var texts = new List<NSObject>();
            if (_state is not null)
            {
                keys.Add(stateKey);
                texts.Add(new NSString(_state));
            }

            if (_live is not null)
            {
                keys.Add(liveKey);
                texts.Add(new NSString(_live));
            }

            using var context = new NSDictionary<NSString, NSObject>(keys.ToArray(), texts.ToArray());
            session.UpdateApplicationContext(context, out _);
        }
    }

    /// <summary>
    /// Says the latest word about the session in progress to a watch app that can hear at this
    /// moment: the context above may take its time, a message does not. The word says when it was
    /// true, so it stays right however late it is heard.
    /// </summary>
    private void Tell()
    {
        if (!IsWatchThere) return;

        var session = WCSession.DefaultSession;
        if (!session.Reachable) return;

        string? live;
        lock (_gate)
        {
            live = _live;
        }

        if (live is null) return;

        using var key = new NSString(WatchLiveMessage.ContextKey);
        using var text = new NSString(live);
        using var message = new NSDictionary<NSString, NSObject>(key, text);
        session.SendMessage(message, null, error =>
            System.Diagnostics.Debug.WriteLine($"The watch did not hear of the session: {error.LocalizedDescription}"));
    }

#if HEALTHKIT
    /// <summary>
    /// Starts the watch app the way the system offers for a workout begun on the phone. The app on
    /// the wrist then finds the session in the context and follows it; one that may not use Health
    /// there stays in the background and does nothing.
    /// </summary>
    private void Wake()
    {
        if (!IsWatchThere || !HKHealthStore.IsHealthDataAvailable) return;

        // The same words the watch app says for its own sessions (HealthSession.swift).
        var configuration = new HKWorkoutConfiguration
        {
            ActivityType = HKWorkoutActivityType.FunctionalStrengthTraining,
            LocationType = HKWorkoutSessionLocationType.Indoor,
        };

        _health.Value.StartWatchApp(configuration, (started, error) =>
        {
            if (error is not null)
            {
                System.Diagnostics.Debug.WriteLine($"The watch app was not started: {error.LocalizedDescription}");
            }
        });
    }
#endif

    /// <summary>True when a watch with the app on it is paired; known only on an open line.</summary>
    public bool IsWatchThere
    {
        get
        {
            if (!WCSession.IsSupported) return false;

            var session = WCSession.DefaultSession;
            return session.ActivationState == WCSessionActivationState.Activated && session.Paired && session.WatchAppInstalled;
        }
    }

    /// <summary>The pack of poses the watch says it holds; null when it has said none.</summary>
    public string? PackOnWatch
    {
        get
        {
            if (!WCSession.IsSupported) return null;

            var session = WCSession.DefaultSession;
            if (session.ActivationState != WCSessionActivationState.Activated) return null;

            using var key = new NSString(WatchPosePack.ContextKey);
            return (session.ReceivedApplicationContext?[key] as NSString)?.ToString();
        }
    }

    /// <summary>Hands a pack of poses to the system, which carries it to the watch in the background.</summary>
    public bool Send(string file, string pack)
    {
        if (!IsWatchThere) return false;

        var session = WCSession.DefaultSession;

        using var key = new NSString(WatchPosePack.MetadataKey);

        // One pack on its way is enough: another one still waiting would arrive only to be
        // replaced. The same pack is left to arrive: handing it over again would send it back to
        // the start each time the app is opened, and a pack is megabytes over Bluetooth.
        var onItsWay = false;
        foreach (var earlier in session.OutstandingFileTransfers)
        {
            if (!onItsWay && earlier.Transferring && (earlier.File?.Metadata?[key] as NSString)?.ToString() == pack)
            {
                onItsWay = true;
                continue;
            }

            earlier.Cancel();
        }

        if (onItsWay) return true;

        using var name = new NSString(pack);
        using var metadata = new NSDictionary<NSString, NSObject>(key, name);
        using var url = NSUrl.FromFilename(file);
        session.TransferFile(url, metadata);
        return true;
    }

    public override void ActivationDidComplete(WCSession session, WCSessionActivationState activationState, NSError? error) => Push();

    public override void DidBecomeInactive(WCSession session)
    {
    }

    /// <summary>The person changed to another watch: the line is opened again, to that one.</summary>
    public override void DidDeactivate(WCSession session) => session.ActivateSession();

    /// <summary>A watch was paired, or the watch app was installed on it: now there is someone to tell.</summary>
    public override void SessionWatchStateDidChange(WCSession session) => Push();

    /// <summary>The watch app has come up, woken for a session or opened by hand: it is told where the session stands.</summary>
    public override void SessionReachabilityDidChange(WCSession session) => Tell();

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

    /// <summary>
    /// A word said at once by the watch app: that it measures the session it follows, or a tap on
    /// the wrist for that session.
    /// </summary>
    public override void DidReceiveMessage(WCSession session, NSDictionary<NSString, NSObject> message)
    {
        using var followingKey = new NSString(WatchLiveMessage.FollowingKey);
        if (Guid.TryParse((message[followingKey] as NSString)?.ToString(), out var followed))
        {
            lock (_gate)
            {
                _following = followed;
            }

            return;
        }

        using var commandKey = new NSString(WatchLiveMessage.CommandKey);
        using var sessionKey = new NSString(WatchLiveMessage.CommandSessionKey);
        if (WatchLiveCommand.Read((message[sessionKey] as NSString)?.ToString(), (message[commandKey] as NSString)?.ToString())
            is { } command)
        {
            // The session's screen acts on it, so it is raised where screens live.
            MainThread.BeginInvokeOnMainThread(() => Command?.Invoke(command));
        }
    }
}
