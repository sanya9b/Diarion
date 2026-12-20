using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Models;
using Diarion.Models.Widgets;
using Diarion.Resources.Localization;
using Diarion.Messages;
using Diarion.Services;
using Microsoft.Maui.Controls;

namespace Diarion.ViewModels;

public record GenderItem(GenderType Value, string DisplayName);

public partial class ProfileViewModel : BaseViewModel
{
    private readonly IProfileService _profileService;
    private readonly IBackupService _backupService;
    private readonly IAppLockService _appLockService;
    private readonly IBiometricService _biometricService;
    private readonly IDialogService _dialogService;
    private readonly INotificationService _notificationService;
    private readonly IExportService _exportService;
    private readonly INavigationService _navigationService;
    private readonly Diarion.Diagnostics.ICrashReporter _crashReporter;
    private readonly IShareService _shareService;
    private readonly ITourService _tourService;
    private readonly ICycleReminderService? _cycleReminders;

    [ObservableProperty]
    private UserProfile _profile = new();

    // ---- Kept as it is changed ----
    // The screen has no Save button (owner, 2026-12-12: "всі відмічені дії одразу застосовувались").
    // Half of it already worked that way (theme, language, mood icons, widgets, lock, copies) and
    // the other half waited for a button at the very bottom, which nothing on the screen told apart.
    //
    // A change is written field by field onto a profile read fresh from the database, never as the
    // whole object this screen holds. That object is as old as the last time the screen appeared,
    // and others write the profile meanwhile: the guide marks itself seen, the quick menu keeps its
    // order, the workouts keep their settings. Saving the stale copy whole put all of that back;
    // with the button it showed as the settings guide starting again after a Save.

    /// <summary>
    /// The fields this screen edits, each with the way it goes from the profile on screen to the
    /// one in the database. A field bound in ProfilePage.xaml and missing here is never written.
    /// </summary>
    private static readonly Dictionary<string, Action<UserProfile, UserProfile>> EditedFields = new()
    {
        [nameof(UserProfile.Name)] = (shown, kept) => kept.Name = shown.Name,
        [nameof(UserProfile.Gender)] = (shown, kept) => kept.Gender = shown.Gender,
        [nameof(UserProfile.BirthDate)] = (shown, kept) => kept.BirthDate = shown.BirthDate,
        [nameof(UserProfile.Weight)] = (shown, kept) => kept.Weight = shown.Weight,
        [nameof(UserProfile.Height)] = (shown, kept) => kept.Height = shown.Height,
        [nameof(UserProfile.IsBodyMeasurementsEnabled)] = (shown, kept) => kept.IsBodyMeasurementsEnabled = shown.IsBodyMeasurementsEnabled,
        [nameof(UserProfile.IsPhotosBlockVisible)] = (shown, kept) => kept.IsPhotosBlockVisible = shown.IsPhotosBlockVisible,

        [nameof(UserProfile.IsMenstrualTrackingEnabled)] = (shown, kept) => kept.IsMenstrualTrackingEnabled = shown.IsMenstrualTrackingEnabled,
        [nameof(UserProfile.CycleLength)] = (shown, kept) => kept.CycleLength = shown.CycleLength,
        [nameof(UserProfile.PeriodLength)] = (shown, kept) => kept.PeriodLength = shown.PeriodLength,
        [nameof(UserProfile.CyclePausedSince)] = (shown, kept) => kept.CyclePausedSince = shown.CyclePausedSince,
        [nameof(UserProfile.IsCycleReminderEnabled)] = (shown, kept) => kept.IsCycleReminderEnabled = shown.IsCycleReminderEnabled,
        [nameof(UserProfile.CycleReminderDaysBefore)] = (shown, kept) => kept.CycleReminderDaysBefore = shown.CycleReminderDaysBefore,

        [nameof(UserProfile.IsMoodBlockVisible)] = (shown, kept) => kept.IsMoodBlockVisible = shown.IsMoodBlockVisible,
        [nameof(UserProfile.IsSleepBlockVisible)] = (shown, kept) => kept.IsSleepBlockVisible = shown.IsSleepBlockVisible,
        [nameof(UserProfile.IsHealthBlockVisible)] = (shown, kept) => kept.IsHealthBlockVisible = shown.IsHealthBlockVisible,
        [nameof(UserProfile.IsFoodBlockVisible)] = (shown, kept) => kept.IsFoodBlockVisible = shown.IsFoodBlockVisible,
        [nameof(UserProfile.IsHabitsBlockVisible)] = (shown, kept) => kept.IsHabitsBlockVisible = shown.IsHabitsBlockVisible,
        [nameof(UserProfile.IsWorkoutBlockVisible)] = (shown, kept) => kept.IsWorkoutBlockVisible = shown.IsWorkoutBlockVisible,
        [nameof(UserProfile.IsGuidedPromptBlockVisible)] = (shown, kept) => kept.IsGuidedPromptBlockVisible = shown.IsGuidedPromptBlockVisible,
        [nameof(UserProfile.IsReflectionBlockVisible)] = (shown, kept) => kept.IsReflectionBlockVisible = shown.IsReflectionBlockVisible,

        [nameof(UserProfile.IsBudgetsEnabled)] = (shown, kept) => kept.IsBudgetsEnabled = shown.IsBudgetsEnabled,
        [nameof(UserProfile.IsPlannedTransactionsEnabled)] = (shown, kept) => kept.IsPlannedTransactionsEnabled = shown.IsPlannedTransactionsEnabled,
        [nameof(UserProfile.CurrencyCode)] = (shown, kept) => kept.CurrencyCode = shown.CurrencyCode,

        [nameof(UserProfile.AutoMigrateUncompletedTasksEnabled)] = (shown, kept) => kept.AutoMigrateUncompletedTasksEnabled = shown.AutoMigrateUncompletedTasksEnabled,

        [nameof(UserProfile.IsDailyReminderEnabled)] = (shown, kept) => kept.IsDailyReminderEnabled = shown.IsDailyReminderEnabled,
        [nameof(UserProfile.DailyReminderTime)] = (shown, kept) => kept.DailyReminderTime = shown.DailyReminderTime,

        [nameof(UserProfile.IsForgivingStreaksEnabled)] = (shown, kept) => kept.IsForgivingStreaksEnabled = shown.IsForgivingStreaksEnabled,
        [nameof(UserProfile.StreakGraceDays)] = (shown, kept) => kept.StreakGraceDays = shown.StreakGraceDays,

        [nameof(UserProfile.WidgetPrivacyLevel)] = (shown, kept) => kept.WidgetPrivacyLevel = shown.WidgetPrivacyLevel
    };

