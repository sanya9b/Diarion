using System;
using System.Collections.Generic;
using System.Linq;
using Diarion.Models;
using Diarion.Services;
using Diarion.ViewModels;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The real <see cref="MenuConfigurationService"/> rather than a mock: the point of most of these is
/// that the order onboarding writes matches the catalogue the quick menu actually renders, and a
/// stubbed catalogue would make every one of them pass by construction.
/// </summary>
public class OnboardingModuleServiceTests
{
    private static OnboardingModuleService CreateService() => new(new MenuConfigurationService());

    [Fact]
    public void GetModules_StartsWithEverythingSelected_ExceptTheCycleCalendar()
    {
        var modules = CreateService().GetModules();

        modules.Should().NotBeEmpty();
        modules.Where(m => m.Id != OnboardingModuleService.CycleId).Should().OnlyContain(m => m.IsSelected);
        modules.Should().OnlyContain(m => !string.IsNullOrWhiteSpace(m.Title));
        modules.Should().OnlyContain(m => !string.IsNullOrWhiteSpace(m.Description));
        modules.Select(m => m.Id).Should().OnlyHaveUniqueItems();
    }

    // ---- The cycle calendar (spec 24, A4) ----
    // Until 2026-12-20 a test here said the calendar is not offered at all, as the place where adding
    // it would get noticed. The owner decided to offer it: unchecked, right under Health, asking the
    // date of birth itself. What that decision guards is in the tests below.

    private static OnboardingModule Cycle(IReadOnlyList<OnboardingModule> modules)
        => modules.Single(m => m.Id == OnboardingModuleService.CycleId);

    private static readonly DateTime AnAdult = DateTime.Today.AddYears(-30);

    [Fact]
    public void GetModules_OffersTheCycleCalendar_Unchecked_RightUnderHealth()
    {
        var modules = CreateService().GetModules();
        var ids = modules.Select(m => m.Id).ToList();
        var cycle = Cycle(modules);

        cycle.IsSelected.Should().BeFalse("somebody who only taps Next must not get a reproductive-health feature switched on");
        ids.IndexOf(OnboardingModuleService.CycleId).Should().Be(ids.IndexOf(OnboardingModuleService.HealthId) + 1);
        cycle.Group.Should().Be(OnboardingModuleGroup.DailyEntry);
        cycle.RequiresId.Should().Be(OnboardingModuleService.HealthId);
        cycle.BirthDate.Should().NotBeNull();
        cycle.BirthDate!.HasDate.Should().BeFalse();
        modules.Where(m => m.Id != OnboardingModuleService.CycleId)
            .Should().OnlyContain(m => m.BirthDate == null && m.RequiresId == null, "no other row asks anything");
    }

    [Fact]
    public void Apply_WithTheCycleRowLeftUnchecked_WritesNothingAboutIt()
    {
        var service = CreateService();
        var fresh = new UserProfile();
        var keeping = new UserProfile { IsMenstrualTrackingEnabled = true, BirthDate = new DateTime(1994, 5, 2) };

        service.Apply(fresh, service.GetModules());
        service.Apply(keeping, service.GetModules());

        fresh.IsMenstrualTrackingEnabled.Should().BeFalse();
        fresh.BirthDate.Should().BeNull();
        keeping.IsMenstrualTrackingEnabled.Should().BeTrue("a row nobody touched must not switch off a calendar that is kept");
        keeping.BirthDate.Should().Be(new DateTime(1994, 5, 2));
    }

    [Fact]
    public void Apply_WithTheCycleRowTickedAndTheDateTold_SwitchesTheCalendarOn()
    {
        var service = CreateService();
        var modules = service.GetModules();
        var profile = new UserProfile();
        var cycle = Cycle(modules);
        cycle.IsSelected = true;
        cycle.BirthDate!.SetCommand.Execute(null);
        cycle.BirthDate.Date = AnAdult;

        service.Apply(profile, modules);

        profile.BirthDate.Should().Be(AnAdult);
        profile.IsMenstrualTrackingEnabled.Should().BeTrue();
        profile.IsCycleTrackingActive.Should().BeTrue("this is the flag every screen reads");
        profile.IsHealthBlockVisible.Should().BeTrue();
    }

    [Fact]
    public void Apply_WithTheCycleRowTickedButNoDate_LeavesTheCalendarOff()
    {
        var service = CreateService();
        var modules = service.GetModules();
        var profile = new UserProfile();
        Cycle(modules).IsSelected = true;

        service.Apply(profile, modules);

        profile.IsMenstrualTrackingEnabled.Should().BeFalse("it would otherwise appear by itself the day the date is told");
        profile.BirthDate.Should().BeNull();
    }

    [Fact]
    public void Apply_WithADateToldAndThenTakenBack_LeavesTheCalendarOff()
    {
        var service = CreateService();
        var modules = service.GetModules();
        var profile = new UserProfile();
        var cycle = Cycle(modules);
        cycle.IsSelected = true;
        cycle.BirthDate!.SetCommand.Execute(null);
        cycle.BirthDate.ClearCommand.Execute(null);

        service.Apply(profile, modules);

        profile.IsMenstrualTrackingEnabled.Should().BeFalse();
        profile.BirthDate.Should().BeNull("the default the picker opened on is nobody's date of birth");
    }

