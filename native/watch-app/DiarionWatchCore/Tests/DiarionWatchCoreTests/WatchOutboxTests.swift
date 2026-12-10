import XCTest
@testable import DiarionWatchCore

/// The records that wait on the watch for the phone (spec 22, D12, R15): nothing is dropped until
/// the system says the phone has it in the words it has now, and nothing is handed over twice
/// while the system is still carrying it.
final class WatchOutboxTests: XCTestCase {
    private func ids(_ messages: [(id: String, json: String)]) -> [String] {
        messages.map { $0.id }
    }

    private func texts(_ messages: [(id: String, json: String)]) -> [String] {
        messages.map { $0.json }
    }

    func testAKeptMessageWaitsToBeSent() {
        var outbox = WatchOutbox()
        XCTAssertTrue(outbox.toSend(carried: []).isEmpty)

        outbox.keep(id: "b", json: "second")
        outbox.keep(id: "a", json: "first")

        XCTAssertEqual(ids(outbox.toSend(carried: [])), ["a", "b"])
        XCTAssertEqual(texts(outbox.toSend(carried: [])), ["first", "second"])
    }

    func testALaterWordAboutASessionTakesThePlaceOfTheEarlier() {
        var outbox = WatchOutbox()
        outbox.keep(id: "a", json: "as the session ended")
        outbox.keep(id: "a", json: "with the final numbers")

        XCTAssertEqual(texts(outbox.toSend(carried: [])), ["with the final numbers"])
    }

    func testWhatTheSystemAlreadyCarriesIsNotHandedOverAgain() {
        var outbox = WatchOutbox()
        outbox.keep(id: "a", json: "first")
        outbox.keep(id: "b", json: "second")

        let toSend = outbox.toSend(carried: [(id: "a", json: "first")])

        XCTAssertEqual(ids(toSend), ["b"])
    }

    func testANewerWordGoesEvenWhileTheOlderIsOnItsWay() {
        var outbox = WatchOutbox()
        outbox.keep(id: "a", json: "with the final numbers")

        let toSend = outbox.toSend(carried: [(id: "a", json: "as the session ended")])

        XCTAssertEqual(texts(toSend), ["with the final numbers"])
    }

    func testADeliveredMessageStopsWaiting() {
        var outbox = WatchOutbox()
        outbox.keep(id: "a", json: "first")
        outbox.keep(id: "b", json: "second")

        outbox.delivered(id: "a", json: "first")

        XCTAssertEqual(outbox.waiting, ["b": "second"])
    }

    func testADeliveryOfOlderWordsLeavesTheNewerWaiting() {
        var outbox = WatchOutbox()
        outbox.keep(id: "a", json: "with the final numbers")

        outbox.delivered(id: "a", json: "as the session ended")
        XCTAssertEqual(outbox.waiting, ["a": "with the final numbers"])

        outbox.delivered(id: "a", json: "with the final numbers")
        XCTAssertTrue(outbox.waiting.isEmpty)
    }

    func testADeliveryNobodyWaitsForChangesNothing() {
        var outbox = WatchOutbox(["a": "first"])

        outbox.delivered(id: "z", json: "first")

        XCTAssertEqual(outbox, WatchOutbox(["a": "first"]))
    }

    func testTheListComesBackFromWhereItWasStored() {
        var outbox = WatchOutbox()
        outbox.keep(id: "a", json: "first")

        XCTAssertEqual(WatchOutbox(outbox.waiting), outbox)
    }

    func testTheEnvelopeCarriesTheIdAndTheText() throws {
        let wrapped = WatchEnvelope.wrap(id: "a", json: "first")
        let unwrapped = try XCTUnwrap(WatchEnvelope.unwrap(wrapped))

        XCTAssertEqual(unwrapped.id, "a")
        XCTAssertEqual(unwrapped.json, "first")
        XCTAssertEqual(wrapped[WatchEnvelope.messageKey] as? String, "first")
        XCTAssertEqual(WatchEnvelope.messageKey, "message", "the phone reads the text under this name")
    }

    func testADictionaryOfSomethingElseIsNoEnvelope() {
        XCTAssertNil(WatchEnvelope.unwrap([:]))
        XCTAssertNil(WatchEnvelope.unwrap(["id": "a"]))
        XCTAssertNil(WatchEnvelope.unwrap(["id": "a", "message": 5]))
    }
}
