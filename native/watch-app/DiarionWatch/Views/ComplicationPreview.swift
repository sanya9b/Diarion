#if targetEnvironment(simulator)
import SwiftUI

/// For the pictures CI takes (`-screen complication`): what the watch-face complication is made
/// of, on a screen of the app, since nothing can put a complication on a simulator's face from a
/// script. It shows that the symbol and the words are there; how a face draws them, only a watch
/// shows. Never compiled for a watch.
struct ComplicationPreview: View {
    var body: some View {
        VStack(spacing: 10) {
            HStack(spacing: 12) {
                ComplicationGlyph()
                    .frame(width: 44, height: 44)
                    .background(Circle().fill(Color.white.opacity(0.18)))
                ComplicationLine()
                    .font(.footnote)
            }

            ComplicationRow()
                .padding(8)
                .background(RoundedRectangle(cornerRadius: 12).fill(ComplicationFace.background))

            Text(ComplicationFace.about)
                .font(.footnote)
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
        }
        .padding(.horizontal, 6)
    }
}
#endif
