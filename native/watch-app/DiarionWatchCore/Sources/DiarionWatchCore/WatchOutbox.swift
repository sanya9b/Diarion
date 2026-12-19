import Foundation

/// How a message travels to the phone: a dictionary of two strings, which is all WatchConnectivity
/// is asked to carry. The phone reads the text under `messageKey`
/// (`WatchSessionMessage.EnvelopeKey` in Diarion.Core; a test there holds the two names together).
public enum WatchEnvelope {
    public static let idKey = "id"
    public static let messageKey = "message"

    public static func wrap(id: String, json: String) -> [String: Any] {
        [idKey: id, messageKey: json]
    }

    public static func unwrap(_ userInfo: [String: Any]) -> (id: String, json: String)? {
        guard let id = userInfo[idKey] as? String, let json = userInfo[messageKey] as? String else {
            return nil
        }

        return (id: id, json: json)
    }
}

/// The records of sessions that wait on the watch until the phone has them (spec 22, D12, R15).
/// The system carries a message to the phone by itself once it is handed over, but it can be handed
/// over only while the line is open, and a session may end when it is not; and the final numbers of
/// Health come a moment after the first record of a session. So the watch keeps its own list: what
/// is in it has not been confirmed as delivered in the words it has now.
public struct WatchOutbox: Equatable {
    /// The text of each waiting message, by the id of its session.
    public private(set) var waiting: [String: String]

    public init(_ waiting: [String: String] = [:]) {
        self.waiting = waiting
    }

    /// Keeps a message. A later word about the same session takes the place of the earlier one.
    public mutating func keep(id: String, json: String) {
        waiting[id] = json
    }

    /// What to hand to the system now: every waiting message it is not already carrying in the same
    /// words. In the order of the ids, so that the same list always gives the same answer.
    public func toSend(carried: [(id: String, json: String)]) -> [(id: String, json: String)] {
        waiting
            .filter { entry in !carried.contains { $0.id == entry.key && $0.json == entry.value } }
            .sorted { $0.key < $1.key }
            .map { (id: $0.key, json: $0.value) }
    }

    /// The system says a message has reached the phone. It stops waiting, unless something newer was
    /// said about the session meanwhile: that one still has to go.
    public mutating func delivered(id: String, json: String) {
        if waiting[id] == json {
            waiting[id] = nil
        }
    }
}
