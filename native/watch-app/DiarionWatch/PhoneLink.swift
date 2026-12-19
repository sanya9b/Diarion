import Foundation
import WatchConnectivity
import DiarionWatchCore

/// The watch's line to the phone (spec 22, D12, R15, R17). A session is done on the wrist with the
/// phone away; its record is kept here until the system says the phone has it. The system carries a
/// record by itself once it is handed over, with the app closed too, and the phone's diary takes it
/// in the next time the phone app runs. The other way comes what the watch follows the phone in:
/// the level, the app's language and which workouts may be started, and the static poses of the
/// exercises as one file; the watch says which pack of poses it holds, so that the phone sends one
/// only when the watch lacks it.
///
/// And a session the phone leads (R17): where it stands comes beside the state, where it waits for
/// a watch app opened in the middle of it, and at once as a message when the watch can hear. Taps
/// on the wrist go back as messages; what the watch measured of such a session goes the way the
/// records go.
///
/// Used from the main thread; WatchConnectivity calls its delegate on a queue of its own, and what
/// comes from there is passed on to the main thread.
final class PhoneLink: NSObject {
    static let shared = PhoneLink()

    private static let outboxKey = "workout.outbox"

    private var outbox = WatchOutbox(PhoneLink.keptOutbox())

    /// Called on the main thread with every state the phone sends, and at the opening with the one
    /// that came while the app was not running.
    var onState: ((PhoneState) -> Void)?

    /// Called on the main thread with a pack of poses that has just come, already moved to a place
    /// of the app's own.
    var onPoses: ((URL) -> Void)?

    /// Called on the main thread with every word of the phone about a session it leads: at the
    /// opening with the one that waited, and then as they come. The same word may come twice, once
    /// each way; it says which word it is.
    var onLive: ((PhoneLiveSession) -> Void)?

    /// The pack of poses the watch holds, as the phone is to know it.
    private var posesHeld: String?

    /// The session of the phone that the watch measures, as the phone is to know it.
    private var following: UUID?

    private static func keptOutbox() -> [String: String] {
        UserDefaults.standard.dictionary(forKey: outboxKey) as? [String: String] ?? [:]
    }

    /// True once the line is open: nothing can be said or read before.
    private var isOpen: Bool {
        WCSession.isSupported() && WCSession.default.activationState == .activated
    }

    /// Opens the line, once, when the app starts. What waited from an earlier run goes as soon as
    /// the line is open.
    func open() {
        guard WCSession.isSupported() else {
            return
        }

        let session = WCSession.default
        session.delegate = self
        session.activate()
    }

    /// Keeps the record of a session until the phone has it. A later record of the same session
    /// takes the place of the earlier one.
    func keep(_ message: WatchSessionMessage) {
        guard let json = message.json() else {
            return
        }

        outbox.keep(id: message.id, json: json)
        store()
    }

    /// Keeps what the watch measured of a session the phone led until the phone has it.
    func keep(_ vitals: WatchVitalsMessage) {
        guard let json = vitals.json() else {
            return
        }

        outbox.keep(id: vitals.id, json: json)
        store()
    }

    /// Hands to the system whatever waits and is not on its way already. Nothing happens while the
    /// line is not open: the opening sends.
    func send() {
        #if !targetEnvironment(simulator)
        // The simulator does not carry these transfers at all (Apple's note on transferUserInfo).
        guard isOpen else {
            return
        }

        let session = WCSession.default
        let carried = session.outstandingUserInfoTransfers.compactMap { WatchEnvelope.unwrap($0.userInfo) }
        for message in outbox.toSend(carried: carried) {
            _ = session.transferUserInfo(WatchEnvelope.wrap(id: message.id, json: message.json))
        }
        #endif
    }

    /// Tells the phone which pack of poses the watch holds; nil for none. Said again when the line
    /// opens, since nothing can be said before.
    func say(posesHeld name: String?) {
        posesHeld = name
        tellContext()
    }

    /// Tells the phone that the watch measures the session it leads and writes it to Health
    /// itself, so that the phone writes none of its own. Said where it waits for the phone, and at
    /// once by a message when the phone can hear: the phone asks at the session's end. It is never
    /// taken back: it names its session, and says nothing about any other.
    func say(following id: UUID) {
        following = id
        tellContext()
        #if !targetEnvironment(simulator)
        guard isOpen, WCSession.default.isReachable else {
            return
        }

        WCSession.default.sendMessage(
            [PhoneLiveSession.followingKey: id.uuidString], replyHandler: nil, errorHandler: nil)
        #endif
    }

