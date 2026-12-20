using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Diarion.Models;

namespace Diarion.ViewModels;

/// <summary>Which list on the onboarding picker a module belongs to.</summary>
public enum OnboardingModuleGroup
{
    /// <summary>A section of the daily entry — one of the home-screen block flags.</summary>
    DailyEntry,

    /// <summary>A screen of its own, reached from the quick menu.</summary>
    Section
}

/// <summary>
/// One line of the onboarding picker: a name, where it belongs, and the two places a yes or no lands.
/// </summary>
/// <remarks>
/// The mapping to <see cref="UserProfile"/> is a delegate rather than a switch in the service so the
/// catalogue and the writer cannot drift apart — a module that is listed and never applied would look
/// exactly like one that works. Sits next to <see cref="QuickMenuItem"/> for the same reason it does:
/// it is bound to directly by a template and has no life outside the screen that shows it.
/// </remarks>
public partial class OnboardingModule : ObservableObject
{
    public required string Id { get; init; }

    /// <summary>Already localised — the catalogue is built per call, after the culture is set.</summary>
    public required string Title { get; init; }

    /// <summary>
    /// One line under the title saying what the module actually holds. The titles are the ones the
    /// settings screen uses, which a returning user recognises and a new one cannot: "Reflection" or
    /// "Want, Wish, Get" names nothing to somebody who has not yet seen the screen behind it.
    /// </summary>
    public required string Description { get; init; }

    public required OnboardingModuleGroup Group { get; init; }

    /// <summary>Writes the profile flag this module owns. Null when the module is only a tile.</summary>
    public Action<UserProfile, bool>? SetEnabled { get; init; }

    /// <summary>The quick-menu tile this module brings forward. Null when it has none.</summary>
    public string? QuickMenuId { get; init; }

    /// <summary>
    /// The module this one lives inside, by <see cref="Id"/>; null for a module that stands alone. The
    /// cycle calendar is recorded and read in the health block, so it needs that block on the screen:
    /// ticking this row ticks the needed one, and unticking the needed one unticks this row.
    /// </summary>
    public string? RequiresId { get; init; }

    /// <summary>
    /// The date of birth this row asks for once it is ticked; null for a row that asks nothing. Only
    /// the cycle calendar asks: it is shown by age (<see cref="Services.AgeGate"/>).
    /// </summary>
    public OnboardingBirthDate? BirthDate { get; init; }

    /// <summary>The question is on screen only under a ticked row.</summary>
    public bool AsksBirthDate => BirthDate is not null && IsSelected;

    /// <summary>
    /// Checked to begin with, matching every one of the profile defaults it writes. The picker is
    /// therefore a place to take things away, which is the only direction that is safe to get wrong:
    /// nobody loses a feature by not noticing this screen. The one exception is the cycle calendar,
    /// whose profile default is off: it starts unchecked for the same reason (spec 24, A4).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AsksBirthDate))]
    private bool _isSelected = true;
}

/// <summary>
/// The date of birth a row of the picker asks for (spec 24, A4). The same three states as on the
/// settings screen, where the date can be changed later: not told (a button that sets it), told (a
/// picker opened on a plausible adult's date), and told then taken back.
/// </summary>
/// <remarks>
/// A <c>DatePicker</c> cannot show "nothing", so "not told" is <see cref="HasDate"/> being false and the
/// picker hidden; <see cref="Date"/> only counts while it is true.
/// </remarks>
public partial class OnboardingBirthDate : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotSet))]
    private bool _hasDate;

    /// <summary>Where the picker opens: an adult's date, a few flicks from most real ones.</summary>
    [ObservableProperty]
    private DateTime _date = DateTime.Today.AddYears(-25);

    public bool IsNotSet => !HasDate;

    public DateTime Minimum => DateTime.Today.AddYears(-120);
    public DateTime Maximum => DateTime.Today;

    /// <summary>The date that was told, or null.</summary>
    public DateTime? Value => HasDate ? Date.Date : null;

    /// <summary>Reveals the picker with its default; the person adjusts from there.</summary>
    [RelayCommand]
    private void Set() => HasDate = true;

    [RelayCommand]
    private void Clear() => HasDate = false;
}
