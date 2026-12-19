namespace Diarion.Services.WhatsNew;

/// <summary>
/// Where the install remembers which release's news its person has been told. A plain preference
/// of the install and not the keychain: a reinstall begins with onboarding, which shows everything,
/// so there is nothing to carry across it.
/// </summary>
public interface IWhatsNewStore
{
    /// <summary>The release whose news was told last, or null when none ever was.</summary>
    string? SeenRelease { get; set; }
}

/// <summary>
/// The news of the release a person has just updated to. It is told once, by a card on the home
/// screen, to someone who had the app before that release (the owner, 2026-12-17: an unobtrusive
/// notice in the app's own look about new features for the people who already use it). Whoever
/// installs the app fresh is never told: for them nothing is new, and onboarding has shown it all.
/// </summary>
public interface IWhatsNewService
{
    /// <summary>True while the news of the current release waits to be told.</summary>
    bool IsPending { get; }

    /// <summary>The person has read the card or gone to look: it does not come back.</summary>
    void MarkSeen();
}
