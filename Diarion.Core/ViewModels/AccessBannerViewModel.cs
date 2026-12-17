using System;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Health;
using Diarion.Services.Store;
using Diarion.Services.WhatsNew;
using Diarion.Services.Workouts;

namespace Diarion.ViewModels;

/// <summary>
/// What the home screen says at its top, at most one thing at a time: the read-only banner with
/// its single "Renew" button (spec 15, R5.1); once, after the update, the card telling a 1.0 user
/// until when the app stays free for them (R2.4, three months since 2026-10-25); or, once per
/// release that has news, the card telling someone who already used the app what is new in it.
/// </summary>
public partial class AccessBannerViewModel : ObservableObject, IDisposable
{
    internal const string LegacyCardDismissedKey = "access.legacyCardDismissed";

    private readonly IEntitlementService _entitlements;
    private readonly IEntitlementStore _store;
    private readonly IDispatcherService _dispatcher;
    private readonly IWhatsNewService _whatsNew;
    private readonly IHealthSyncService _health;
    private readonly INavigationService _navigation;

    /// <summary>A card was dismissed in this launch: the news does not jump into its place, it waits for the next one.</summary>
    private bool _newsWaitsForNextLaunch;

    public AccessBannerViewModel(
        IEntitlementService entitlements,
        IEntitlementStore store,
        IDispatcherService dispatcher,
        IWhatsNewService whatsNew,
        IHealthSyncService health,
        INavigationService navigation)
    {
        _entitlements = entitlements;
        _store = store;
        _dispatcher = dispatcher;
        _whatsNew = whatsNew;
        _health = health;
        _navigation = navigation;
        Apply(entitlements.Current);
        _entitlements.Changed += OnChanged;
    }

    [ObservableProperty]
    private bool _isReadOnly;

    /// <summary>
    /// "Your subscription ended" only to someone who had one. A new user who chose "Later" after
    /// onboarding is read-only too, and for them the banner is an invitation, not news of a loss
    /// (spec 15, R4.3).
    /// </summary>
    [ObservableProperty]
    private string _bannerText = AppResources.ReadOnlyBannerText;

    [ObservableProperty]
    private string _bannerButtonText = AppResources.ReadOnlyBannerButton;

    [ObservableProperty]
    private bool _showLegacyCard;

    /// <summary>The welcome card's text with the day the free months end written in.</summary>
    [ObservableProperty]
    private string _legacyCardText = string.Empty;

    /// <summary>
    /// The news card. It waits its turn: a read-only diary is told about access first and a 1.0
    /// user about the free months first, and the news stays untold until they are out of the way.
    /// </summary>
    [ObservableProperty]
    private bool _showWhatsNew;

    /// <summary>What is new; the watch and Apple Health are named only where there is a Health to read.</summary>
    public string WhatsNewText => _health.IsAvailable ? AppResources.WhatsNewText : AppResources.WhatsNewTextNoHealth;

    [RelayCommand]
    private void Renew() =>
        WeakReferenceMessenger.Default.Send(new PaywallRequestedMessage(PaywallReason.UserRequested));

    [RelayCommand]
    private void DismissLegacyCard()
    {
        _store.Set(LegacyCardDismissedKey, "1");
        ShowLegacyCard = false;
        _newsWaitsForNextLaunch = true;
    }

    [RelayCommand]
    private void DismissWhatsNew()
    {
        _whatsNew.MarkSeen();
        ShowWhatsNew = false;
    }

    /// <summary>"Take a look" leads to the workouts, the main news of the release; the card is told and gone.</summary>
    [RelayCommand]
    private Task OpenWhatsNewAsync()
    {
        DismissWhatsNew();
        return _navigation.NavigateToAsync(WorkoutRoutes.Module);
    }

    public void Dispose() => _entitlements.Changed -= OnChanged;

    private void OnChanged(AccessState state) => _dispatcher.InvokeOnMainThread(() => Apply(state));

    private void Apply(AccessState state)
    {
        IsReadOnly = state.IsReadOnly;
        var hadSubscription = _store.Get(EntitlementService.HadSubscriptionKey) == "1";
        var wasLegacy = _store.Get(LegacyAccessDetector.LegacyFreeKey) == "1";

        // Three wordings for one banner: a lapsed subscriber lost something, a 1.0 user's free months
        // ran out, a new user who chose "Later" never had anything to lose.
        BannerText = hadSubscription ? AppResources.ReadOnlyBannerText
            : wasLegacy ? AppResources.ReadOnlyBannerLegacyEndedText
            : AppResources.ReadOnlyBannerNewText;
        BannerButtonText = hadSubscription ? AppResources.ReadOnlyBannerButton : AppResources.ReadOnlyBannerNewButton;

        ShowLegacyCard = state.Source == AccessSource.Legacy && _store.Get(LegacyCardDismissedKey) != "1";
        LegacyCardText = state.Source == AccessSource.Legacy
            ? string.Format(Culture, AppResources.LegacyWelcomeText, LocalDate(state.ExpiresAt))
            : string.Empty;

        ShowWhatsNew = !IsReadOnly && !ShowLegacyCard && !_newsWaitsForNextLaunch && _whatsNew.IsPending;
    }

    private static CultureInfo Culture => AppResources.Culture ?? CultureInfo.CurrentUICulture;

    private static string LocalDate(DateTime? utc) =>
        utc is null ? "—" : utc.Value.ToLocalTime().ToString("d MMMM yyyy", Culture);
}
