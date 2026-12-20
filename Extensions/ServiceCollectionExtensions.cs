using Microsoft.Extensions.DependencyInjection;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Ai.Reports;
using Diarion.Services.Photos;
using Diarion.Services.Backup;
using Diarion.Services.Store;
using Diarion.Services.Widgets;
using Diarion.Services.Workouts;
using Diarion.ViewModels;
using Diarion.ViewModels.Statistics;
using Diarion.ViewModels.Workouts;
using Diarion.Views;

namespace Diarion.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddCoreServices(this IServiceCollection services)
    {
        services.AddSingleton<IDatabaseSeeder, DatabaseSeeder>();
#if IOS
        // Spec 21, D5: the same key, also as a Keychain item that iCloud Keychain carries to the next iPhone.
        services.AddSingleton<IEncryptionKeyProvider, IosKeychainKeyProvider>();
#else
        services.AddSingleton<IEncryptionKeyProvider, SecureStorageKeyProvider>();
#endif
        services.AddSingleton<IAppLockService, AppLockService>();
        services.AddSingleton<IBiometricService, BiometricService>();
        // Subscription state (spec 15). iOS talks to StoreKit 2 through the Swift facade; wherever
        // there is no store yet (Android before Play Billing, Windows, Mac Catalyst) the state
        // grants writing.
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IEntitlementStore, SecureStorageEntitlementStore>();
        services.AddSingleton<IInstallEvidence, MauiInstallEvidence>();
        // The news of a release, told once on the home screen to someone who had the app before it.
        services.AddSingleton<Diarion.Services.WhatsNew.IWhatsNewStore, MauiWhatsNewStore>();
        services.AddSingleton<Diarion.Services.WhatsNew.IWhatsNewService, Diarion.Services.WhatsNew.WhatsNewService>();
#if IOS
        services.AddSingleton<IStoreClient, StoreKitClient>();
#else
        services.AddSingleton<IStoreClient, UnavailableStoreClient>();
#endif
#if DEBUG
        // DIARION_FAKE_STORE=new|legacy: a pretend store for working on the paywall where no store
        // exists (Windows). Debug builds only; Release cannot even see the type.
        DebugStoreOverrides.Apply(services);
        // DIARION_SANDBOX_WHATSNEW=1: a sandbox run is told the news of the release as if it had
        // just updated, whatever its preferences say. The later registration is the one resolved.
        if (DebugSandbox.ShowsWhatsNew)
        {
            services.AddSingleton<Diarion.Services.WhatsNew.IWhatsNewService, DebugPendingWhatsNew>();
        }
#endif
        services.AddSingleton<IExternalLinkService, MauiExternalLinkService>();
        services.AddSingleton<PaywallPresenter>();
        services.AddSingleton<ReminderAccessCoordinator>();
        services.AddSingleton<ILegacyAccessDetector, LegacyAccessDetector>();
        services.AddSingleton<IEntitlementService, EntitlementService>();
        services.AddSingleton<IAccessGuard, AccessGuard>();
        services.AddSingleton<IDatabaseContext, DatabaseContext>();
        // The platform service behind a read-only gate: no daily or habit reminder is scheduled
        // while the diary is read-only; the coordinator puts them back when access returns.
        // The device's own synthesizer, for reminders that are read aloud (spec 19). The dispatcher
        // speaks when a spoken notification arrives; MauiProgram starts it, because on Android the
        // process that receives the alarm has an application and no window.
        services.AddSingleton<ISpeechService, MauiSpeechService>();
        services.AddSingleton<SpokenReminderDispatcher>();
        services.AddSingleton<LocalNotificationService>();
        services.AddSingleton<INotificationService>(sp => new AccessAwareNotificationService(
            sp.GetRequiredService<LocalNotificationService>(), sp.GetRequiredService<IAccessGuard>()));
        services.AddSingleton<IMotionSettings, MotionSettings>();
        services.AddSingleton<IMoodIconSetService, MoodIconSetService>();
        services.AddSingleton<ITodoService, TodoService>();
        services.AddSingleton<IHabitService, HabitService>();
        services.AddSingleton<IBodyMeasurementService, BodyMeasurementService>();
        // The photos of the diary, one store for every kind of owner (spec 24, step E).
        services.AddSingleton<IPhotoService, PhotoService>();
        services.AddSingleton<IGuidedPromptService, GuidedPromptService>();
        services.AddSingleton<IDiaryHabitSyncService, DiaryHabitSyncService>();
        services.AddSingleton<IFinanceService, FinanceService>();
        services.AddSingleton<IWishlistService, WishlistService>();
        services.AddSingleton<IProfileService, ProfileService>();
        services.AddSingleton<IAuxiliaryService, AuxiliaryService>();
        services.AddSingleton<IDiaryService, DiaryService>();
        services.AddSingleton<INoteService, NoteService>();
        services.AddSingleton<ICycleLogService, CycleLogService>();
        // The reminder of the next period (spec 24, A3): follows the recorded periods and the settings.
        services.AddSingleton<ICycleReminderService, CycleReminderService>();
        services.AddSingleton<ICalendarService, CalendarService>();
        services.AddSingleton<IStatisticsService, StatisticsService>();
        // Spec 23: what Apple Health measured, a row per day. The correlations read it from here.
        services.AddSingleton<Diarion.Services.Health.IHealthDayStore, Diarion.Services.Health.HealthDayStore>();
        // The measured nights as the day screen shows them, each with its score: the day screen,
        // the sleep statistics and the period review count the same night (spec 23, D18 and D19).
        services.AddSingleton<Diarion.Services.Health.IMeasuredSleep, Diarion.Services.Health.MeasuredSleep>();
        // Sleep and steps come into it from Health, a switch per metric, where there is a Health:
        // the HEALTHKIT symbol is the iPhone build's (Diarion.csproj), everywhere else the source
        // is empty and the card in Profile is not shown.
#if IOS && HEALTHKIT
        services.AddSingleton<Diarion.Services.Health.IHealthMetricsSource, IosHealthMetricsSource>();
#else
        services.AddSingleton<Diarion.Services.Health.IHealthMetricsSource, Diarion.Services.Health.NullHealthMetricsSource>();
#endif
        services.AddSingleton<Diarion.Services.Health.IHealthConsentStore, PreferencesHealthConsentStore>();
#if DEBUG
        // A sandbox run can ask for a made-up Health, to look at the card where there is none. The
        // later registration is the one that is resolved.
        if (DebugSandbox.FakesHealth)
        {
            services.AddSingleton<Diarion.Services.Health.IHealthMetricsSource, DebugHealthMetricsSource>();
            services.AddSingleton<Diarion.Services.Health.IHealthConsentStore, Diarion.Services.Health.InMemoryHealthConsentStore>();
        }
#endif
        services.AddSingleton<Diarion.Services.Health.IHealthSyncService, Diarion.Services.Health.HealthSyncService>();
        services.AddSingleton<ICorrelationService, CorrelationService>();
        services.AddSingleton<IMenuConfigurationService, MenuConfigurationService>();
        services.AddSingleton<IOnboardingModuleService, OnboardingModuleService>();
        services.AddSingleton<ITourService, TourService>();
        services.AddSingleton<IBackupService, BackupService>();
        // Scheduled copies to a folder of the user's choosing (roadmap 0.1). The folder provider is
        // the platform's own — SAF on Android, security-scoped bookmarks on iOS, the FutureAccessList
        // on Windows; the schedule, the envelope and the pruning are Core's and tested there. Where
        // there is no provider the card says so instead of offering a switch.
#if ANDROID
        services.AddSingleton<IBackupFolderService, AndroidBackupFolderService>();
#elif IOS
        services.AddSingleton<IBackupFolderService, IosBackupFolderService>();
#elif WINDOWS
        services.AddSingleton<IBackupFolderService, WindowsBackupFolderService>();
#else
        services.AddSingleton<IBackupFolderService, NullBackupFolderService>();
#endif
        services.AddSingleton<IScheduledBackupStore, PreferencesScheduledBackupStore>();
        services.AddSingleton<IScheduledBackupService, ScheduledBackupService>();
        // Spec 21: the recovery copy in the platform's cloud container, with the user's say-so.
#if IOS
        services.AddSingleton<Diarion.Services.Recovery.IRecoveryStore, IosRecoveryStore>();
#else
        services.AddSingleton<Diarion.Services.Recovery.IRecoveryStore, Diarion.Services.Recovery.NullRecoveryStore>();
#endif
        services.AddSingleton<Diarion.Services.Recovery.ICloudRecoverySettingsStore, PreferencesCloudRecoveryStore>();
        services.AddSingleton<Diarion.Services.Recovery.CloudRecoveryService>();
        services.AddSingleton<Diarion.Services.Recovery.ICloudRecoveryService>(sp => sp.GetRequiredService<Diarion.Services.Recovery.CloudRecoveryService>());
        services.AddSingleton<IExportService, ExportService>();
        services.AddSingleton<INavigationService, MauiNavigationService>();
        services.AddSingleton<IDialogService, MauiDialogService>();
        services.AddSingleton<IFileSystemService, MauiFileSystemService>();
        services.AddSingleton<IShareService, MauiShareService>();
        // Rating request (growth, 2026-11-13): the policy is shared, the sheet is iOS-only for now.
        services.AddSingleton<Diarion.Services.Review.IReviewPromptService, Diarion.Services.Review.ReviewPromptService>();
#if IOS
        services.AddSingleton<Diarion.Services.Review.IReviewPrompter, IosReviewPrompter>();
#else
        services.AddSingleton<Diarion.Services.Review.IReviewPrompter, NullReviewPrompter>();
#endif
        services.AddSingleton<IFilePickerService, MauiFilePickerService>();
        services.AddSingleton<IPhotoSource, MauiPhotoSource>();
        services.AddSingleton<IDispatcherService, MauiDispatcherService>();
        // How much of the window the keyboard covers, for a formatting bar laid out under the note.
        // Android moves the window instead and answers zero, which is measured rather than assumed.
        // iOS is the platform that slides the keyboard over the page — and there the bar is not in
        // the page at all: it rides on the keyboard as its accessory view (RichTextBlockHandler.Apple),
        // so the system lifts it and nothing here has to know how tall the keyboard is. Singleton: it
        // holds a subscription to the platform for the life of the app.
#if ANDROID
        services.AddSingleton<IKeyboardInsetService, AndroidKeyboardInsetService>();
#else
        services.AddSingleton<IKeyboardInsetService, NoKeyboardInsetService>();
#endif

        // Word search over the diary and notes (the search screen; its tile is retired for now).
        services.AddSingleton<Diarion.Services.Search.ISearchService, Diarion.Services.Search.SearchService>();

        // Periodic reports over the API (spec 14). The builder only gathers what the app already knows
        // about a period; nothing here touches the network. The on-device AI that used to be registered
        // beside it — encoder, index, downloads, chat — was removed on 2026-10-21.
        services.AddSingleton<ISnapshotBuilder, SnapshotBuilder>();
        // The local review tab: the same snapshot, twice, compared on the device. No network, no model.
        services.AddSingleton<Diarion.Services.Reports.IPeriodReviewService, Diarion.Services.Reports.PeriodReviewService>();

        // Workouts (spec 22). The catalogue is a file inside the app, read and checked once; the
        // timeline builder is a pure function of it.
        services.AddSingleton<IWorkoutCatalog>(_ => WorkoutCatalog.LoadEmbedded());
        services.AddSingleton<WorkoutTimelineBuilder>();
        // Session records, built workouts and runs of plans, with the streak, the marks and the
        // offer about the level worked out from them.
        services.AddSingleton<IWorkoutService, WorkoutService>();
        // The programs to a result (R18): their runs and the days done in them.
        services.AddSingleton<IProgressionService, ProgressionService>();
        // The weights of the workouts by sets (R19): what a set was lifted with, and how it grew.
        services.AddSingleton<IWorkoutLoadService, WorkoutLoadService>();
#if DEBUG
        // A sandbox run asked for made-up weights. The later registration is the one that is resolved.
        if (DebugSandbox.FakesLoads)
        {
            services.AddSingleton<IWorkoutLoadService, DebugWorkoutLoads>();
        }
#endif
        // Who may start which workout (R10). The tier is not asked about until phase F.
        services.AddSingleton(WorkoutAccessPolicy.Current);
#if DEBUG
        // DIARION_FAKE_PLUS=1: the tier rule on, for working on the showcase and the Plus screen.
        DebugStoreOverrides.ApplyWorkoutPolicy(services);
#endif
#if TESTER_PLUS
        // A tester's build (-p:DiarionTesterPlus=true; the owner, 2026-12-20: in test builds
        // nothing of the workouts may say "Plus is needed"): the tier is not asked about. The
        // later registration is the one that is resolved. A build for the store is made without
        // the flag and compiles none of this.
        services.AddSingleton(new WorkoutAccessPolicy(PlusRequired: false));
#endif
        services.AddSingleton<IWorkoutAccess, WorkoutAccess>();
        services.AddSingleton<IWorkoutReminderService, WorkoutReminderService>();
        // A workout that counts ticks the diary's habit "Physical activity" on its day.
        services.AddSingleton<IWorkoutHabitMarker, WorkoutHabitMarker>();
        // A session done on this phone goes to Apple Health, once the person has said so (R16).
        // The store is HealthKit on an iPhone and nothing elsewhere; the person's word is kept on
        // the device, beside the switches of sleep and steps.
#if IOS && HEALTHKIT
        services.AddSingleton<IWorkoutHealthStore, IosWorkoutHealthStore>();
#else
        services.AddSingleton<IWorkoutHealthStore, NullWorkoutHealthStore>();
#endif
        services.AddSingleton<IWorkoutHealthConsentStore, PreferencesWorkoutHealthConsentStore>();
#if DEBUG
        // The made-up Health of a sandbox run takes workouts too. The later registration is the
        // one that is resolved.
        if (DebugSandbox.FakesHealth)
        {
            services.AddSingleton<IWorkoutHealthStore, DebugWorkoutHealthStore>();
            services.AddSingleton<IWorkoutHealthConsentStore, InMemoryWorkoutHealthConsentStore>();
        }
#endif
        services.AddSingleton<IWorkoutHealthWriter, WorkoutHealthWriter>();
        services.AddSingleton<IWorkoutWidgetSource, WorkoutWidgetSource>();
        // What the session screen needs from the device: a timer that ticks on the UI thread, a
        // display that stays on, and the voice with its four signals (R6).
        services.AddSingleton<IUiTimer, MauiUiTimer>();
        services.AddSingleton<IScreenAwakeService, MauiScreenAwakeService>();
        services.AddSingleton<IWorkoutCuePlayer, WorkoutCuePlayer>();
        // The card a running session keeps on the lock screen and in the Dynamic Island (R14).
#if IOS
        services.AddSingleton<IWorkoutLiveActivity, IosWorkoutLiveActivity>();
#else
        services.AddSingleton<IWorkoutLiveActivity, NullWorkoutLiveActivity>();
#endif
        // The Apple Watch app (R15). Sessions done on the wrist enter the diary through the inbox;
        // the level, the language and the access rule go the other way. The line itself is iOS only.
        services.AddSingleton<WatchSessionInbox>();
        services.AddSingleton<WatchStateSource>();
        services.AddSingleton<WatchStateCoordinator>();
#if IOS
        services.AddSingleton<IosWatchLink>();
        services.AddSingleton<IWatchStateSink>(provider => provider.GetRequiredService<IosWatchLink>());
        services.AddSingleton<IWatchPoseSink>(provider => provider.GetRequiredService<IosWatchLink>());
        services.AddSingleton<IWatchLiveLink>(provider => provider.GetRequiredService<IosWatchLink>());
#else
        services.AddSingleton<IWatchStateSink, NullWatchStateSink>();
        services.AddSingleton<IWatchPoseSink, NullWatchPoseSink>();
        services.AddSingleton<IWatchLiveLink, NullWatchLiveLink>();
#endif
        // A session started on the phone is shown on the watch, which measures it (R17).
        services.AddSingleton<IWorkoutWatchMirror, WorkoutWatchMirror>();
#if DEBUG
        // A sandbox run can ask for a made-up watch, to look at what a real one would be sent. The
        // later registration is the one that is resolved.
        if (DebugSandbox.FakesWatch)
        {
            services.AddSingleton<IWatchPoseSink, DebugWatchPoseSink>();
        }
#endif
        // The films the watch shows between the countdowns of an exercise (spec 22, D12): the
        // person's own figure, drawn on the phone at the watch's size and kept apart from the
        // lists' pictures.
        // A sandbox run keeps them in the sandbox. On Windows the build's number never changes, so
        // films kept in the app's own cache were handed over again where they should have been
        // drawn anew, and drawing them anew is what such a run is for (the pack in the watch app).
        var watchPoses = Path.Combine(DebugSandbox.CacheDirectory ?? FileSystem.CacheDirectory, "watch-poses");
        services.AddSingleton(provider => new WatchPoses(
            new ExercisePictureStore(Path.Combine(watchPoses, "pictures"), AppInfo.BuildString),
            provider.GetRequiredService<IWatchPoseSink>(),
            provider.GetRequiredService<IWorkoutCatalog>(),
            watchPoses,
            AppInfo.BuildString));
        // The small pictures of exercises in the list before a session: drawn on the phone from the
        // person's own figure and kept in the cache, never past the build that drew them.
        services.AddSingleton<IExercisePictureStore>(_ => new ExercisePictureStore(
            Path.Combine(FileSystem.CacheDirectory, "exercise-pictures"), AppInfo.BuildString));

        // Home-screen widgets (spec 20). The widget process never opens the database: the app writes a
        // small snapshot at the privacy level in force and the widgets only read it. Where there are no
        // widgets the publisher says so and the coordinator stays idle.
        services.AddSingleton<IWidgetThemeProvider, MauiWidgetThemeProvider>();
        services.AddSingleton<IWidgetSnapshotService, WidgetSnapshotService>();
#if ANDROID
        services.AddSingleton<IWidgetSnapshotPublisher, AndroidWidgetSnapshotPublisher>();
#elif IOS
        services.AddSingleton<IWidgetSnapshotPublisher, IosWidgetSnapshotPublisher>();
#else
        services.AddSingleton<IWidgetSnapshotPublisher, NullWidgetSnapshotPublisher>();
#endif
        services.AddSingleton<WidgetSnapshotCoordinator>();
        services.AddSingleton<IDeepLinkService, MauiDeepLinkService>();

        return services;
    }

    public static IServiceCollection AddAppViewModels(this IServiceCollection services)
    {
        services.AddTransient<CalendarSectionViewModel>();
        services.AddTransient<PlannerSectionViewModel>();
        services.AddTransient<QuickMenuViewModel>();
        services.AddTransient<HabitsSectionViewModel>();
        services.AddTransient<CycleStatusViewModel>();
        services.AddTransient<QuickNoteViewModel>();
        services.AddTransient<Diarion.ViewModels.Workouts.WorkoutDayViewModel>();
        services.AddTransient<MainViewModel>();
        services.AddTransient<LockViewModel>();
        services.AddTransient<PinSetupViewModel>();
        services.AddTransient<OnboardingViewModel>();
        services.AddTransient<TourViewModel>();
        services.AddTransient<DiaryDetailViewModel>();
        services.AddTransient<TodoDetailViewModel>();
        services.AddTransient<ProfileViewModel>();
        services.AddTransient<PaywallViewModel>();
        services.AddTransient<SubscriptionSectionViewModel>();
        services.AddTransient<AccessBannerViewModel>();
        services.AddTransient<HabitTrackerViewModel>();
        services.AddTransient<GoodDeedsViewModel>();
        services.AddTransient<BodyMeasurementsViewModel>();
        // A row of photos for each place that shows them (the day, a happy moment's form), and the
        // one screen that shows a photo whole.
        services.AddTransient<PhotoStripViewModel>();
        services.AddTransient<MealPhotosViewModel>();
        services.AddTransient<PhotoViewerViewModel>();
        services.AddTransient<ReadingTrackerViewModel>();
        services.AddTransient<HappyMomentsViewModel>();
        
        services.AddTransient<MoodStatsViewModel>();
        services.AddTransient<SleepStatsViewModel>();
        services.AddTransient<ProductivityStatsViewModel>();
        services.AddTransient<FinanceStatsViewModel>();
        services.AddTransient<HabitStatsViewModel>();
        services.AddTransient<CycleStatsViewModel>();
        services.AddTransient<WorkoutStatsViewModel>();
        services.AddTransient<PeriodReviewViewModel>();
        services.AddTransient<StatisticsViewModel>();
        
        services.AddTransient<WishlistViewModel>();
        services.AddTransient<FinanceViewModel>();
        services.AddTransient<SearchViewModel>();
        services.AddTransient<NotesViewModel>();
        services.AddTransient<NoteDetailViewModel>();
        services.AddTransient<HabitEditorViewModel>();
        services.AddTransient<PromptLibraryViewModel>();
        services.AddTransient<PromptEditorViewModel>();
        services.AddTransient<PromptHistoryViewModel>();
        services.AddTransient<CycleViewModel>();
        services.AddTransient<CycleRecordViewModel>();
        services.AddTransient<MoodIconSetViewModel>();
        services.AddTransient<SnapshotPreviewViewModel>();
        services.AddTransient<ScheduledBackupViewModel>();
        services.AddTransient<CloudRecoveryViewModel>();
        services.AddTransient<HealthAccessViewModel>();
        services.AddTransient<HealthDayViewModel>();
        services.AddTransient<RecoveryViewModel>();
        services.AddTransient<WorkoutsViewModel>();
        services.AddTransient<WorkoutBuilderViewModel>();
        services.AddTransient<WorkoutSessionViewModel>();
        services.AddTransient<WorkoutSummaryViewModel>();
        services.AddTransient<WorkoutSettingsViewModel>();
        services.AddTransient<WorkoutPlanViewModel>();
        // The programs to a result (R18): the leaf of cards, the screen of a program, a day of it.
        services.AddTransient<ProgressionsViewModel>();
        services.AddTransient<ProgressionViewModel>();
        services.AddTransient<ProgressionSessionViewModel>();
        services.AddTransient<SetWorkoutsViewModel>();
        services.AddTransient<SetWorkoutViewModel>();
        services.AddTransient<SetWorkoutSessionViewModel>();

        return services;
    }

    public static IServiceCollection AddAppViews(this IServiceCollection services)
    {
        services.AddTransient<MainPage>();
        services.AddTransient<LockPage>();
        services.AddTransient<PinSetupPage>();
        services.AddTransient<OnboardingPage>();
        services.AddTransient<RecoveryPage>();
        services.AddTransient<DiaryDetailPage>();
        services.AddTransient<TodoDetailPage>();
        services.AddTransient<ProfilePage>();
        services.AddTransient<HabitTrackerPage>();
        services.AddTransient<GoodDeedsPage>();
        services.AddTransient<BodyMeasurementsPage>();
        services.AddTransient<PhotoViewerPage>();
        services.AddTransient<ReadingTrackerPage>();
        services.AddTransient<HappyMomentsPage>();
        services.AddTransient<StatisticsPage>();
        services.AddTransient<WishlistPage>();
        services.AddTransient<FinancePage>();
        services.AddTransient<SearchPage>();
        services.AddTransient<NotesPage>();
        services.AddTransient<NoteDetailPage>();
        services.AddTransient<HabitEditorPage>();
        services.AddTransient<PromptLibraryPage>();
        services.AddTransient<PromptEditorPage>();
        services.AddTransient<PromptHistoryPage>();
        services.AddTransient<CyclePage>();
        services.AddTransient<SnapshotPreviewPage>();
        services.AddTransient<PaywallPage>();
        services.AddTransient<WorkoutsPage>();
        services.AddTransient<WorkoutBuilderPage>();
        services.AddTransient<WorkoutSessionPage>();
        services.AddTransient<WorkoutSummaryPage>();
        services.AddTransient<WorkoutSettingsPage>();
        services.AddTransient<WorkoutPlanPage>();
        services.AddTransient<WorkoutProgressionPage>();
        services.AddTransient<WorkoutProgressionSessionPage>();
        services.AddTransient<WorkoutSetWorkoutPage>();
        services.AddTransient<WorkoutSetSessionPage>();

        return services;
    }
}