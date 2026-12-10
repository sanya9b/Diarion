import AVFoundation
import DiarionWatchCore

/// The sounds of the last seconds of a stretch (the owner's word, 2026-12-10): a short beep at
/// three, at two and at one, and a long one as the stretch ends. They come from the watch's own
/// speaker, or from headphones when those are on, beside whatever the person is listening to. The
/// two sounds are the project's own (tools/workouts/gen_signals.py --watch). Used from the main
/// thread only.
final class Beeper {
    private var players: [WorkoutBeep: AVAudioPlayer] = [:]

    /// Made ready when a session starts, so that the first beep is not a late one.
    func prepare() {
        guard players.isEmpty else {
            return
        }

        // Played the way a person's own audio is, and mixed with it. Not the long-form route: that
        // one waits for headphones, and a beep cannot wait.
        let session = AVAudioSession.sharedInstance()
        try? session.setCategory(.playback, mode: .default, options: [.mixWithOthers])
        try? session.setActive(true)

        for (beep, name) in [(WorkoutBeep.short, "beep-short"), (WorkoutBeep.long, "beep-long")] {
            guard let file = Bundle.main.url(forResource: name, withExtension: "wav"),
                  let player = try? AVAudioPlayer(contentsOf: file) else {
                continue
            }

            _ = player.prepareToPlay()
            players[beep] = player
        }
    }

    /// Plays the beep from its beginning: one that is still sounding starts again.
    func play(_ beep: WorkoutBeep) {
        guard let player = players[beep] else {
            return
        }

        player.currentTime = 0
        _ = player.play()
    }

    /// The session is over: the sound is given back to whoever else was playing.
    func rest() {
        try? AVAudioSession.sharedInstance().setActive(false, options: [.notifyOthersOnDeactivation])
    }
}
