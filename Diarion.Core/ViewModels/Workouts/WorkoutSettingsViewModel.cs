using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Workouts;

namespace Diarion.ViewModels.Workouts;

/// <summary>The parts of the figure a person gives a colour to (spec 22, D17).</summary>
public enum FigurePart
{
    Skin,
    Hair,
    Shirt,
    Shorts
}

/// <summary>
/// One colour on offer for a part of the figure. A colour without a hex is "as the figure comes":
/// the one its model carries.
/// </summary>
public partial class FigureColorOption : ObservableObject
{
    public FigureColorOption(FigurePart part, string? hex)
    {
        Part = part;
        Hex = hex;
    }

    public FigurePart Part { get; }

    /// <summary>"#RRGGBB", or null for the colour the figure comes with.</summary>
    public string? Hex { get; }

    /// <summary>True for the choice that names no colour of its own.</summary>
    public bool IsOwn => Hex is null;

    /// <summary>True for the colour the figure wears now.</summary>
    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>
/// The settings of the module (spec 22, D17, R11): which figure shows the exercises, the tone of
/// its skin, the colours of its hair, T-shirt and shorts, whether the voice and the signals are
/// heard, and the reminder on the training days of a plan (D8). The figure on the page wears
/// every choice the moment it is made.
/// <para>
/// Nothing here follows the theme (the owner's word, 2026-12-06: "персонаж не має залежати від
/// теми"), and the colours are the lists the owner kept as they were. A choice is kept in the
/// profile as it is made; it is a look, so a read-only diary keeps it too. A colour that is the
/// one the figure comes with is kept as "not chosen": the pictures drawn for that look stay good.
/// </para>
/// <para>
/// The profile is read and written whole, so the writes go one after another: two presses in a
/// row must not each read the profile before the other wrote it. Closing waits for the last of
/// them, because the screen underneath reads the look as soon as it is seen again.
/// </para>
/// </summary>
public partial class WorkoutSettingsViewModel : BaseViewModel
{
    private readonly IProfileService _profiles;
    private readonly INavigationService _navigation;
    private readonly INotificationService? _notifications;
    private readonly IWorkoutReminderService? _reminders;
    private Task _writes = Task.CompletedTask;
    private bool _isLoaded;

    public WorkoutSettingsViewModel(
        IWorkoutCatalog catalog,
        IProfileService profiles,
        INavigationService navigation,
        INotificationService? notifications = null,
        IWorkoutReminderService? reminders = null)
    {
        _profiles = profiles;
        _navigation = navigation;
        _notifications = notifications;
        _reminders = reminders;

        Title = AppResources.WorkoutSettingsTitle;

        // The first move of the warm-up: done standing and calm, so the whole figure, its hair and
        // both pieces of clothing stay in view. A catalogue without a warm-up that moves shows the
        // first exercise of the library.
        var library = catalog.LibraryExercises.Select(e => e.Id).ToList();
        PreviewExerciseId = catalog.WarmupExercises.FirstOrDefault(library.Contains)
            ?? library.FirstOrDefault()
            ?? string.Empty;

        foreach (var hex in FigureAppearance.SkinTones) SkinTones.Add(new FigureColorOption(FigurePart.Skin, hex));

        // The hair the female figure comes with is not one of the six, so "as the figure comes" is
        // a choice of its own in this row.
        HairColors.Add(new FigureColorOption(FigurePart.Hair, null));
        foreach (var hex in FigureAppearance.HairColors) HairColors.Add(new FigureColorOption(FigurePart.Hair, hex));

        foreach (var hex in FigureAppearance.ClothingColors)
        {
            ShirtColors.Add(new FigureColorOption(FigurePart.Shirt, hex));
            ShortsColors.Add(new FigureColorOption(FigurePart.Shorts, hex));
        }
    }

    /// <summary>The exercise the figure on the page does while the person chooses.</summary>
    public string PreviewExerciseId { get; }

