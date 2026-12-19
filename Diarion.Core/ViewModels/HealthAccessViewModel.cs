using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Health;
using Diarion.Services.Workouts;

namespace Diarion.ViewModels;

/// <summary>
/// The "Apple Health" card in Profile (spec 23, D1): two switches, sleep and steps, each asked about
/// by itself. A switch going on shows the app's own words first and the system's sheet after them
/// (D3); a switch going off says that what was gathered is deleted, and asks (D13). A month of
/// nothing from Health under a switch that is on shows where to look at the permission (D4).
/// <para>
/// And a third switch, the other way (spec 22, R16): the workouts done on this iPhone are written
/// to Health. Nothing is read or gathered for it, so switching it off deletes nothing and asks
/// nothing; and since the system does tell an app that it may not write, the line under it says so
/// at once, not after a month.
/// </para>
/// </summary>
public partial class HealthAccessViewModel : ObservableObject
{
    /// <summary>
    /// What a screen passes to the settings route to have it open on this card, not on whatever
    /// was left open there: the hint in Statistics does (spec 23, D1).
    /// </summary>
    public const string RouteParameter = "section";

    public const string RouteValue = "health";

    private readonly IHealthSyncService _health;
    private readonly IDialogService _dialogs;
    private readonly IWorkoutHealthWriter? _workouts;

    /// <summary>True while a switch is being set by the card itself, not by the person.</summary>
    private bool _applying;

    public HealthAccessViewModel(IHealthSyncService health, IDialogService dialogs, IWorkoutHealthWriter? workouts = null)
    {
        _health = health;
        _dialogs = dialogs;
        _workouts = workouts;
    }

    /// <summary>False where there is no Health (Android, Windows): the card is not shown at all.</summary>
    public bool IsSupported => _health.IsAvailable;

    [ObservableProperty]
    private bool _isSleepEnabled;

    [ObservableProperty]
    private bool _isStepsEnabled;

    /// <summary>The workouts done on this iPhone go to Health.</summary>
    [ObservableProperty]
    private bool _isWorkoutsEnabled;

    /// <summary>The switch is on and the system's own permission says no.</summary>
    [ObservableProperty]
    private bool _showWorkoutsRefusedHint;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    private bool _isBusy;

    public bool IsNotBusy => !IsBusy;

    /// <summary>
    /// The switch is on and Health has given nothing for a month: that is how a "no" on the system's
    /// sheet looks from here, since the system does not tell an app it was refused (D4).
    /// </summary>
    [ObservableProperty]
    private bool _showSleepQuietHint;

    [ObservableProperty]
    private bool _showStepsQuietHint;

    /// <summary>Reads the switches into the card. Called on every appearance of the screen.</summary>
    public async Task LoadAsync()
    {
        if (!IsSupported) return;

        Apply(HealthMetric.Sleep, _health.IsEnabled(HealthMetric.Sleep));
        Apply(HealthMetric.Steps, _health.IsEnabled(HealthMetric.Steps));
        ShowWorkouts();
        await RefreshHintsAsync();
    }

    partial void OnIsSleepEnabledChanged(bool value)
    {
        if (!_applying) _ = SetAsync(HealthMetric.Sleep, value);
    }

    partial void OnIsStepsEnabledChanged(bool value)
    {
        if (!_applying) _ = SetAsync(HealthMetric.Steps, value);
    }

    partial void OnIsWorkoutsEnabledChanged(bool value)
    {
        if (!_applying) LastChange = SetWorkoutsAsync(value);
    }

    /// <summary>What the last move of a switch set going; here so that a test can wait for it.</summary>
    public Task? LastChange { get; private set; }

    private Task SetAsync(HealthMetric metric, bool on)
    {
        var change = on ? SwitchOnAsync(metric) : SwitchOffAsync(metric);
        LastChange = change;
        return change;
    }

    private async Task SwitchOnAsync(HealthMetric metric)
    {
        IsBusy = true;
        try
        {
            // One button, and it says "Continue": Apple's guidelines ask that a screen shown before a
            // system request neither looks like the permission itself nor offers a way round the
            // system's sheet. The "no" is said there, and the switch can be put back after it.
            var sleep = metric == HealthMetric.Sleep;
            await _dialogs.ShowAlertAsync(
                sleep ? AppResources.HealthConsentSleepTitle : AppResources.HealthConsentStepsTitle,
                sleep ? AppResources.HealthConsentSleepText : AppResources.HealthConsentStepsText,
                AppResources.HealthConsentContinue);

            if (!await _health.SetEnabledAsync(metric, true))
            {
                Apply(metric, false);
                await _dialogs.ShowAlertAsync(AppResources.HealthCardTitle, AppResources.HealthCouldNotAsk, AppResources.OkButtonLabel);
                return;
            }

            await RefreshHintsAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Switching {metric} on failed: {ex}");
            Apply(metric, _health.IsEnabled(metric));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SwitchOffAsync(HealthMetric metric)
    {
        IsBusy = true;
        try
        {
            var agreed = await _dialogs.ShowConfirmationAsync(
                AppResources.HealthCardTitle,
                metric == HealthMetric.Sleep ? AppResources.HealthOffSleepText : AppResources.HealthOffStepsText,
                AppResources.HealthOffConfirm,
                AppResources.HealthOffKeep);

            if (!agreed)
            {
                Apply(metric, true);
                return;
            }

            await _health.SetEnabledAsync(metric, false);
            await RefreshHintsAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Switching {metric} off failed: {ex}");
            Apply(metric, _health.IsEnabled(metric));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SetWorkoutsAsync(bool on)
    {
        if (_workouts is null) return;

        if (!on)
        {
            _workouts.Disable();
            ShowWorkouts();
            return;
        }

        IsBusy = true;
        try
        {
            // The same order as for sleep and steps: the app's own words, one button, the system's sheet.
            await _dialogs.ShowAlertAsync(
                AppResources.HealthConsentWorkoutsTitle,
                AppResources.HealthConsentWorkoutsText,
                AppResources.HealthConsentContinue);

            if (!await _workouts.EnableAsync())
            {
                ShowWorkouts();
                await _dialogs.ShowAlertAsync(AppResources.HealthCardTitle, AppResources.HealthCouldNotAsk, AppResources.OkButtonLabel);
                return;
            }

            ShowWorkouts();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Switching workouts on failed: {ex}");
            ShowWorkouts();
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Reads the third switch from where it is kept, without treating that as the person's doing.</summary>
    private void ShowWorkouts()
    {
        var status = _workouts?.Status ?? WorkoutHealthStatus.Unavailable;
        _applying = true;
        try
        {
            IsWorkoutsEnabled = status is WorkoutHealthStatus.On or WorkoutHealthStatus.Refused;
        }
        finally
        {
            _applying = false;
        }

        ShowWorkoutsRefusedHint = status == WorkoutHealthStatus.Refused;
    }

    /// <summary>Sets a switch without treating that as the person's doing.</summary>
    private void Apply(HealthMetric metric, bool on)
    {
        _applying = true;
        try
        {
            if (metric == HealthMetric.Sleep)
            {
                IsSleepEnabled = on;
            }
            else
            {
                IsStepsEnabled = on;
            }
        }
        finally
        {
            _applying = false;
        }
    }

    private async Task RefreshHintsAsync()
    {
        ShowSleepQuietHint = IsSleepEnabled && !await _health.HasRecentDataAsync(HealthMetric.Sleep);
        ShowStepsQuietHint = IsStepsEnabled && !await _health.HasRecentDataAsync(HealthMetric.Steps);
    }
}
