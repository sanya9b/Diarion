import SwiftUI

/// The colours of the brand the watch uses, the same values as Resources/Styles/Colors.xaml of the
/// phone app. The screens are monochrome, with two accents: Sage for a session done, Coral for the
/// last three seconds of a stretch (the owner's word, 2026-12-10: the dial counts them in red).
enum Brand {
    /// #22282C
    static let midnight = Color(red: 34.0 / 255.0, green: 40.0 / 255.0, blue: 44.0 / 255.0)
    /// #929FA7
    static let ocean = Color(red: 146.0 / 255.0, green: 159.0 / 255.0, blue: 167.0 / 255.0)
    /// #E9E7E1
    static let earth = Color(red: 233.0 / 255.0, green: 231.0 / 255.0, blue: 225.0 / 255.0)
    /// #8FA083
    static let sage = Color(red: 143.0 / 255.0, green: 160.0 / 255.0, blue: 131.0 / 255.0)
    /// #C26D53
    static let coral = Color(red: 194.0 / 255.0, green: 109.0 / 255.0, blue: 83.0 / 255.0)
}
