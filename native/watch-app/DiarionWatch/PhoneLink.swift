import Foundation
import WatchConnectivity
import DiarionWatchCore

/// The watch's line to the phone (spec 22, D12, R15). A session is done on the wrist with the phone
/// away; its record is kept here until the system says the phone has it. The system carries a
/// record by itself once it is handed over, with the app closed too, and the phone's diary takes it
/// in the next time the phone app runs. The other way comes what the watch follows the phone in:
/// the level, the app's language and which workouts may be started.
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

    private static func keptOutbox() -> [String: String] {
        UserDefaults.standard.dictionary(forKey: outboxKey) as? [String: String] ?? [:]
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

    /// Hands to the system whatever waits and is not on its way already. Nothing happens while the
    /// line is not open: the opening sends.
    func send() {
        #if !targetEnvironment(simulator)
        // The simulator does not carry these transfers at all (Apple's note on transferUserInfo).
        guard WCSession.isSupported(), WCSession.default.activationState == .activated else {
            return
        }

        let session = WCSession.default
        let carried = session.outstandingUserInfoTransfers.compactMap { WatchEnvelope.unwrap($0.userInfo) }
        for message in outbox.toSend(carried: carried) {
            _ = session.transferUserInfo(WatchEnvelope.wrap(id: message.id, json: message.json))
        }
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

    /// Reads the phone's state out of what WatchConnectivity carried, on whatever queue it came.
    private func take(_ context: [String: Any]) {
        guard let json = context[WatchEnvelope.messageKey] as? String, let state = PhoneState.read(json) else {
            return
        }

        DispatchQueue.main.async {
            self.onState?(state)
        }
    }
}

extension PhoneLink: WCSessionDelegate {
    func session(_ session: WCSession, activationDidCompleteWith activationState: WCSessionActivationState,
                 error: Error?) {
        // The latest state the phone sent stays with the system until it is read.
        take(session.receivedApplicationContext)
        DispatchQueue.main.async {
            self.send()
        }
    }

    func session(_ session: WCSession, didReceiveApplicationContext applicationContext: [String: Any]) {
        take(applicationContext)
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