    /// <summary>The figure shown. Nothing until the profile is read: the page then draws no figure it would have to swap.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFemale), nameof(IsMale))]
    private ExerciseFigure? _figure;

    public bool IsFemale => Figure == ExerciseFigure.Female;

    public bool IsMale => Figure == ExerciseFigure.Male;

    // The four colours as the figure is given them: "#RRGGBB", or null for the model's own.
    [ObservableProperty]
    private string? _skinColor;

    [ObservableProperty]
    private string? _hairColor;

    [ObservableProperty]
    private string? _shirtColor;

    [ObservableProperty]
    private string? _shortsColor;

    /// <summary>Six tones, from the darkest to the lightest.</summary>
    public ObservableCollection<FigureColorOption> SkinTones { get; } = new();

    /// <summary>"As the figure comes" and six colours.</summary>
    public ObservableCollection<FigureColorOption> HairColors { get; } = new();

    public ObservableCollection<FigureColorOption> ShirtColors { get; } = new();

    public ObservableCollection<FigureColorOption> ShortsColors { get; } = new();

    [ObservableProperty]
    private bool _isVoiceEnabled = true;

    [ObservableProperty]
    private bool _isSoundsEnabled = true;

    /// <summary>True when a reminder is asked for on the training days of a plan (D8).</summary>
    [ObservableProperty]
    private bool _isReminderEnabled;

    /// <summary>The time of day the reminder comes at.</summary>
    [ObservableProperty]
    private TimeSpan _reminderTime = new(18, 0, 0);

    /// <summary>The line under the reminder's name: when it comes, or why it cannot.</summary>
    [ObservableProperty]
    private string _reminderNote = AppResources.WorkoutSettingsReminderNote;

    /// <summary>Reads what the profile holds. Called each time the page appears.</summary>
    public async Task LoadAsync()
    {
        await Task.WhenAny(_writes);

        var profile = await _profiles.GetUserProfileAsync();

        // What is read is not a choice: nothing is written back while the page takes it in.
        _isLoaded = false;
        IsReminderEnabled = profile.IsWorkoutReminderEnabled;
        ReminderTime = profile.WorkoutReminderTime;
        Figure = profile.GetWorkoutFigure();
        SkinColor = profile.WorkoutSkinColor;
        HairColor = profile.WorkoutHairColor;
        ShirtColor = profile.WorkoutShirtColor;
        ShortsColor = profile.WorkoutShortsColor;
        IsVoiceEnabled = profile.IsWorkoutVoiceEnabled;
        IsSoundsEnabled = profile.IsWorkoutSoundsEnabled;
        ShowChoices();
        _isLoaded = true;
    }

    /// <summary>The female or the male figure. From here on the profile's sex no longer decides.</summary>
    [RelayCommand]
    private Task SelectFigureAsync(ExerciseFigure figure)
    {
        if (!_isLoaded || figure == Figure) return Task.CompletedTask;

        Figure = figure;
        return Keep(profile => profile.WorkoutFigure = figure);
    }

    /// <summary>A colour of one of the rows, for the part of the figure the row is about.</summary>
    [RelayCommand]
    private Task SelectColorAsync(FigureColorOption? option)
    {
        if (!_isLoaded || option is null) return Task.CompletedTask;

        Action<UserProfile> change;
        switch (option.Part)
        {
            case FigurePart.Skin:
                var skin = SkinColor = Chosen(option.Hex, FigureAppearance.DefaultSkinTone);
                change = profile => profile.WorkoutSkinColor = skin;
                break;
            case FigurePart.Hair:
                var hair = HairColor = option.Hex;
                change = profile => profile.WorkoutHairColor = hair;
                break;
            case FigurePart.Shirt:
                var shirt = ShirtColor = Chosen(option.Hex, DefaultShirt);
                change = profile => profile.WorkoutShirtColor = shirt;
                break;
            case FigurePart.Shorts:
                var shorts = ShortsColor = Chosen(option.Hex, DefaultShorts);
                change = profile => profile.WorkoutShortsColor = shorts;
                break;
            default:
                return Task.CompletedTask;
        }

        ShowChoices();
        return Keep(change);
    }

