using System.Collections.Generic;
using System.Linq;
using Diarion.Models;
using Diarion.Resources.Localization;
using Diarion.ViewModels;

namespace Diarion.Services;

/// <inheritdoc />
public class OnboardingModuleService : IOnboardingModuleService
{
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
    /// The cycle tracker is not offered, because it is gated on a gender this screen never asks for
    /// and its default is off — putting it here would switch on a reproductive-health feature for
    /// someone who only tapped Next.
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
            Id = "Health",
            Title = AppResources.BlockHealthLabel,
            Description = AppResources.OnboardingModuleHealthDescription,
            Group = OnboardingModuleGroup.DailyEntry,
            SetEnabled = (profile, enabled) => profile.IsHealthBlockVisible = enabled
        },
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

    /// <inheritdoc />
    public void Apply(UserProfile profile, IReadOnlyList<OnboardingModule> modules)
    {
        foreach (var module in modules)
        {
            module.SetEnabled?.Invoke(profile, module.IsSelected);
        }

        profile.QuickMenuOrder = BuildQuickMenuOrder(modules);
    }

    /// <summary>
    /// Chosen tiles first, everything else after, in catalogue order.
    /// </summary>
    /// <remarks>
    /// Unchecking a tile moves it to the end of the strip rather than removing it: the quick menu has
    /// no hidden state, only an order (<see cref="QuickMenuViewModel"/> appends whatever the saved
    /// order never mentioned). Writing the full list rather than just the chosen ids says that out
    /// loud instead of leaning on that append.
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