    /// <summary>The names of <see cref="EditedFields"/>, for the test that walks every one of them.</summary>
    public static IReadOnlyCollection<string> EditedFieldNames => EditedFields.Keys;

    /// <summary>
    /// The edited fields the home-screen widgets are drawn from: the privacy level itself, the
    /// streak's forgiveness (the streak number) and the carrying over of tasks (today's tasks).
    /// The coordinator waits two seconds and gathers the requests, so one per write is not too many.
    /// </summary>
    private static readonly HashSet<string> WidgetFields = new()
    {
        nameof(UserProfile.WidgetPrivacyLevel),
        nameof(UserProfile.IsForgivingStreaksEnabled),
        nameof(UserProfile.StreakGraceDays),
        nameof(UserProfile.AutoMigrateUncompletedTasksEnabled)
    };

    /// <summary>
    /// The edited fields that move the reminder of the next period (spec 24, A3): its own two, and
    /// everything the expected day or the right to a cycle calendar is counted from.
    /// </summary>
    private static readonly HashSet<string> CycleReminderFields = new()
    {
        nameof(UserProfile.IsCycleReminderEnabled),
        nameof(UserProfile.CycleReminderDaysBefore),
        nameof(UserProfile.CyclePausedSince),
        nameof(UserProfile.IsMenstrualTrackingEnabled),
        nameof(UserProfile.CycleLength),
        nameof(UserProfile.Gender),
        nameof(UserProfile.BirthDate)
    };

    /// <summary>Fields changed on screen and not yet written. Locked: in tests a write ends off the thread that began it.</summary>
    private readonly HashSet<string> _changed = new();

    /// <summary>The writes, one after another: two must not each read the profile before the other wrote it.</summary>
    private Task _writes = Task.CompletedTask;

    /// <summary>True while the screen takes in what the database holds: nothing read is a choice to write back.</summary>
    private bool _isTakingIn;

