using CommunityToolkit.Mvvm.Messaging;
using System.Globalization;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.ViewModels;
using Microsoft.Maui.Controls;

namespace Diarion.Views;

public partial class ProfilePage : ContentPage, IQueryAttributable
{
    private readonly ProfileViewModel _viewModel;

    public static readonly BindableProperty LangThumbAlignmentProperty = BindableProperty.Create(
        nameof(LangThumbAlignment), typeof(LayoutOptions), typeof(ProfilePage), LayoutOptions.Start);

    public static readonly BindableProperty ThemeThumbAlignmentProperty = BindableProperty.Create(
        nameof(ThemeThumbAlignment), typeof(LayoutOptions), typeof(ProfilePage), LayoutOptions.Start);

    public LayoutOptions LangThumbAlignment
    {
        get => (LayoutOptions)GetValue(LangThumbAlignmentProperty);
        set => SetValue(LangThumbAlignmentProperty, value);
    }

    public LayoutOptions ThemeThumbAlignment
    {
        get => (LayoutOptions)GetValue(ThemeThumbAlignmentProperty);
        set => SetValue(ThemeThumbAlignmentProperty, value);
    }

    private readonly ScheduledBackupViewModel _autoBackup;
    private readonly CloudRecoveryViewModel _cloudRecovery;
    private readonly HealthAccessViewModel _health;

    /// <summary>Asked to open on the "Apple Health" card; done once, on the next appearance.</summary>
    private bool _revealHealthCard;

    /// <summary>True between the page's data being loaded and the page going away.</summary>
    private bool _loaded;

    public ProfilePage(
        ProfileViewModel viewModel,
        SubscriptionSectionViewModel subscription,
        MoodIconSetViewModel moodIconSets,
        ScheduledBackupViewModel autoBackup,
        CloudRecoveryViewModel cloudRecovery,
        HealthAccessViewModel health)
    {
        InitializeComponent();
        SubscriptionCard.BindingContext = subscription;
        MoodIconSetRow.BindingContext = moodIconSets;
        _autoBackup = autoBackup;
        AutoBackupCard.BindingContext = autoBackup;
        _cloudRecovery = cloudRecovery;
        CloudRecoveryCard.BindingContext = cloudRecovery;
        _health = health;
        HealthCard.BindingContext = health;

        _viewModel = viewModel;
        BindingContext = _viewModel;
        
        var currentLanguage = Preferences.Get("AppLanguage", "en");
        LangThumbAlignment = currentLanguage == "uk" ? LayoutOptions.End : LayoutOptions.Start;

        var currentTheme = Diarion.Services.ThemeManager.GetCurrentTheme();
        if (currentTheme == Diarion.Services.ThemeManager.ThemePink)
            ThemeThumbAlignment = LayoutOptions.End;
        else if (currentTheme == Diarion.Services.ThemeManager.ThemeDark)
            ThemeThumbAlignment = LayoutOptions.Center;
        else
            ThemeThumbAlignment = LayoutOptions.Start;

        TourOverlay.AnchorResolver = AnchorFor;
        TourOverlay.PrepareStepAsync = PrepareTourStepAsync;
        TourOverlay.ScrollHost = PageScroll;
        TourOverlay.Tour = _viewModel.Tour;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await Diarion.Services.PageLoadGuard.RunAsync(this, async () =>
        {
            await _viewModel.LoadProfileAsync();
            // The card reads device-local settings, not the profile; a run that happened at launch
            // shows up here on the next visit.
            _autoBackup.Load();
            await _cloudRecovery.LoadAsync();
            await _health.LoadAsync();
            _loaded = true;
            await RevealHealthCardAsync();

            // After the profile: the guide is about the switches on this screen, and until it is loaded
            // they are showing defaults.
            await _viewModel.Tour.StartAsync(TourId.Settings);
        });
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _loaded = false;
    }

    // --- Arriving for one card --------------------------------------------------------------------

