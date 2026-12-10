// swift-tools-version: 5.9
// The rules of a workout for the watch (spec 22, R15): the catalogue file, read; the session laid out
// second by second. The same rules live in C# (Diarion.Core/Services/Workouts), and both are held to
// the examples in Diarion.Tests/Fixtures/workout-timelines. Foundation only, so `swift test` runs on
// the macOS runner without a simulator: a rule that drifted costs a minute there, not a workout that
// counts differently on the wrist.
import PackageDescription

let package = Package(
    name: "DiarionWatchCore",
    platforms: [.watchOS(.v10), .iOS(.v16), .macOS(.v13)],
    products: [
        .library(name: "DiarionWatchCore", targets: ["DiarionWatchCore"])
    ],
    targets: [
        .target(name: "DiarionWatchCore"),
        .testTarget(name: "DiarionWatchCoreTests", dependencies: ["DiarionWatchCore"])
    ]
)