    /// <summary>
    /// Completes when everything changed so far is in the database. The pages reached from here
    /// wait for it, since they read the profile the moment they open.
    /// </summary>
    public Task WhenSavedAsync() => Task.WhenAny(_writes);

    partial void OnProfileChanged(UserProfile? oldValue, UserProfile newValue)
    {
        if (oldValue is not null) oldValue.PropertyChanged -= OnProfileFieldChanged;
        newValue.PropertyChanged += OnProfileFieldChanged;
        OnPropertyChanged(nameof(IsCyclePaused));
    }

    private void OnProfileFieldChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // Said whether or not it is a choice to write: the switch shows what the profile holds.
        if (e.PropertyName == nameof(UserProfile.CyclePausedSince)) OnPropertyChanged(nameof(IsCyclePaused));

        if (_isTakingIn || e.PropertyName is null || !EditedFields.ContainsKey(e.PropertyName)) return;

        if (e.PropertyName == nameof(UserProfile.WidgetPrivacyLevel))
        {
            OnPropertyChanged(nameof(ShowsWidgetLockedHint));
        }

        lock (_changed)
        {
            _changed.Add(e.PropertyName);
        }

        _writes = WriteAsync(_writes);
    }

    /// <summary>
    /// Writes what has changed since the last write. Changes made while a write was on its way go
    /// out together in the next one; the writes queued behind it then find nothing left to do.
    /// </summary>
    private async Task WriteAsync(Task before)
    {
        // Whatever became of the write before: this one is another choice and is made anyway.
        await Task.WhenAny(before);

        string[] names;
        lock (_changed)
        {
            if (_changed.Count == 0) return;
            names = _changed.ToArray();
            _changed.Clear();
        }

        try
        {
            var shown = Profile;

            if (names.Contains(nameof(UserProfile.IsDailyReminderEnabled)))
            {
                await AskLeaveToRemindAsync(shown);
            }

            if (names.Contains(nameof(UserProfile.IsCycleReminderEnabled)))
            {
                await AskLeaveForCycleReminderAsync(shown);
            }

            var kept = await _profileService.GetUserProfileAsync();
            foreach (var name in names)
            {
                EditedFields[name](shown, kept);
            }

            await _profileService.SaveUserProfileAsync(kept);

            if (names.Contains(nameof(UserProfile.IsDailyReminderEnabled))
                || names.Contains(nameof(UserProfile.DailyReminderTime)))
            {
                ApplyDailyReminder(kept);
            }

            if (names.Any(WidgetFields.Contains))
            {
                WeakReferenceMessenger.Default.Send(new WidgetRefreshRequestedMessage());
            }

            // After the save: the reminder is counted from the profile in the database.
            if (_cycleReminders is not null && names.Any(CycleReminderFields.Contains))
            {
                await _cycleReminders.RefreshAsync();
            }
        }
        catch (Exception ex)
        {
            // A write that failed must not stop the ones after it.
            System.Diagnostics.Debug.WriteLine($"Keeping a settings change failed: {ex}");
        }
    }

    // ---- Daily reminder ----
    // It used to be placed when Save was pressed, and the phone was asked for leave to notify only
    // then, with the answer ignored. Now the switch itself asks, and a refusal puts it back with a
    // line that says why, as the workout reminder does.

    /// <summary>True after the phone refused notifications: the switch went back, and the card says why.</summary>
    [ObservableProperty]
    private bool _isReminderRefused;

    private async Task AskLeaveToRemindAsync(UserProfile shown)
    {
        if (!shown.IsDailyReminderEnabled || await _notificationService.RequestPermissionsAsync())
        {
            IsReminderRefused = false;
            return;
        }

        IsReminderRefused = true;
        TakeIn(() => shown.IsDailyReminderEnabled = false);
    }

    /// <summary>True after the phone refused notifications for the cycle reminder: the switch went back, and the card says why.</summary>
    [ObservableProperty]
    private bool _isCycleReminderRefused;

    /// <summary>The cycle reminder's switch asks the phone itself, the same way the daily one does.</summary>
    private async Task AskLeaveForCycleReminderAsync(UserProfile shown)
    {
        if (!shown.IsCycleReminderEnabled || await _notificationService.RequestPermissionsAsync())
        {
            IsCycleReminderRefused = false;
            return;
        }

        IsCycleReminderRefused = true;
        TakeIn(() => shown.IsCycleReminderEnabled = false);
    }

    private void ApplyDailyReminder(UserProfile kept)
    {
        if (kept.IsDailyReminderEnabled)
        {
            _notificationService.ScheduleDailyJournalReminder(kept.DailyReminderTime);
        }
        else
        {
            _notificationService.CancelDailyJournalReminder();
        }
    }

    /// <summary>Changes what the screen shows without it counting as a choice of the person's.</summary>
    private void TakeIn(Action show)
    {
        var wasTakingIn = _isTakingIn;
        _isTakingIn = true;
        try
        {
            show();
        }
        finally
        {
            _isTakingIn = wasTakingIn;
        }
    }

    [ObservableProperty]
    private GenderItem? _selectedGenderItem;

    /// <summary>
    /// The date picker's value. A <c>DatePicker</c> cannot show "nothing", so an unknown birth date is
    /// represented by <see cref="HasBirthDate"/> being false and the picker hidden; this only carries a
    /// value while the profile has one. Writes through to the profile on every change, and the
    /// profile's change is what gets it kept.
    /// </summary>
    [ObservableProperty]
    private DateTime _birthDateInput = DefaultBirthDateInput;

    [ObservableProperty]
    private bool _hasBirthDate;

    /// <summary>Where the picker opens the first time: an adult's date, a few flicks from most real ones.</summary>
    private static DateTime DefaultBirthDateInput => DateTime.Today.AddYears(-25);

    public DateTime MinimumBirthDate => DateTime.Today.AddYears(-120);
    public DateTime MaximumBirthDate => DateTime.Today;

    /// <summary>The first-visit coach marks over this screen. Idle until the page starts it.</summary>
    public TourViewModel Tour { get; }

    // Settings tabs: 0 = Profile, 1 = Screen, 2 = Data.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProfileTab))]
    [NotifyPropertyChangedFor(nameof(IsScreenTab))]
    [NotifyPropertyChangedFor(nameof(IsDataTab))]
    private int _selectedTabIndex;

    public bool IsProfileTab => SelectedTabIndex == 0;
    public bool IsScreenTab => SelectedTabIndex == 1;
    public bool IsDataTab => SelectedTabIndex == 2;
    [RelayCommand]
    private void SelectTab(string index)
    {
        if (int.TryParse(index, out var i))
            SelectedTabIndex = i;
    }

    public List<GenderItem> GenderList { get; } = new()
    {
        new(GenderType.NotSpecified, Diarion.Resources.Localization.AppResources.GenderNotSpecified),
        new(GenderType.Female, Diarion.Resources.Localization.AppResources.GenderFemale),
        new(GenderType.Male, Diarion.Resources.Localization.AppResources.GenderMale),
        new(GenderType.Other, Diarion.Resources.Localization.AppResources.GenderOther)
    };

    // ---- Home-screen widgets (spec 20, D2) ----
    // The level is kept the moment it is picked, like everything else on this screen, and the
    // coordinator is told so the widget redraws before the user has put the phone down. Only phones
    // have widgets; on Windows the card is not shown rather than shown and inert.

    public bool IsWidgetSettingsAvailable => OperatingSystem.IsAndroid() || OperatingSystem.IsIOS();

    public List<WidgetPrivacyOption> WidgetPrivacyOptions { get; } = new()
    {
        new(WidgetPrivacyLevel.ButtonOnly, AppResources.WidgetPrivacyButtonOnly, AppResources.WidgetPrivacyButtonOnlyHint),
        new(WidgetPrivacyLevel.Counts, AppResources.WidgetPrivacyCounts, AppResources.WidgetPrivacyCountsHint),
        new(WidgetPrivacyLevel.WithText, AppResources.WidgetPrivacyWithText, AppResources.WidgetPrivacyWithTextHint)
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsWidgetTextWarning))]
    [NotifyPropertyChangedFor(nameof(SelectedWidgetPrivacyHint))]
    private WidgetPrivacyOption? _selectedWidgetPrivacy;

    public bool ShowsWidgetTextWarning => SelectedWidgetPrivacy?.Level == WidgetPrivacyLevel.WithText;

    public string SelectedWidgetPrivacyHint => SelectedWidgetPrivacy?.Hint ?? string.Empty;

    /// <summary>The lock is on and nothing has been chosen: say why the widget is only a button.</summary>
    public bool ShowsWidgetLockedHint => IsLockEnabled && Profile?.WidgetPrivacyLevel is null;

    partial void OnSelectedWidgetPrivacyChanged(WidgetPrivacyOption? value)
    {
        // The level shown while nothing is chosen is the lock's default, not a choice: taking it in
        // must not write it.
        if (value is null || Profile is null || _isTakingIn) return;
        if (Profile.WidgetPrivacyLevel == value.Level) return;

        // The profile's own change notice does the rest: the write, the hint and the widgets' redraw.
        Profile.WidgetPrivacyLevel = value.Level;
    }

    private void LoadWidgetPrivacy()
    {
        var level = WidgetPrivacyPolicy.Resolve(Profile.WidgetPrivacyLevel, _appLockService.IsLockEnabled);
        TakeIn(() => SelectedWidgetPrivacy = WidgetPrivacyOptions.First(o => o.Level == level));
        OnPropertyChanged(nameof(ShowsWidgetLockedHint));
    }

    public ProfileViewModel(
        IProfileService profileService,
        IBackupService backupService,
        IAppLockService appLockService,
        IBiometricService biometricService,
        IDialogService dialogService,
        INotificationService notificationService,
        IExportService exportService,
        INavigationService navigationService,
        Diarion.Diagnostics.ICrashReporter crashReporter,
        IShareService shareService,
        ITourService tourService,
        TourViewModel tour,
        ICycleReminderService? cycleReminders = null)
    {
        Tour = tour;
        _tourService = tourService;
        _cycleReminders = cycleReminders;
        _crashReporter = crashReporter;
        _shareService = shareService;
        _profileService = profileService;
        _backupService = backupService;
        _appLockService = appLockService;
        _biometricService = biometricService;
        _dialogService = dialogService;
        _notificationService = notificationService;
        _exportService = exportService;
        _navigationService = navigationService;
        Title = Diarion.Resources.Localization.AppResources.ProfileMenuTitle;

        // The profile the screen starts with is set in the field, not through the property, so it
        // has not been listened to yet.
        Profile.PropertyChanged += OnProfileFieldChanged;
    }

    public async Task LoadProfileAsync()
    {
        IsBusy = true;

        // What was changed just before must be in the database before it is read, or the screen
        // would come back showing the value from before the change. A change made while the read
        // is on its way starts another write: then the read is done again.
        UserProfile profile;
        Task writes;
        do
        {
            writes = _writes;
            await Task.WhenAny(writes);
            profile = await _profileService.GetUserProfileAsync();
        }
        while (!ReferenceEquals(writes, _writes));

        TakeIn(() =>
        {
            Profile = profile;
            SelectedGenderItem = GenderList.FirstOrDefault(g => g.Value == Profile.Gender) ?? GenderList[0];
            HasBirthDate = Profile.BirthDate.HasValue;
            BirthDateInput = Profile.BirthDate ?? DefaultBirthDateInput;

            SelectedCurrency = MoneyFormatter.Resolve(Profile.GetEffectiveCurrencyCode());
        });

        IsReminderRefused = false;
        IsCycleReminderRefused = false;
        NotifyLockState();
        LoadWidgetPrivacy();
        RefreshCrashReport();

        IsBusy = false;
    }

    // ---- Currency ----
    // One currency for the whole profile, with no conversion anywhere. Per-account currencies would
    // need exchange rates, rates need the network, and this app deliberately has none — a total
    // converted at a rate the app invented would be worse than no feature.

    public IReadOnlyList<Currency> CurrencyList { get; } = MoneyFormatter.Supported;

    [ObservableProperty]
    private Currency? _selectedCurrency;

    partial void OnSelectedCurrencyChanged(Currency? value)
    {
        // Guard the load itself: LoadProfileAsync sets this from the profile, and writing back then
        // would turn "not chosen, the device region answers" into a choice nobody made.
        if (value == null || _isTakingIn || Profile.CurrencyCode == value.Code)
        {
            return;
        }

        Profile.CurrencyCode = value.Code;
    }

    // ---- Crash report ----
    // The section stays invisible until something has actually crashed, so in the normal case this
    // costs the settings screen nothing.

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCrashReport))]
    private string? _crashReportText;

    public bool HasCrashReport => !string.IsNullOrEmpty(CrashReportText);

    public void RefreshCrashReport() => CrashReportText = _crashReporter.ReadLast();

    [RelayCommand]
    private async Task ShareCrashReportAsync()
    {
        var path = _crashReporter.ReportPath;
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        await _shareService.ShareFileAsync(AppResources.CrashReportTitle, path);
    }

    [RelayCommand]
    private async Task ClearCrashReportAsync()
    {
        var confirmed = await _dialogService.ShowConfirmationAsync(
            AppResources.CrashReportTitle,
            AppResources.CrashReportClearConfirm,
            AppResources.DeleteConfirmYes,
            AppResources.DeleteConfirmNo);

        if (!confirmed)
        {
            return;
        }

        _crashReporter.Clear();
        RefreshCrashReport();
    }

    // ---- App lock (PIN + optional biometrics) ----

    public bool IsLockEnabled => _appLockService.IsLockEnabled;
    public bool IsLockDisabled => !_appLockService.IsLockEnabled;

    public bool IsBiometricEnabled
    {
        get => _appLockService.IsBiometricEnabled;
        set
        {
            if (_appLockService.IsBiometricEnabled == value) return;

            if (value)
            {
                _ = EnableBiometricAsync();
            }
            else
            {
                _appLockService.IsBiometricEnabled = false;
                OnPropertyChanged();
            }
        }
    }

    private async Task EnableBiometricAsync()
    {
        var available = await _biometricService.IsAvailableAsync();
        if (!available)
        {
            await _dialogService.ShowAlertAsync(
                Diarion.Resources.Localization.AppResources.BiometricErrorTitle,
                Diarion.Resources.Localization.AppResources.BiometricErrorMessage,
                Diarion.Resources.Localization.AppResources.OkButtonLabel);
            OnPropertyChanged(nameof(IsBiometricEnabled)); // revert the switch in the UI
            return;
        }

        _appLockService.IsBiometricEnabled = true;
        OnPropertyChanged(nameof(IsBiometricEnabled));
    }

    [RelayCommand]
    public async Task SetPinAsync()
    {
        // Full-screen keypad flow (verify current when changing → enter new → repeat) instead of
        // the plain OS prompt dialogs. Lock state refreshes on return via ProfilePage.OnAppearing.
        await WhenSavedAsync();
        await _navigationService.NavigateToAsync("PinSetup");
    }

    [RelayCommand]
    public async Task OpenPromptLibraryAsync()
    {
        await WhenSavedAsync();
        await _navigationService.NavigateToAsync("PromptLibrary");
    }

    [RelayCommand]
    public async Task OpenPromptHistoryAsync()
    {
        await WhenSavedAsync();
        await _navigationService.NavigateToAsync("PromptHistory");
    }

    /// <summary>
    /// Arms every guide again, and runs this screen's one straight away.
    /// </summary>
    /// <remarks>
    /// Only the settings guide can start from here; the other two draw over pages that are not this
    /// one, so they wait to be walked into. The alert says so before the spotlight appears, because
    /// otherwise a guide about settings looks like the whole of what the row promised.
    /// </remarks>
    [RelayCommand]
    public async Task ReplayTourAsync()
    {
        // On a profile read now, like every other write here: the one on screen may be older than
        // what another screen has kept since.
        await WhenSavedAsync();
        var kept = await _profileService.GetUserProfileAsync();
        _tourService.ResetSeen(kept);
        await _profileService.SaveUserProfileAsync(kept);
        await _dialogService.ShowAlertAsync(AppResources.TourReplayLabel, AppResources.TourReplayMessage);

        await Tour.StartAsync(TourId.Settings);
    }

    /// <summary>
    /// The pause switch of the cycle card (spec 24, A2). The switch is a yes or a no; what is kept is
    /// the day it was switched on, since the cycle page names that day and a period that began after
    /// it ends the pause.
    /// </summary>
    public bool IsCyclePaused
    {
        get => Profile.IsCyclePaused;
        set
        {
            if (value == Profile.IsCyclePaused) return;
            Profile.CyclePausedSince = value ? DateTime.Today : null;
        }
    }

    [RelayCommand]
    public async Task OpenCycleAsync()
    {
        // The cycle page counts its forecast from the lengths set here.
        await WhenSavedAsync();
        await _navigationService.NavigateToAsync("Cycle");
    }

    [RelayCommand]
    public async Task RemovePinAsync()
    {
        var confirm = await _dialogService.ShowConfirmationAsync(
            Diarion.Resources.Localization.AppResources.AppLockTitle,
            Diarion.Resources.Localization.AppResources.RemovePinConfirmMessage,
            Diarion.Resources.Localization.AppResources.DeleteConfirmYes,
            Diarion.Resources.Localization.AppResources.DeleteConfirmNo);

        if (!confirm) return;

        _appLockService.RemovePin();
        WeakReferenceMessenger.Default.Send(new AppLockChangedMessage(false));
        NotifyLockState();
    }

    private void NotifyLockState()
    {
        OnPropertyChanged(nameof(IsLockEnabled));
        OnPropertyChanged(nameof(IsLockDisabled));
        OnPropertyChanged(nameof(IsBiometricEnabled));
        OnPropertyChanged(nameof(ShowsWidgetLockedHint));
    }

    partial void OnSelectedGenderItemChanged(GenderItem? value)
    {
        if (value != null && Profile != null)
        {
            Profile.Gender = value.Value;
            // Автоматично пропонуємо увімкнути календар, якщо вибрано "Жіноча", а він ще не активований.
            // Лише коли вік це дозволяє: інакше прапорець став би true під картою, якої не видно, і
            // календар увімкнувся б сам у день, коли дата народження нарешті вказана.
            // І лише коли стать обирає людина: під час читання профілю це саме спрацьовувало для
            // жінки, яка календар вимкнула, і вмикало його знову при кожному першому відкритті екрана.
            if (!_isTakingIn && value.Value == GenderType.Female && !Profile.IsMenstrualTrackingEnabled && Profile.IsCycleFeatureAvailable)
            {
                Profile.IsMenstrualTrackingEnabled = true;
            }
        }
    }

    partial void OnBirthDateInputChanged(DateTime value)
    {
        if (HasBirthDate && Profile != null)
        {
            Profile.BirthDate = value.Date;
        }
    }

    /// <summary>Reveals the picker with a plausible default; the user adjusts from there.</summary>
    [RelayCommand]
    private void SetBirthDate()
    {
        HasBirthDate = true;
        Profile.BirthDate = BirthDateInput.Date;
    }

    /// <summary>Back to "not told". The age-gated sections close; nothing behind them is deleted.</summary>
    [RelayCommand]
    private void ClearBirthDate()
    {
        HasBirthDate = false;
        Profile.BirthDate = null;
    }

    [RelayCommand]
    public void OpenMenu()
    {
        _ = _navigationService.OpenFlyoutAsync();
    }

    /// <summary>The system share sheet with the site link: the only "referral" an app without accounts can have.</summary>
    [RelayCommand]
    public Task ShareAppAsync()
        => _shareService.ShareLinkAsync(AppResources.ShareAppTitle, AppResources.ShareAppMessage, "https://diarion.org");

    [RelayCommand]
    public async Task ExportBackupAsync()
    {
        // The copy holds the settings too: the last change goes in before the file is made.
        await WhenSavedAsync();

        var outcome = await _backupService.ExportBackupAsync(
            () => PromptForPassphraseAsync(AppResources.BackupPassphraseExportPrompt));

        await ReportBackupOutcomeAsync(
            outcome,
            AppResources.BackupExportSuccess ?? "Backup created successfully.");
    }

    [RelayCommand]
    public async Task ImportBackupAsync()
    {
        bool confirm = await _dialogService.ShowConfirmationAsync(
            Diarion.Resources.Localization.AppResources.BackupTitle ?? "Restore Backup",
            Diarion.Resources.Localization.AppResources.BackupImportWarning ?? "This will overwrite your current data. Are you sure?",
            Diarion.Resources.Localization.AppResources.DeleteConfirmYes,
            Diarion.Resources.Localization.AppResources.DeleteConfirmNo);

        if (!confirm) return;

        // A change still on its way must not land in the diary that is about to replace this one.
        await WhenSavedAsync();

        var outcome = await _backupService.ImportBackupAsync(
            () => PromptForPassphraseAsync(AppResources.BackupPassphraseRestorePrompt));

        if (outcome == BackupOutcome.Success)
        {
            // The switches now show the settings of the diary that came in, not of the one replaced.
            await LoadProfileAsync();
        }

        await ReportBackupOutcomeAsync(
            outcome,
            AppResources.BackupImportSuccess ?? "Backup restored. Please restart the app.");
    }

    private async Task<string?> PromptForPassphraseAsync(string message)
    {
        var entered = await _dialogService.ShowPromptAsync(
            AppResources.BackupPassphraseTitle,
            message,
            AppResources.OkButtonLabel,
            AppResources.DeleteConfirmNo);

        // The prompt returns an empty string on cancel as well as on an empty entry; neither is a
        // usable passphrase, so both mean "the user did not go through with it".
        return string.IsNullOrWhiteSpace(entered) ? null : entered;
    }

    /// <summary>
    /// Says what happened, including when it failed. The previous version reported only success, so a
    /// restore that silently did nothing looked identical to one that worked.
    /// </summary>
    private Task ReportBackupOutcomeAsync(BackupOutcome outcome, string successMessage)
    {
        if (outcome == BackupOutcome.Cancelled)
        {
            return Task.CompletedTask;
        }

        var message = outcome switch
        {
            BackupOutcome.Success => successMessage,
            BackupOutcome.WrongPassphrase => AppResources.BackupWrongPassphrase,
            BackupOutcome.NotADiarionBackup => AppResources.BackupNotDiarionFile,
            BackupOutcome.NewerSchema => AppResources.BackupNewerSchema,
            BackupOutcome.LegacyBackupFromAnotherDevice => AppResources.BackupLegacyOtherDevice,
            _ => AppResources.BackupFailed
        };

        return _dialogService.ShowAlertAsync(
            AppResources.BackupTitle ?? "Backup",
            message,
            AppResources.OkButtonLabel);
    }

    [RelayCommand]
    public async Task ExportDataAsync(string format)
    {
        var exportFormat = (format ?? string.Empty).ToLowerInvariant() switch
        {
            "csv" => ExportFormat.Csv,
            "markdown" => ExportFormat.Markdown,
            _ => ExportFormat.Json
        };

        await WhenSavedAsync();

        var success = await _exportService.ExportAndShareAsync(exportFormat);
        if (success)
        {
            await _dialogService.ShowAlertAsync(
                Diarion.Resources.Localization.AppResources.ExportDataTitle,
                Diarion.Resources.Localization.AppResources.ExportSuccessMessage,
                Diarion.Resources.Localization.AppResources.OkButtonLabel);
        }
    }

    [RelayCommand]
    public async Task ClearAllDataAsync()
    {
        bool confirm = await _dialogService.ShowConfirmationAsync(
            Diarion.Resources.Localization.AppResources.ClearAllDataConfirmTitle ?? "Warning",
            Diarion.Resources.Localization.AppResources.ClearAllDataConfirmMsg ?? "Are you sure you want to delete all your data?",
            Diarion.Resources.Localization.AppResources.DeleteConfirmYes,
            Diarion.Resources.Localization.AppResources.DeleteConfirmNo);
            
        if (!confirm) return;

        IsBusy = true;

        // A change still on its way would otherwise be written into the emptied diary.
        await WhenSavedAsync();
        await _profileService.ClearAllDataAsync();

        // The new profile has the reminder off, and the one placed for the old profile would go on
        // arriving every evening: nothing else takes it away.
        _notificationService.CancelDailyJournalReminder();

        // The same for the reminder of the next period (spec 24, A3): the periods it was counted
        // from are gone with the rest.
        _notificationService.CancelCycleReminder();

        // And for the reminders of training days (spec 22, D8): the plan they named is gone, and
        // they were placed anew only at the next start of the app, so until then they went on
        // arriving.
        _notificationService.CancelWorkoutReminders();

        // Reload empty profile
        await LoadProfileAsync();
        IsBusy = false;

        await _dialogService.ShowAlertAsync(
            Diarion.Resources.Localization.AppResources.ClearAllDataConfirmTitle ?? "Warning",
            Diarion.Resources.Localization.AppResources.ClearAllDataSuccessMsg ?? "All your data has been successfully deleted.",
            Diarion.Resources.Localization.AppResources.OkButtonLabel);
    }
}

/// <summary>One row of the widget privacy picker: the level, its name, and the sentence under it.</summary>
public sealed record WidgetPrivacyOption(WidgetPrivacyLevel Level, string Title, string Hint);
