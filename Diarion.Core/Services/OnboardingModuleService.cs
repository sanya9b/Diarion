using System;
using System.Collections.Generic;
using System.Linq;
using Diarion.Models;
using Diarion.Resources.Localization;
using Diarion.ViewModels;

namespace Diarion.Services;

/// <inheritdoc />
public class OnboardingModuleService : IOnboardingModuleService
{
    public const string HealthId = "Health";
    public const string CycleId = "Cycle";

    private readonly IMenuConfigurationService _menuConfigurationService;

    public OnboardingModuleService(IMenuConfigurationService menuConfigurationService)
    {
        _menuConfigurationService = menuConfigurationService;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Built per call, never cached: the titles come out of <see cref="AppResources"/>, and a static
    /// list would freeze whichever language happened to be current when the type was first touched.
    /// <para>
    /// The names are the ones the settings screen already uses, deliberately. Somebody who unchecks
    /// "Food" here and goes looking for it a month later needs to recognise the row when they find it.
    /// </para>
    /// <para>
    /// The cycle calendar was left out of this list until 2026-12-20, because it is shown by age and
    /// this screen asked no date of birth, and because its default is off: a row checked like the
    /// others would switch on a reproductive-health feature for someone who only tapped Next. It is
    /// offered now (owner, spec 24, A4) as the one row that starts unchecked and asks the date itself:
    /// see <see cref="CycleModule"/>.
    /// </para>
    /// </remarks>
    public IReadOnlyList<OnboardingModule> GetModules() => new List<OnboardingModule>
    {
        new()
        {
            Id = "Mood",
            Title = AppResources.BlockMoodLabel,
            Description = AppResources.OnboardingModuleMoodDescription,
            Group = OnboardingModuleGroup.DailyEntry,
            SetEnabled = (profile, enabled) => profile.IsMoodBlockVisible = enabled
        },
        new()
        {
            Id = "Sleep",
            Title = AppResources.BlockSleepLabel,
            Description = AppResources.OnboardingModuleSleepDescription,
            Group = OnboardingModuleGroup.DailyEntry,
            SetEnabled = (profile, enabled) => profile.IsSleepBlockVisible = enabled
        },
        new()
        {
            Id = HealthId,
            Title = AppResources.BlockHealthLabel,
            Description = AppResources.OnboardingModuleHealthDescription,
            Group = OnboardingModuleGroup.DailyEntry,
            SetEnabled = (profile, enabled) => profile.IsHealthBlockVisible = enabled
        },
        CycleModule(),
        new()
        {
            Id = "Food",
            Title = AppResources.BlockFoodLabel,
            Description = AppResources.OnboardingModuleFoodDescription,
            Group = OnboardingModuleGroup.DailyEntry,
            SetEnabled = (profile, enabled) => profile.IsFoodBlockVisible = enabled
        },
        new()
        {
            Id = "GuidedPrompt",
            Title = AppResources.BlockGuidedPromptLabel,
            Description = AppResources.OnboardingModuleGuidedPromptDescription,
            Group = OnboardingModuleGroup.DailyEntry,
            SetEnabled = (profile, enabled) => profile.IsGuidedPromptBlockVisible = enabled
        },
        new()
        {
            Id = "Reflection",
            Title = AppResources.BlockReflectionLabel,
            Description = AppResources.OnboardingModuleReflectionDescription,
            Group = OnboardingModuleGroup.DailyEntry,
            SetEnabled = (profile, enabled) => profile.IsReflectionBlockVisible = enabled
        },
        new()
        {
            // The one module with both halves: a block on the home screen and a screen of its own.
            Id = "Habits",
            Title = AppResources.BlockHabitsLabel,
            Description = AppResources.OnboardingModuleHabitsDescription,
            Group = OnboardingModuleGroup.DailyEntry,
            SetEnabled = (profile, enabled) => profile.IsHabitsBlockVisible = enabled,
            QuickMenuId = "Habits"
        },

        // Tile-only from here down, in the order the quick menu itself lists them, so the strip the
        // user meets on the home screen reads in the same order as the list they just filled in.
        new()
        {
            Id = "Notes",
            Title = AppResources.Notes,
            Description = AppResources.OnboardingModuleNotesDescription,
            Group = OnboardingModuleGroup.Section,
            QuickMenuId = "Notes"
        },
        new()
        {
            Id = "Reading",
            Title = AppResources.ReadingTrackerTitle,
            Description = AppResources.OnboardingModuleReadingDescription,
            Group = OnboardingModuleGroup.Section,
            QuickMenuId = "Reading"
        },
        new()
        {
            Id = "Moments",
            Title = AppResources.HappyMomentsTitle,
            Description = AppResources.OnboardingModuleMomentsDescription,
            Group = OnboardingModuleGroup.Section,
            QuickMenuId = "Moments"
        },
        new()
        {
            Id = "Deeds",
            Title = AppResources.GoodDeedsTitle,
            Description = AppResources.OnboardingModuleDeedsDescription,
            Group = OnboardingModuleGroup.Section,
            QuickMenuId = "Deeds"
        },
        new()
        {
            Id = "Wishlist",
            Title = AppResources.WishlistTitle,
            Description = AppResources.OnboardingModuleWishlistDescription,
            Group = OnboardingModuleGroup.Section,
            QuickMenuId = "Wishlist"
        },
        new()
        {
            Id = "Finance",
            Title = AppResources.FinanceTitle,
            Description = AppResources.OnboardingModuleFinanceDescription,
            Group = OnboardingModuleGroup.Section,
            QuickMenuId = "Finance"
        },
        new()
        {
            Id = MenuConfigurationService.WorkoutsId,
            Title = AppResources.WorkoutsTitle,
            Description = AppResources.OnboardingModuleWorkoutsDescription,
            Group = OnboardingModuleGroup.Section,
            QuickMenuId = MenuConfigurationService.WorkoutsId
        }
    };

    /// <summary>
    /// The cycle calendar (spec 24, A4). Right under Health, where it lives on the home screen; the
    /// only row that starts unchecked; ticked, it asks the date of birth the calendar is shown by.
    /// </summary>
    private static OnboardingModule CycleModule()
    {
        var birthDate = new OnboardingBirthDate();

        return new OnboardingModule
        {
            Id = CycleId,
            Title = AppResources.OnboardingModuleCycleTitle,
            Description = AppResources.OnboardingModuleCycleDescription,
            Group = OnboardingModuleGroup.DailyEntry,
            IsSelected = false,
            RequiresId = HealthId,
            BirthDate = birthDate,
            SetEnabled = (profile, enabled) => ApplyCycle(profile, enabled, birthDate.Value)
        };
    }

    /// <summary>
    /// Switches the calendar on for a row that was ticked with a date of birth told, when that date
    /// opens the feature (<see cref="UserProfile.IsCycleFeatureAvailable"/>: 14 and over). Everything
    /// else writes nothing. A row left unchecked must not switch off a calendar the profile already
    /// keeps, and a row ticked without a date leaves the calendar as it was: it would otherwise
    /// appear by itself on the day the date is told for some other reason. The date itself is kept
    /// whenever it was told, as the settings screen keeps it.
    /// </summary>
    private static void ApplyCycle(UserProfile profile, bool enabled, DateTime? birthDate)
    {
        if (!enabled || birthDate is not DateTime date) return;

        profile.BirthDate = date;
        if (profile.IsCycleFeatureAvailable) profile.IsMenstrualTrackingEnabled = true;
    }

    /// <inheritdoc />
    public void Apply(UserProfile profile, IReadOnlyList<OnboardingModule> modules)
    {
        foreach (var module in modules)
        {
            module.SetEnabled?.Invoke(profile, IsOn(module, modules));
        }

        profile.QuickMenuOrder = BuildQuickMenuOrder(modules);
    }

    /// <summary>
    /// A module that lives inside another is on only while that other one is. The screen keeps the two
    /// ticks in step; this is the same rule at the moment of writing, for a list that came some other way.
    /// </summary>
    private static bool IsOn(OnboardingModule module, IReadOnlyList<OnboardingModule> modules)
        => module.IsSelected
           && (module.RequiresId is not { } neededId
               || modules.FirstOrDefault(other => other.Id == neededId) is not { IsSelected: false });

    /// <summary>
    /// Chosen tiles first, everything else after, in catalogue order.
    /// </summary>
    /// <remarks>
    /// Unchecking a tile moves it to the end of the strip rather than removing it: the tiles offered
    /// here have no hidden state, only an order (<see cref="QuickMenuViewModel"/> appends whatever the
    /// saved order never mentioned). Writing the full list rather than just the chosen ids says that out
    /// loud instead of leaning on that append. The list names the body measurements tile too (spec 24,
    /// step D); that one the strip shows only while its module is switched on in the settings.
    /// </remarks>
    private List<string> BuildQuickMenuOrder(IReadOnlyList<OnboardingModule> modules)
    {
        var chosen = modules
            .Where(module => module.IsSelected && !string.IsNullOrEmpty(module.QuickMenuId))
            .Select(module => module.QuickMenuId!)
            .ToList();

        var rest = _menuConfigurationService.GetDefaultMenuItems()
            .Select(item => item.Id)
            .Where(id => !chosen.Contains(id));

        return chosen.Concat(rest).ToList();
    }
}