    [Theory]
    [InlineData(14, true)]
    [InlineData(13, false)]
    public void Apply_SwitchesTheCalendarOn_OnlyFromTheAgeItIsShownAt(int years, bool expected)
    {
        var service = CreateService();
        var modules = service.GetModules();
        var profile = new UserProfile();
        var cycle = Cycle(modules);
        var birthDate = DateTime.Today.AddYears(-years);
        cycle.IsSelected = true;
        cycle.BirthDate!.SetCommand.Execute(null);
        cycle.BirthDate.Date = birthDate;

        service.Apply(profile, modules);

        profile.IsMenstrualTrackingEnabled.Should().Be(expected);
        profile.BirthDate.Should().Be(birthDate, "the date was told either way");
    }

    [Fact]
    public void Apply_WithTheCycleRowTickedAndHealthUnchecked_LeavesTheCalendarOff()
    {
        // The screen never lets the two ticks disagree; this is the same rule for a list that did.
        var service = CreateService();
        var modules = service.GetModules();
        var profile = new UserProfile();
        var cycle = Cycle(modules);
        cycle.IsSelected = true;
        cycle.BirthDate!.SetCommand.Execute(null);
        cycle.BirthDate.Date = AnAdult;
        modules.Single(m => m.Id == OnboardingModuleService.HealthId).IsSelected = false;

        service.Apply(profile, modules);

        profile.IsHealthBlockVisible.Should().BeFalse();
        profile.IsMenstrualTrackingEnabled.Should().BeFalse("the calendar is recorded in the health block, which is off");
        profile.BirthDate.Should().BeNull();
    }

    [Fact]
    public void GetModules_IsBuiltFresh_SoSelectionsDoNotLeakBetweenCalls()
    {
        var service = CreateService();

        service.GetModules()[0].IsSelected = false;

        service.GetModules()[0].IsSelected.Should().BeTrue();
    }

    [Fact]
    public void Apply_UncheckedModule_HidesItsBlock()
    {
        var service = CreateService();
        var modules = service.GetModules();
        var profile = new UserProfile();

        modules.Single(m => m.Id == "Food").IsSelected = false;
        modules.Single(m => m.Id == "Reflection").IsSelected = false;

        service.Apply(profile, modules);

        profile.IsFoodBlockVisible.Should().BeFalse();
        profile.IsReflectionBlockVisible.Should().BeFalse();
        profile.IsMoodBlockVisible.Should().BeTrue();
        profile.IsSleepBlockVisible.Should().BeTrue();
        profile.IsHealthBlockVisible.Should().BeTrue();
        profile.IsGuidedPromptBlockVisible.Should().BeTrue();
        profile.IsHabitsBlockVisible.Should().BeTrue();
    }

    [Fact]
    public void Apply_HabitsUnchecked_HidesTheBlockAndDemotesTheTile()
    {
        // Habits is the only module that owns both halves, so it is the only one where the two
        // writes can disagree.
        var service = CreateService();
        var modules = service.GetModules();
        var profile = new UserProfile();

        modules.Single(m => m.Id == "Habits").IsSelected = false;

        service.Apply(profile, modules);

        profile.IsHabitsBlockVisible.Should().BeFalse();

        // The tile is not removed, only pushed behind every tile that was kept.
        profile.QuickMenuOrder!.Take(6).Should().Equal("Notes", "Reading", "Moments", "Deeds", "Wishlist", "Finance");
        profile.QuickMenuOrder.Should().Contain("Habits");
    }

    [Fact]
    public void Apply_PutsChosenTilesFirstAndKeepsEveryOtherOne()
    {
        var service = CreateService();
        var modules = service.GetModules();
        var profile = new UserProfile();

        foreach (var module in modules.Where(m => m.Id is not ("Notes" or "Finance")))
        {
            module.IsSelected = false;
        }

        service.Apply(profile, modules);

        profile.QuickMenuOrder.Should().NotBeNull();
        profile.QuickMenuOrder!.Take(2).Should().Equal("Notes", "Finance");

        // Nothing is dropped: the quick menu has no hidden state, only an order.
        var everyTile = new MenuConfigurationService().GetDefaultMenuItems().Select(i => i.Id);
        profile.QuickMenuOrder.Should().BeEquivalentTo(everyTile);
    }

    [Fact]
    public void Apply_WithEverythingSelected_LeavesTheCatalogueOrderIntact()
    {
        var service = CreateService();
        var profile = new UserProfile();

        service.Apply(profile, service.GetModules());

        // Habits sits in the daily-entry group and so is listed before the tile-only modules; the
        // rest follow the menu catalogue. Search is not a module anyone picks — it is a utility —
        // so it lands after everything that was chosen. The body measurements tile (spec 24, step D)
        // is not offered in onboarding either: the order names it last, and the strip shows it only
        // once the module is switched on in the settings.
        profile.QuickMenuOrder!.Should().Equal(
            "Habits", "Notes", "Reading", "Moments", "Deeds", "Wishlist", "Finance",
            MenuConfigurationService.WorkoutsId, MenuConfigurationService.SearchId, MenuConfigurationService.BodyId);
    }

    [Fact]
    public void Apply_WithEverythingSelected_LeavesThePhotoBlockOfTheHomeScreenOff()
    {
        // The owner's word, 2026-12-20: photos on the home screen are off while there is no value
        // in them there. Nothing a person picks in onboarding switches the block on; only its own
        // switch in the settings does (spec 24, step E).
        var service = CreateService();
        var profile = new UserProfile();

        service.Apply(profile, service.GetModules());

        profile.IsPhotosBlockVisible.Should().BeFalse();
    }
}
