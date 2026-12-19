using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Diarion.Services.Store;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The state table of spec 15, R1.3, one row per test. The store is a fake that answers from
/// lists and counts how often it was asked; "never asked" is a result in its own right here.
/// </summary>
public class EntitlementServiceTests
{
    private static readonly DateTime Now = new(2026, 10, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly AccessState LegacyOpenEnded = AccessState.LegacyUntil(DateTime.MaxValue);
    private const string CacheKey = "access.entitlement";

    private readonly FakeStoreClient _client = new();
    private readonly InMemoryEntitlementStore _store = new();
    private readonly FakeLegacyAccessDetector _legacy = new();
    private readonly FakeTimeProvider _clock = new(Now);

    private EntitlementService Create() => new(_client, _store, _legacy, _clock);

    private static StoreEntitlement Entitlement(
        DateTime? expiresAt,
        string productId = StoreCatalog.BaseYearly,
        StoreOfferType offer = StoreOfferType.None,
        DateTime? revokedAt = null) =>
        new(productId, expiresAt, offer, StoreEnvironment.Production, revokedAt);

    private static SubscriptionStatus Status(
        SubscriptionRenewalState state,
        bool willAutoRenew = true,
        DateTime? graceUntil = null,
        string productId = StoreCatalog.BaseYearly) =>
        new(productId, state, willAutoRenew, graceUntil);

    [Fact]
    public async Task Any_subscription_the_store_reports_is_remembered_even_after_it_lapses()
    {
        var service = Create();
        await service.RefreshAsync();
        _store.Values.Should().NotContainKey(EntitlementService.HadSubscriptionKey, "nothing reported yet");

        _client.Statuses.Add(Status(SubscriptionRenewalState.Expired, willAutoRenew: false));
        await service.RefreshAsync();

        service.Current.Should().Be(AccessState.ReadOnly);
        _store.Values[EntitlementService.HadSubscriptionKey].Should().Be("1");

        _client.Statuses.Clear();
        await service.RefreshAsync();
        _store.Values.Should().ContainKey(EntitlementService.HadSubscriptionKey, "never cleared");
    }

    [Fact]
    public void A_fresh_install_with_a_store_is_read_only_until_the_store_answers()
    {
        Create().Current.Should().Be(AccessState.ReadOnly);
    }

    [Fact]
    public async Task A_platform_without_a_store_may_write_and_is_never_asked()
    {
        _client.IsAvailable = false;
        var service = Create();

        service.Current.Should().Be(AccessState.StoreUnavailable);
        await service.RefreshAsync();

        service.Current.Should().Be(AccessState.StoreUnavailable);
        _client.EntitlementCalls.Should().Be(0);
    }

    [Fact]
    public async Task A_known_legacy_user_is_restored_before_the_store_is_asked()
    {
        _legacy.IsKnownLegacy = true;
        var service = Create();

        service.Current.Should().Be(LegacyOpenEnded);
        _client.EntitlementCalls.Should().Be(0);

        await service.RefreshAsync();

        service.Current.Should().Be(LegacyOpenEnded, "a store with nothing to say changes nothing");
    }

    [Fact]
    public void A_legacy_user_on_the_first_paid_launch_is_legacy_from_construction()
    {
        // The real detector, not the fake: this is the path from install evidence to the first frame.
        var evidence = new FakeInstallEvidence { IsFirstLaunchOfPaidEra = true, OnboardingCompletedBeforeThisLaunch = true };
        var service = new EntitlementService(_client, _store, new LegacyAccessDetector(_store, _client, evidence, _clock), _clock);

        service.Current.Should().Be(AccessState.LegacyUntil(Now.AddDays(StoreCatalog.LegacyFreeDays)));
        _client.AppTransactionCalls.Should().Be(0);
    }

    [Fact]
    public async Task Legacy_wins_over_a_live_Base_subscription()
    {
        // Bought to support the app: it gives nothing the free months do not, so nothing changes.
        _legacy.EvaluateResult = true;
        _client.Entitlements.Add(Entitlement(Now.AddDays(30)));
        var service = Create();

        await service.RefreshAsync();

        service.Current.Should().Be(LegacyOpenEnded);
    }

    [Theory]
    [InlineData(StoreOfferType.None, AccessSource.Subscription)]
    [InlineData(StoreOfferType.Introductory, AccessSource.Trial)]
    public async Task A_legacy_user_who_takes_Plus_has_Plus_inside_the_free_months(StoreOfferType offer, AccessSource source)
    {
        // The Plus amendment of 2026-12-10: the free months promise writing, and Plus is more than writing.
        _legacy.IsKnownLegacy = true;
        var service = Create();
        _client.Entitlements.Add(Entitlement(Now.AddDays(30), StoreCatalog.PlusYearly, offer));
        _client.Statuses.Add(Status(SubscriptionRenewalState.Subscribed, productId: StoreCatalog.PlusYearly));

        await service.RefreshAsync();

        service.Current.CanWrite.Should().BeTrue();
        service.Current.Tier.Should().Be(AccessTier.Plus);
        service.Current.Source.Should().Be(source);
        service.Current.HasWorkouts.Should().BeTrue();
    }

    [Fact]
    public async Task When_that_Plus_ends_the_free_months_stand_again()
    {
        _legacy.IsKnownLegacy = true;
        var service = Create();
        _client.Entitlements.Add(Entitlement(Now.AddDays(3), StoreCatalog.PlusMonthly, StoreOfferType.Introductory));
        _client.Statuses.Add(Status(SubscriptionRenewalState.Subscribed, productId: StoreCatalog.PlusMonthly));
        await service.RefreshAsync();
        service.Current.Tier.Should().Be(AccessTier.Plus);

        // The trial was cancelled and ran out: the store has no live entitlement left.
        _client.Entitlements.Clear();
        _client.Statuses.Clear();
        _client.Statuses.Add(Status(SubscriptionRenewalState.Expired, willAutoRenew: false, productId: StoreCatalog.PlusMonthly));
        _clock.Advance(TimeSpan.FromDays(4));
        await service.RefreshAsync();

        service.Current.Should().Be(LegacyOpenEnded, "the free months were never the subscription's to take");
    }

    [Fact]
    public async Task A_legacy_user_with_Plus_has_it_from_the_first_frame_of_the_next_launch()
    {
        _legacy.IsKnownLegacy = true;
        _client.Entitlements.Add(Entitlement(Now.AddDays(30), StoreCatalog.PlusYearly));
        _client.Statuses.Add(Status(SubscriptionRenewalState.Subscribed, productId: StoreCatalog.PlusYearly));
        await Create().RefreshAsync();

        var next = Create();

        next.Current.Tier.Should().Be(AccessTier.Plus, "the last answer of the store is kept, as for everyone");
    }

    [Fact]
    public async Task A_store_that_does_not_answer_takes_nothing_from_a_legacy_user()
    {
        _legacy.IsKnownLegacy = true;
        _client.Failure = new StoreException("offline");
        var service = Create();

        await service.RefreshAsync();

        service.Current.Should().Be(LegacyOpenEnded);
    }

    [Fact]
    public async Task A_legacy_user_where_there_is_no_store_is_legacy_and_the_store_is_never_asked()
    {
        _legacy.IsKnownLegacy = true;
        _client.IsAvailable = false;
        var service = Create();

        await service.RefreshAsync();

        service.Current.Should().Be(LegacyOpenEnded);
        _client.EntitlementCalls.Should().Be(0);
    }

    [Fact]
    public async Task The_free_months_of_a_legacy_user_end_on_their_date_and_the_store_takes_over()
    {
        // Owner, 2026-10-25: 1.0 users write for free for three months, then like everyone else.
        var until = Now.AddDays(StoreCatalog.LegacyFreeDays);
        _legacy.IsKnownLegacy = true;
        _legacy.LegacyUntilOverride = until;
        var service = Create();

        service.Current.Should().Be(AccessState.LegacyUntil(until));

        _clock.Advance(TimeSpan.FromDays(StoreCatalog.LegacyFreeDays).Add(TimeSpan.FromMinutes(1)));
        await service.RefreshAsync();

        service.Current.Should().Be(AccessState.ReadOnly, "nothing was bought");
        _client.EntitlementCalls.Should().Be(1, "after the free months the store is the authority");
    }

    [Fact]
    public async Task A_legacy_user_who_subscribed_is_a_subscriber_once_the_free_months_are_over()
    {
        _legacy.IsKnownLegacy = true;
        _legacy.LegacyUntilOverride = Now.AddDays(-1);
        _client.Entitlements.Add(Entitlement(Now.AddDays(30), StoreCatalog.BaseQuarterly));
        _client.Statuses.Add(Status(SubscriptionRenewalState.Subscribed, productId: StoreCatalog.BaseQuarterly));
        var service = Create();

        await service.RefreshAsync();

        service.Current.Source.Should().Be(AccessSource.Subscription);
        service.Current.Tier.Should().Be(AccessTier.Base);
    }

    [Fact]
    public void A_legacy_user_past_their_date_is_read_only_from_construction_not_legacy()
    {
        _legacy.IsKnownLegacy = true;
        _legacy.LegacyUntilOverride = Now.AddDays(-1);

        Create().Current.Should().Be(AccessState.ReadOnly);
    }

    [Fact]
    public async Task An_active_yearly_subscription_grants_base_and_is_cached()
    {
        _client.Entitlements.Add(Entitlement(Now.AddDays(30)));
        _client.Statuses.Add(Status(SubscriptionRenewalState.Subscribed));
        var service = Create();

        await service.RefreshAsync();

        service.Current.Should().Be(new AccessState(true, AccessTier.Base, AccessSource.Subscription, Now.AddDays(30), true));
        _store.Values.Should().ContainKey(CacheKey);
    }

    [Fact]
    public async Task An_introductory_offer_is_reported_as_a_trial()
    {
        _client.Entitlements.Add(Entitlement(Now.AddDays(14), offer: StoreOfferType.Introductory));
        _client.Statuses.Add(Status(SubscriptionRenewalState.Subscribed));
        var service = Create();

        await service.RefreshAsync();

        service.Current.CanWrite.Should().BeTrue();
        service.Current.Source.Should().Be(AccessSource.Trial);
        service.Current.Tier.Should().Be(AccessTier.Base);
    }

    [Fact]
    public async Task A_revoked_entitlement_is_read_only_in_the_same_call()
    {
        _client.Entitlements.Add(Entitlement(Now.AddDays(30), revokedAt: Now.AddDays(-1)));
        _client.Statuses.Add(Status(SubscriptionRenewalState.Revoked));
        var service = Create();

        await service.RefreshAsync();

        service.Current.CanWrite.Should().BeFalse();
        service.Current.Source.Should().Be(AccessSource.None);
    }

    [Fact]
    public async Task A_grace_period_keeps_access_after_the_expiry_date()
    {
        _client.Entitlements.Add(Entitlement(Now.AddDays(-1)));
        _client.Statuses.Add(Status(SubscriptionRenewalState.InGracePeriod, graceUntil: Now.AddDays(5)));
        var service = Create();

        await service.RefreshAsync();

        service.Current.CanWrite.Should().BeTrue();
        service.Current.Source.Should().Be(AccessSource.GracePeriod);
        service.Current.ExpiresAt.Should().Be(Now.AddDays(5));
    }

    [Fact]
    public async Task Expired_without_a_grace_period_is_read_only()
    {
        _client.Entitlements.Add(Entitlement(Now.AddDays(-1)));
        _client.Statuses.Add(Status(SubscriptionRenewalState.Expired, willAutoRenew: false));
        var service = Create();

        await service.RefreshAsync();

        service.Current.CanWrite.Should().BeFalse();
        service.Current.ExpiresAt.Should().Be(Now.AddDays(-1), "the subscription screen still says when it ended");
    }

    [Fact]
    public async Task A_store_failure_keeps_the_last_state_until_it_expires_by_itself()
    {
        _client.Entitlements.Add(Entitlement(Now.AddDays(3)));
        _client.Statuses.Add(Status(SubscriptionRenewalState.Subscribed));
        var service = Create();
        await service.RefreshAsync();

        _client.Failure = new StoreException("offline");
        await service.RefreshAsync();
        service.Current.CanWrite.Should().BeTrue("no answer is not a downgrade");

        _clock.Advance(TimeSpan.FromDays(4));
        await service.RefreshAsync();
        service.Current.CanWrite.Should().BeFalse("but time still passes on the cached state");
    }

    [Fact]
    public async Task The_cached_state_survives_a_cold_start_without_asking_the_store()
    {
        _client.Entitlements.Add(Entitlement(Now.AddDays(30)));
        _client.Statuses.Add(Status(SubscriptionRenewalState.Subscribed));
        await Create().RefreshAsync();

        var restarted = Create();

        restarted.Current.CanWrite.Should().BeTrue();
        restarted.Current.Source.Should().Be(AccessSource.Subscription);
        _client.EntitlementCalls.Should().Be(1);
    }

    [Fact]
    public async Task The_cached_state_expires_on_a_cold_start_too()
    {
        _client.Entitlements.Add(Entitlement(Now.AddDays(3)));
        _client.Statuses.Add(Status(SubscriptionRenewalState.Subscribed));
        await Create().RefreshAsync();

        _clock.Advance(TimeSpan.FromDays(4));

        Create().Current.CanWrite.Should().BeFalse();
    }

    [Fact]
    public async Task No_entitlements_clears_the_cache()
    {
        _client.Entitlements.Add(Entitlement(Now.AddDays(30)));
        _client.Statuses.Add(Status(SubscriptionRenewalState.Subscribed));
        var service = Create();
        await service.RefreshAsync();

        _client.Entitlements.Clear();
        _client.Statuses.Clear();
        await service.RefreshAsync();

        service.Current.Should().Be(AccessState.ReadOnly);
        _store.Values.Should().NotContainKey(CacheKey);
    }

    [Fact]
    public void A_corrupt_cache_is_ignored_not_fatal()
    {
        _store.Set(CacheKey, "not json");

        Create().Current.Should().Be(AccessState.ReadOnly);
    }

    [Fact]
    public async Task The_highest_tier_wins_when_both_are_present()
    {
        _client.Entitlements.Add(Entitlement(Now.AddDays(30), StoreCatalog.BaseMonthly));
        _client.Entitlements.Add(Entitlement(Now.AddDays(10), StoreCatalog.PlusMonthly));
        var service = Create();

        await service.RefreshAsync();

        service.Current.Tier.Should().Be(AccessTier.Plus);
        service.Current.HasAi.Should().BeTrue();
    }

    [Fact]
    public async Task An_old_refund_does_not_hide_a_live_renewal()
    {
        _client.Entitlements.Add(Entitlement(Now.AddDays(-300), revokedAt: Now.AddDays(-310)));
        _client.Entitlements.Add(Entitlement(Now.AddDays(30)));
        var service = Create();

        await service.RefreshAsync();

        service.Current.CanWrite.Should().BeTrue();
    }

    [Fact]
    public void Only_plus_has_ai()
    {
        AccessState.LegacyUntil(Now).HasAi.Should().BeFalse("1.0 users keep 1.0, not the AI tier");
        new AccessState(true, AccessTier.Base, AccessSource.Subscription, null, true).HasAi.Should().BeFalse();
        new AccessState(true, AccessTier.Plus, AccessSource.Subscription, null, true).HasAi.Should().BeTrue();
    }

    [Fact]
    public async Task Changed_fires_only_when_the_state_differs()
    {
        _client.Entitlements.Add(Entitlement(Now.AddDays(30)));
        _client.Statuses.Add(Status(SubscriptionRenewalState.Subscribed));
        var service = Create();
        var changes = new List<AccessState>();
        service.Changed += changes.Add;

        await service.RefreshAsync();
        await service.RefreshAsync();

        changes.Should().ContainSingle().Which.CanWrite.Should().BeTrue();
    }

    [Fact]
    public void A_transaction_update_from_the_store_triggers_a_refresh()
    {
        var service = Create();
        service.Current.CanWrite.Should().BeFalse();

        _client.Entitlements.Add(Entitlement(Now.AddDays(30)));
        _client.Statuses.Add(Status(SubscriptionRenewalState.Subscribed));
        _client.RaiseTransactionsChanged();

        SpinWait.SpinUntil(() => service.Current.CanWrite, TimeSpan.FromSeconds(2)).Should().BeTrue();
    }

    [Fact]
    public async Task Disposing_unsubscribes_from_the_store()
    {
        var service = Create();
        service.Dispose();

        _client.Entitlements.Add(Entitlement(Now.AddDays(30)));
        _client.RaiseTransactionsChanged();
        await Task.Delay(50);

        service.Current.CanWrite.Should().BeFalse();
    }
}