    /// <summary>
    /// The hint in Statistics sends people here for the "Apple Health" card (spec 23, D1). The
    /// parameters can come before the page appears or after, so both ends lead to the same step.
    /// </summary>
    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue(HealthAccessViewModel.RouteParameter, out var section)
            && section as string == HealthAccessViewModel.RouteValue)
        {
            _revealHealthCard = true;
        }

        // Shell hands the same parameters over again on every later visit unless they are taken out.
        query.Clear();

        if (_loaded)
        {
            _ = RevealHealthCardAsync();
        }
    }

    private async Task RevealHealthCardAsync()
    {
        if (!_revealHealthCard) return;
        _revealHealthCard = false;

        // Where there is no Health the card is not there, and the page opens as it always does.
        if (!HealthCard.IsVisible) return;

        try
        {
            _viewModel.SelectedTabIndex = DataTabIndex;

            // The group has only now become visible: until it is measured the card has no place to
            // scroll to. A few short waits, and no scroll at all rather than a wrong one.
            for (var i = 0; i < 10 && HealthCard.Height <= 0; i++)
            {
                await Task.Delay(30);
            }

            if (HealthCard.Height > 0)
            {
                // No animation: this is where the page opens, not a move the person is watching.
                await PageScroll.ScrollToAsync(HealthCard, ScrollToPosition.Start, animated: false);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Opening on the Health card failed: {ex}");
        }
    }

    private const int DataTabIndex = 2;

    // --- Settings guide (onboarding stage 3) ------------------------------------------------------
    // TourOverlayView does the drawing. This half answers what only the page can: which element an
    // id means, and what has to be on screen before it can be measured.

    private Task PrepareTourStepAsync(TourStep step)
    {
        // Two of the four targets live on the "Screen" tab, and the guide runs over whichever tab was
        // left open. The step that points at the tab bar deliberately does not switch: the first
        // thing it says is that these tabs exist, and moving one under the user while saying so is
        // worse than starting wherever they are.
        if (step.Id is TourStepId.SettingsBlocks or TourStepId.SettingsPrompts)
        {
            _viewModel.SelectedTabIndex = ScreenTabIndex;
        }

        return Task.CompletedTask;
    }

    private const int ScreenTabIndex = 1;

    private VisualElement? AnchorFor(TourStepId id) => id switch
    {
        TourStepId.SettingsTabs => TabsAnchor,
        TourStepId.SettingsBlocks => BlocksCardAnchor,
        TourStepId.SettingsPrompts => PromptsCardAnchor,
        TourStepId.SettingsSave => SaveAnchor,
        _ => null
    };

    private async void OnToggleThemeClicked(object? sender, EventArgs e)
    {
        if (Application.Current == null) return;

        var currentTheme = Diarion.Services.ThemeManager.GetCurrentTheme();
        string newTheme;
        
        if (currentTheme == Diarion.Services.ThemeManager.ThemeLight)
            newTheme = Diarion.Services.ThemeManager.ThemeDark;
        else if (currentTheme == Diarion.Services.ThemeManager.ThemeDark)
            newTheme = Diarion.Services.ThemeManager.ThemePink;
        else
            newTheme = Diarion.Services.ThemeManager.ThemeLight;

        Diarion.Services.ThemeManager.SetTheme(newTheme);
        // The widgets wear the app's theme (spec 20, D7): the snapshot is rewritten with the new colours.
        WeakReferenceMessenger.Default.Send(new Diarion.Messages.WidgetRefreshRequestedMessage());

        if (newTheme == Diarion.Services.ThemeManager.ThemePink)
            ThemeThumbAlignment = LayoutOptions.End;
        else if (newTheme == Diarion.Services.ThemeManager.ThemeDark)
            ThemeThumbAlignment = LayoutOptions.Center;
        else
            ThemeThumbAlignment = LayoutOptions.Start;
    }

    private async void OnToggleLanguageClicked(object? sender, EventArgs e)
    {
        var currentLanguage = Preferences.Get("AppLanguage", "en");
        var newCulture = currentLanguage == "uk" ? "en" : "uk";
        Preferences.Set("AppLanguage", newCulture);
        
        var culture = new CultureInfo(newCulture);
        Thread.CurrentThread.CurrentCulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        Diarion.Resources.Localization.AppResources.Culture = culture;
        Diarion.Resources.Localization.LocalizationResourceManager.Instance.SetCulture(culture);
        // The widget snapshot carries its labels already localised (spec 20, D4); it is rewritten now.
        WeakReferenceMessenger.Default.Send(new Diarion.Messages.WidgetRefreshRequestedMessage());

        if (Application.Current?.Windows.Count > 0)
        {
            Dispatcher.Dispatch(async () =>
            {
                var window = Application.Current.Windows[0];
#if IOS || MACCATALYST
                window.Page = new ContentPage { BackgroundColor = Application.Current.UserAppTheme == AppTheme.Dark ? Colors.Black : Colors.White };
                await Task.Delay(50);
#endif
                window.Page = new AppShell();
            });
        }
    }
}
