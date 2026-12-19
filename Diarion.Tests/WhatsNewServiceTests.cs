using Diarion.Services.Store;
using Diarion.Services.WhatsNew;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// Who is told the news of a release: someone who had the app before it, once. A fresh install is
/// never told, now or after it has finished onboarding.
/// </summary>
public class WhatsNewServiceTests
{
    private readonly MemoryStore _store = new();

    private WhatsNewService Create(bool hadTheAppBefore) =>
        new(_store, new Evidence(hadTheAppBefore));

    [Fact]
    public void Someone_who_updates_is_told_until_they_have_seen_it()
    {
        var service = Create(hadTheAppBefore: true);
        service.IsPending.Should().BeTrue();

        service.MarkSeen();

        service.IsPending.Should().BeFalse();
        _store.SeenRelease.Should().Be(WhatsNewService.CurrentRelease);
        Create(hadTheAppBefore: true).IsPending.Should().BeFalse("it is remembered across launches");
    }

    [Fact]
    public void A_fresh_install_is_never_told_not_even_after_onboarding()
    {
        Create(hadTheAppBefore: false).IsPending.Should().BeFalse();

        // The next launch finds onboarding completed, and still has nothing to tell.
        Create(hadTheAppBefore: true).IsPending.Should().BeFalse();
    }

    [Fact]
    public void The_news_of_an_earlier_release_does_not_count_as_this_one()
    {
        _store.SeenRelease = "1.3";

        Create(hadTheAppBefore: true).IsPending.Should().BeTrue();
    }

    [Fact]
    public void Being_asked_does_not_mark_it_seen()
    {
        var service = Create(hadTheAppBefore: true);

        _ = service.IsPending;

        _store.SeenRelease.Should().BeNull();
    }

    private sealed class MemoryStore : IWhatsNewStore
    {
        public string? SeenRelease { get; set; }
    }

    private sealed class Evidence : IInstallEvidence
    {
        public Evidence(bool onboardingCompletedBeforeThisLaunch) =>
            OnboardingCompletedBeforeThisLaunch = onboardingCompletedBeforeThisLaunch;

        public bool IsFirstLaunchOfPaidEra => false;

        public bool OnboardingCompletedBeforeThisLaunch { get; }
    }
}
