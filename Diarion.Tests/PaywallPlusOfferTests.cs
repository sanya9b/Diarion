using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Store;
using Diarion.ViewModels;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The paywall selling the second tier (spec 15, the Plus amendment of 2026-12-10; spec 22, D14).
/// The Base offer keeps its own tests in <see cref="PaywallViewModelTests"/>.
/// </summary>
public class PaywallPlusOfferTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

    private readonly FakeStoreClient _store = new();
    private readonly InMemoryEntitlementStore _keychain = new();
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly Mock<IExternalLinkService> _links = new();
    private readonly EntitlementService _entitlements;

    public PaywallPlusOfferTests()
    {
        _entitlements = new EntitlementService(_store, _keychain, new FakeLegacyAccessDetector(), _clock);
    }

    private PaywallViewModel CreatePlus() => new(_store, _entitlements, _links.Object) { Offer = PaywallOffer.Plus };

    private static StoreProduct Product(string id, decimal price, SubscriptionPeriodUnit unit, bool eligible = true) =>
        new(id, id, "$" + price.ToString(CultureInfo.InvariantCulture), price, "USD",
            new SubscriptionPeriod(unit, 1),
            new StoreIntroOffer(StoreIntroOfferKind.FreeTrial, new SubscriptionPeriod(SubscriptionPeriodUnit.Day, 3), 1, 0m, "$0"),
            eligible);

    /// <summary>Both tiers in the store: Base as priced on 2026-10-25, Plus as priced on 2026-12-10.</summary>
    private void OfferBothTiers(bool eligible = true)
    {
        _store.Products.Add(Product(StoreCatalog.BaseMonthly, 1.99m, SubscriptionPeriodUnit.Month, eligible));
        _store.Products.Add(Product(StoreCatalog.BaseQuarterly, 4.99m, SubscriptionPeriodUnit.Month, eligible));
        _store.Products.Add(Product(StoreCatalog.BaseYearly, 11.99m, SubscriptionPeriodUnit.Year, eligible));
        _store.Products.Add(Product(StoreCatalog.PlusMonthly, 4.99m, SubscriptionPeriodUnit.Month, eligible));
        _store.Products.Add(Product(StoreCatalog.PlusQuarterly, 12.99m, SubscriptionPeriodUnit.Month, eligible));
        _store.Products.Add(Product(StoreCatalog.PlusYearly, 29.99m, SubscriptionPeriodUnit.Year, eligible));
    }

    private void Own(string productId, StoreOfferType offer = StoreOfferType.None)
    {
        _store.Entitlements.Clear();
        _store.Statuses.Clear();
        _store.Entitlements.Add(new StoreEntitlement(productId, Now.AddDays(30), offer, StoreEnvironment.Sandbox, null));
        _store.Statuses.Add(new SubscriptionStatus(productId, SubscriptionRenewalState.Subscribed, true, null));
    }

    [Fact]
    public void TheSheet_SellsBase_UnlessToldOtherwise()
    {
        var vm = new PaywallViewModel(_store, _entitlements, _links.Object);

        vm.Offer.Should().Be(PaywallOffer.Base);
        vm.Headline.Should().Be(AppResources.PaywallTitle);
        vm.Subtitle.Should().Be(AppResources.PaywallSubtitle);
    }

    [Fact]
    public async Task ThePlusOffer_ShowsTheThreePlusPlans_TheYearFirst_UnderItsOwnHeadline()
    {
        OfferBothTiers();
        var vm = CreatePlus();

        await vm.LoadCommand.ExecuteAsync(null);

        vm.Plans.Select(p => p.ProductId).Should().Equal(StoreCatalog.PlusYearly, StoreCatalog.PlusQuarterly, StoreCatalog.PlusMonthly);
        vm.SelectedPlan!.ProductId.Should().Be(StoreCatalog.PlusYearly);
        vm.Headline.Should().Be(AppResources.PaywallPlusTitle);
        vm.Subtitle.Should().Be(AppResources.PaywallPlusSubtitle);
    }

    [Fact]
    public async Task ThePlusPlans_CarryDiscountsCountedFromThePlusMonth()
    {
        OfferBothTiers();
        var vm = CreatePlus();

        await vm.LoadCommand.ExecuteAsync(null);

        // $29.99 against twelve times $4.99: a half. $12.99 against three times $4.99: 13 %.
        vm.Plans[0].Badge.Should().Be(string.Format(AppResources.PaywallDiscountFormat, 50));
        vm.Plans[1].Badge.Should().Be(string.Format(AppResources.PaywallDiscountFormat, 13));
        vm.Plans[2].HasBadge.Should().BeFalse();
    }

    [Fact]
    public async Task WhoeverHadTheTrialOnBase_IsNotToldPlusStartsFree()
    {
        OfferBothTiers(eligible: false);
        var vm = CreatePlus();

        await vm.LoadCommand.ExecuteAsync(null);

        vm.Plans.Should().OnlyContain(p => !p.HasTrial);
        vm.PurchaseButtonText.Should().Be(AppResources.PaywallSubscribeButton);
    }

    [Fact]
    public async Task BuyingPlus_AsksTheStoreForThePlusProduct_AndCloses()
    {
        OfferBothTiers();
        Own(StoreCatalog.BaseYearly);
        await _entitlements.RefreshAsync();
        var vm = CreatePlus();
        var closed = false;
        vm.Closed = () => closed = true;
        await vm.LoadCommand.ExecuteAsync(null);

        Own(StoreCatalog.PlusYearly);
        _store.NextPurchaseOutcome = PurchaseOutcome.Purchased(_store.Entitlements[0]);
        await vm.PurchaseCommand.ExecuteAsync(null);

        _store.PurchasedProductIds.Should().Equal(StoreCatalog.PlusYearly);
        _entitlements.Current.Tier.Should().Be(AccessTier.Plus);
        closed.Should().BeTrue();
    }

    [Fact]
    public async Task ThePlusSheet_StaysOverBase_AndGoesWhenPlusArrives()
    {
        OfferBothTiers();
        var vm = CreatePlus();
        var closed = false;
        vm.Closed = () => closed = true;
        await vm.LoadCommand.ExecuteAsync(null);

        // Base bought on another device: writing is allowed now, and Plus is still not had.
        Own(StoreCatalog.BaseMonthly);
        await _entitlements.RefreshAsync();
        _entitlements.Current.CanWrite.Should().BeTrue();
        closed.Should().BeFalse();

        Own(StoreCatalog.PlusMonthly);
        await _entitlements.RefreshAsync();
        closed.Should().BeTrue();
    }

    [Fact]
    public async Task RestoringWithOnlyBase_SaysNoPlusWasFound()
    {
        OfferBothTiers();
        Own(StoreCatalog.BaseYearly);
        var vm = CreatePlus();
        var closed = false;
        vm.Closed = () => closed = true;

        await vm.RestoreCommand.ExecuteAsync(null);

        closed.Should().BeFalse();
        vm.Message.Should().Be(AppResources.PaywallPlusRestoreNothingFound);
    }

    [Fact]
    public async Task RestoringPlus_Closes()
    {
        Own(StoreCatalog.PlusQuarterly);
        var vm = CreatePlus();
        var closed = false;
        vm.Closed = () => closed = true;

        await vm.RestoreCommand.ExecuteAsync(null);

        closed.Should().BeTrue();
    }

    [Fact]
    public async Task AStoreWithoutThePlusProducts_SaysHowManyWereAskedFor()
    {
        // What a build shows until the owner creates the products in App Store Connect.
        _store.Products.Add(Product(StoreCatalog.BaseMonthly, 1.99m, SubscriptionPeriodUnit.Month));
        var vm = CreatePlus();

        await vm.LoadCommand.ExecuteAsync(null);

        vm.HasPlans.Should().BeFalse();
        vm.Message.Should().Contain($"0 of {StoreCatalog.PlusProductIds.Count} products");
    }
}