    /// Sends a tap on the wrist to the phone that leads the session: "pause", "resume", "skip" or
    /// "finish". The phone acts on it and says where the session stands then. `failed` is called
    /// on the main thread when the phone cannot hear.
    func command(_ word: String, for id: UUID, failed: @escaping () -> Void) {
        #if targetEnvironment(simulator)
        failed()
        #else
        guard isOpen, WCSession.default.isReachable else {
            failed()
            return
        }

        WCSession.default.sendMessage(
            [PhoneLiveSession.commandKey: word, PhoneLiveSession.commandSessionKey: id.uuidString],
            replyHandler: nil,
            errorHandler: { _ in
                DispatchQueue.main.async(execute: failed)
            })
        #endif
    }

    /// Looks again at what the phone last left with the system: asked when the phone has woken
    /// the app for a workout begun there.
    func readAgain() {
        guard isOpen else {
            return
        }

        take(WCSession.default.receivedApplicationContext)
    }

    /// What the watch has to say stands in one place, so both are said together: which pack of
    /// poses it holds, and which session of the phone it measures.
    private func tellContext() {
        #if !targetEnvironment(simulator)
        guard isOpen else {
            return
        }

        let session = WCSession.default
        let said = session.applicationContext
        let followed = following?.uuidString
        guard (said[PosePack.contextKey] as? String) != posesHeld
            || (said[PhoneLiveSession.followingKey] as? String) != followed else {
            return
        }

        var context: [String: Any] = [:]
        if let held = posesHeld {
            context[PosePack.contextKey] = held
        }
        if let followed = followed {
            context[PhoneLiveSession.followingKey] = followed
        }
        try? session.updateApplicationContext(context)
        #endif
    }

    private func delivered(id: String, json: String) {
        outbox.delivered(id: id, json: json)
        store()
        send()
    }

    private func store() {
        UserDefaults.standard.set(outbox.waiting, forKey: PhoneLink.outboxKey)
    }

    /// Reads what the phone said out of what WatchConnectivity carried, on whatever queue it came:
    /// the state, and the session the phone leads.
    private func take(_ said: [String: Any]) {
        if let json = said[WatchEnvelope.messageKey] as? String, let state = PhoneState.read(json) {
            DispatchQueue.main.async {
                self.onState?(state)
            }
        }

        if let json = said[PhoneLiveSession.contextKey] as? String, let live = PhoneLiveSession.read(json) {
            DispatchQueue.main.async {
                self.onLive?(live)
            }
        }
    }
}

extension PhoneLink: WCSessionDelegate {
    func session(_ session: WCSession, activationDidCompleteWith activationState: WCSessionActivationState,
                 error: Error?) {
        // The latest the phone sent stays with the system until it is read.
        take(session.receivedApplicationContext)
        DispatchQueue.main.async {
            self.send()
            self.tellContext()
        }
    }

    func session(_ session: WCSession, didReceive file: WCSessionFile) {
        // The system deletes the file as soon as this returns, so it is moved here and now, on the
        // system's own queue; what it is gets looked at on the main thread.
        guard file.metadata?[PosePack.metadataKey] is String, let staged = PoseShelf.stagingPlace() else {
            return
        }

        try? FileManager.default.removeItem(at: staged)
        do {
            try FileManager.default.moveItem(at: file.fileURL, to: staged)
        } catch {
            return
        }

        DispatchQueue.main.async {
            self.onPoses?(staged)
        }
    }

    func session(_ session: WCSession, didReceiveApplicationContext applicationContext: [String: Any]) {
        take(applicationContext)
    }

    /// A word said at once: where the session the phone leads stands.
    func session(_ session: WCSession, didReceiveMessage message: [String: Any]) {
        take(message)
    }

    func session(_ session: WCSession, didReceiveMessage message: [String: Any],
                 replyHandler: @escaping ([String: Any]) -> Void) {
        take(message)
        replyHandler([:])
    }

    func session(_ session: WCSession, didFinish userInfoTransfer: WCSessionUserInfoTransfer, error: Error?) {
        // A transfer that failed leaves its record waiting; it goes again with the next opening.
        guard error == nil, let sent = WatchEnvelope.unwrap(userInfoTransfer.userInfo) else {
            return
        }

        let id = sent.id
        let json = sent.json
        DispatchQueue.main.async {
            self.delivered(id: id, json: json)
        }
    }
}
