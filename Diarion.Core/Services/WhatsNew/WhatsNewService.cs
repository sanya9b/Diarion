using Diarion.Services.Store;

namespace Diarion.Services.WhatsNew;

public sealed class WhatsNewService : IWhatsNewService
{
    /// <summary>
    /// The release whose news the card carries. It changes together with the card's words
    /// (<c>WhatsNewText</c>, <c>WhatsNewTextNoHealth</c>) and with where its button leads; a release
    /// with nothing to tell leaves all three alone, and nobody is shown anything.
    /// </summary>
    public const string CurrentRelease = "1.4";

    private readonly IWhatsNewStore _store;

    /// <summary>
    /// Resolved at startup, next to the install evidence and for the same reason: before onboarding
    /// can complete in this launch. A fresh install is marked as told at once, so the card cannot
    /// come later to someone for whom nothing was ever new.
    /// </summary>
    public WhatsNewService(IWhatsNewStore store, IInstallEvidence evidence)
    {
        _store = store;
        if (!evidence.OnboardingCompletedBeforeThisLaunch)
        {
            _store.SeenRelease = CurrentRelease;
        }
    }

    public bool IsPending => _store.SeenRelease != CurrentRelease;

    public void MarkSeen() => _store.SeenRelease = CurrentRelease;
}
