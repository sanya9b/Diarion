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

    // --- Language and theme -----------------------------------------------------------------------
    // Both live in the device's preferences, not in the profile, so the page keeps them itself. Each
    // row shows the name of what is chosen and which of its segments carries the mark.

    public static readonly BindableProperty LanguageIndexProperty = BindableProperty.Create(
        nameof(LanguageIndex), typeof(int), typeof(ProfilePage), 0);

    public static readonly BindableProperty LanguageNameProperty = BindableProperty.Create(
        nameof(LanguageName), typeof(string), typeof(ProfilePage), string.Empty);

    public static readonly BindableProperty ThemeIndexProperty = BindableProperty.Create(
        nameof(ThemeIndex), typeof(int), typeof(ProfilePage), 0);

    public static readonly BindableProperty ThemeNameProperty = BindableProperty.Create(
        nameof(ThemeName), typeof(string), typeof(ProfilePage), string.Empty);

    /// <summary>The segment that carries the mark: 0 English, 1 Ukrainian.</summary>
    public int LanguageIndex
    {
        get => (int)GetValue(LanguageIndexProperty);
        set => SetValue(LanguageIndexProperty, value);
    }

    public string LanguageName
    {
        get => (string)GetValue(LanguageNameProperty);
        set => SetValue(LanguageNameProperty, value);
    }

    /// <summary>The segment that carries the mark: 0 light, 1 dark, 2 pink.</summary>
    public int ThemeIndex
    {
        get => (int)GetValue(ThemeIndexProperty);
        set => SetValue(ThemeIndexProperty, value);
    }

    public string ThemeName
    {
        get => (string)GetValue(ThemeNameProperty);
        set => SetValue(ThemeNameProperty, value);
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

        ShowLanguage(CurrentLanguage());
        ShowTheme(Diarion.Services.ThemeManager.GetCurrentTheme());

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
        // Two of the three targets live on the "Diary" tab, and the guide runs over whichever tab was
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
        _ => null
    };

    // --- Language and theme: the presses ----------------------------------------------------------

    private const string English = "en";
    private const string Ukrainian = "uk";

    /// <summary>The language the app is speaking now.</summary>
    /// <remarks>
    /// Asked of the resources, not of the stored preference: until somebody chooses, the preference
    /// is empty and the app follows the phone (App.xaml.cs), so a default of "en" put the mark on EN
    /// over a Ukrainian screen.
    /// </remarks>
    private static string CurrentLanguage()
    {
        var culture = Diarion.Resources.Localization.AppResources.Culture ?? CultureInfo.CurrentUICulture;
        return culture.TwoLetterISOLanguageName == Ukrainian ? Ukrainian : English;
    }

    private void ShowLanguage(string language)
    {
        var isUkrainian = language == Ukrainian;
        LanguageIndex = isUkrainian ? 1 : 0;
        LanguageName = isUkrainian
            ? Diarion.Resources.Localization.AppResources.LanguageNameUkrainian
            : Diarion.Resources.Localization.AppResources.LanguageNameEnglish;
    }

    /// <summary>The theme the mark stands on.</summary>
    /// <remarks>
    /// Remembered here because a sandbox run with a forced theme answers "the forced one" to every
    /// question about the current theme (ThemeManager.GetCurrentTheme), whatever was pressed since.
    /// </remarks>
    private string _shownTheme = string.Empty;

    private void ShowTheme(string theme)
    {
        _shownTheme = theme;

        if (theme == Diarion.Services.ThemeManager.ThemePink)
        {
            ThemeIndex = 2;
            ThemeName = Diarion.Resources.Localization.AppResources.ThemeNamePink;
        }
        else if (theme == Diarion.Services.ThemeManager.ThemeDark)
        {
            ThemeIndex = 1;
            ThemeName = Diarion.Resources.Localization.AppResources.ThemeNameDark;
        }
        else
        {
            ThemeIndex = 0;
            ThemeName = Diarion.Resources.Localization.AppResources.ThemeNameLight;
        }
    }

    /// <summary>A press on one theme: that theme, not "the next one".</summary>
    private void OnThemeTapped(object? sender, TappedEventArgs e)
    {
        if (Application.Current == null) return;
        if (e.Parameter is not string theme || theme == _shownTheme) return;

        Diarion.Services.ThemeManager.SetTheme(theme);
        // The widgets wear the app's theme (spec 20, D7): the snapshot is rewritten with the new colours.
        WeakReferenceMessenger.Default.Send(new Diarion.Messages.WidgetRefreshRequestedMessage());

        ShowTheme(theme);
    }

    /// <summary>A press on one language: that language. The one already spoken does nothing.</summary>
    private void OnLanguageTapped(object? sender, TappedEventArgs e)
    {
        if (e.Parameter is not string language || language == CurrentLanguage()) return;

        Preferences.Set("AppLanguage", language);

        var culture = new CultureInfo(language);
        Thread.CurrentThread.CurrentCulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        Diarion.Resources.Localization.AppResources.Culture = culture;
        Diarion.Resources.Localization.LocalizationResourceManager.Instance.SetCulture(culture);
        // The widget snapshot carries its labels already localised (spec 20, D4); it is rewritten now.
        WeakReferenceMessenger.Default.Send(new Diarion.Messages.WidgetRefreshRequestedMessage());

        ShowLanguage(language);

        // Every page holds text it read once (x:Static), so the whole shell is built again.
        if (Application.Current?.Windows.Count > 0)
        {
            Dispatcher.Dispatch(async () =>
            {
                var window = Application.Current.Windows[0];
#if IOS || MACCATALYST
                window.Page = new ContentPage { BackgroundColor = Application.Current.UserAppTheme == AppTheme.Dark ? Colors.Black : Colors.White };
                await Task.Delay(50);
#else
                await Task.CompletedTask;
#endif
                window.Page = new AppShell();
            });
        }
    }
}
