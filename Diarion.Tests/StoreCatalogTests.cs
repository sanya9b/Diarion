using Diarion.Services.Store;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>The product identifiers and the tier each of them buys (spec 15, R1.1; the Plus amendment of 2026-12-10).</summary>
public class StoreCatalogTests
{
    [Fact]
    public void Plus_HasTheSameThreeDurationsAsBase()
    {
        StoreCatalog.BaseProductIds.Should().Equal(
            "diarion.base.monthly", "diarion.base.quarterly", "diarion.base.yearly");
        StoreCatalog.PlusProductIds.Should().Equal(
            "diarion.plus.monthly", "diarion.plus.quarterly", "diarion.plus.yearly");
    }

    [Fact]
    public void TheStatusQuery_AsksAboutEveryProductOfBothTiers()
    {
        StoreCatalog.AllProductIds.Should().Equal([.. StoreCatalog.BaseProductIds, .. StoreCatalog.PlusProductIds]);
        StoreCatalog.AllProductIds.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void EveryProduct_BuysItsTier()
    {
        StoreCatalog.BaseProductIds.Should().OnlyContain(id => StoreCatalog.TierOf(id) == AccessTier.Base);
        StoreCatalog.PlusProductIds.Should().OnlyContain(id => StoreCatalog.TierOf(id) == AccessTier.Plus);
    }

    [Fact]
    public void AnUnknownProduct_BuysNothing()
    {
        StoreCatalog.TierOf("diarion.pro.lifetime").Should().Be(AccessTier.None);
        StoreCatalog.TierOf(string.Empty).Should().Be(AccessTier.None);
    }
}
