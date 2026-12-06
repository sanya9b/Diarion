using Foundation;

namespace Diarion;

/// <summary>
/// The scene half of the launch. UIKit closes an app built with the iOS 27 SDK right after the
/// splash screen when it has no scene delegate ("UIScene life cycle is required for apps built
/// with this SDK"), so this class and the UIApplicationSceneManifest in Info.plist that names it
/// are what let the app start at all. MAUI's base class creates the window and forwards the
/// scene's callbacks; <see cref="AppDelegate"/> stays as it is and still builds the MauiApp.
/// </summary>
/// <remarks>
/// The registered name is the one Info.plist carries (UISceneDelegateClassName); the
/// ios-submission-metadata job in ci.yml fails when the two drift apart.
/// </remarks>
[Register("SceneDelegate")]
public class SceneDelegate : MauiUISceneDelegate
{
}