    [RelayCommand]
    private Task ToggleVoiceAsync()
    {
        if (!_isLoaded) return Task.CompletedTask;

        var on = IsVoiceEnabled = !IsVoiceEnabled;
        return Keep(profile => profile.IsWorkoutVoiceEnabled = on);
    }

    [RelayCommand]
    private Task ToggleSoundsAsync()
    {
        if (!_isLoaded) return Task.CompletedTask;

        var on = IsSoundsEnabled = !IsSoundsEnabled;
        return Keep(profile => profile.IsWorkoutSoundsEnabled = on);
    }

    /// <summary>
    /// The reminder on the training days of a plan (D8). Turned on, it asks the phone for leave to
    /// notify; refused, the switch stays off and the line under it says why. Kept in a read-only
    /// diary too: nothing is placed there until writing is open again.
    /// </summary>
    [RelayCommand]
    private async Task ToggleReminderAsync()
    {
        if (!_isLoaded) return;

        var on = !IsReminderEnabled;
        if (on && _notifications is not null && !await _notifications.RequestPermissionsAsync())
        {
            ReminderNote = AppResources.WorkoutSettingsReminderDenied;
            return;
        }

        ReminderNote = AppResources.WorkoutSettingsReminderNote;
        IsReminderEnabled = on;
        await Keep(profile => profile.IsWorkoutReminderEnabled = on);
        await RemindAsync();
    }

    /// <summary>Another time of day, chosen on the page: kept, and the reminders moved to it.</summary>
    partial void OnReminderTimeChanged(TimeSpan value)
    {
        if (!_isLoaded) return;

        _writes = KeepTimeAsync(_writes, value);
    }

    private async Task KeepTimeAsync(Task before, TimeSpan time)
    {
        await WriteAsync(before, profile => profile.WorkoutReminderTime = time);
        await RemindAsync();
    }

    private Task RemindAsync() => _reminders?.RefreshAsync() ?? Task.CompletedTask;

    /// <summary>Back to the module, once what was chosen is in the profile.</summary>
    [RelayCommand]
    private async Task CloseAsync()
    {
        await Task.WhenAny(_writes);
        await _navigation.NavigateBackAsync();
    }

    /// <summary>The T-shirt and the shorts the figures wear before anyone chooses: the first two colours of the list.</summary>
    private static string DefaultShirt => FigureAppearance.ClothingColors[0];

    private static string DefaultShorts => FigureAppearance.ClothingColors[1];

    /// <summary>What is kept for a pick: nothing when it is the colour the figure comes with.</summary>
    private static string? Chosen(string? hex, string own) => Same(hex, own) ? null : hex;

    private static bool Same(string? one, string? other) =>
        string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    /// <summary>Marks, in each row, the colour the figure wears now.</summary>
    private void ShowChoices()
    {
        Mark(SkinTones, SkinColor ?? FigureAppearance.DefaultSkinTone);
        Mark(HairColors, HairColor);
        Mark(ShirtColors, ShirtColor ?? DefaultShirt);
        Mark(ShortsColors, ShortsColor ?? DefaultShorts);
    }

    private static void Mark(IEnumerable<FigureColorOption> options, string? worn)
    {
        foreach (var option in options) option.IsSelected = Same(option.Hex, worn);
    }

    /// <summary>Puts a change of the profile after the ones already on their way.</summary>
    private Task Keep(Action<UserProfile> change)
    {
        _writes = WriteAsync(_writes, change);
        return _writes;
    }

    private async Task WriteAsync(Task before, Action<UserProfile> change)
    {
        // Whatever became of the write before: this one is another choice and is made anyway.
        await Task.WhenAny(before);

        var profile = await _profiles.GetUserProfileAsync();
        change(profile);
        await _profiles.SaveUserProfileAsync(profile);
    }
}
