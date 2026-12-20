using System.Globalization;
using Diarion.Diagnostics;
using Microsoft.Maui.Controls;

namespace Diarion;

public partial class AppShell : Shell
{
    public AppShell()
    {
        using var _ = StartupTrace.Measure("AppShell..ctor");
        
        InitializeComponent();
        StartupTrace.Mark("AppShell.InitializeComponent complete");
        
        Routing.RegisterRoute("DiaryDetail", typeof(Views.DiaryDetailPage));
        Routing.RegisterRoute("TodoDetail", typeof(Views.TodoDetailPage));
        Routing.RegisterRoute("HabitTracker", typeof(Views.HabitTrackerPage));
        Routing.RegisterRoute("ReadingTracker", typeof(Views.ReadingTrackerPage));
        Routing.RegisterRoute("HappyMoments", typeof(Views.HappyMomentsPage));
        Routing.RegisterRoute("GoodDeeds", typeof(Views.GoodDeedsPage));
        Routing.RegisterRoute(Diarion.Services.MenuConfigurationService.BodyRoute, typeof(Views.BodyMeasurementsPage));
        Routing.RegisterRoute(Diarion.ViewModels.PhotoRoutes.Viewer, typeof(Views.PhotoViewerPage));
        Routing.RegisterRoute("Wishlist", typeof(Views.WishlistPage));
        Routing.RegisterRoute("Finance", typeof(Views.FinancePage));
        Routing.RegisterRoute("Notes", typeof(Views.NotesPage));
        Routing.RegisterRoute("NoteDetail", typeof(Views.NoteDetailPage));
        Routing.RegisterRoute("HabitEditor", typeof(Views.HabitEditorPage));
        Routing.RegisterRoute("PinSetup", typeof(Views.PinSetupPage));
        Routing.RegisterRoute("PromptLibrary", typeof(Views.PromptLibraryPage));
        Routing.RegisterRoute("PromptEditor", typeof(Views.PromptEditorPage));
        Routing.RegisterRoute("PromptHistory", typeof(Views.PromptHistoryPage));
        Routing.RegisterRoute("Cycle", typeof(Views.CyclePage));
        Routing.RegisterRoute("Search", typeof(Views.SearchPage));
        Routing.RegisterRoute("SnapshotPreview", typeof(Views.SnapshotPreviewPage));
        Routing.RegisterRoute(Services.Workouts.WorkoutRoutes.Module, typeof(Views.WorkoutsPage));
        Routing.RegisterRoute(Services.Workouts.WorkoutRoutes.Builder, typeof(Views.WorkoutBuilderPage));
        Routing.RegisterRoute(Services.Workouts.WorkoutRoutes.Session, typeof(Views.WorkoutSessionPage));
        Routing.RegisterRoute(Services.Workouts.WorkoutRoutes.Summary, typeof(Views.WorkoutSummaryPage));
        Routing.RegisterRoute(Services.Workouts.WorkoutRoutes.Settings, typeof(Views.WorkoutSettingsPage));
        Routing.RegisterRoute(Services.Workouts.WorkoutRoutes.Plan, typeof(Views.WorkoutPlanPage));
        Routing.RegisterRoute(Services.Workouts.WorkoutRoutes.Progression, typeof(Views.WorkoutProgressionPage));
        Routing.RegisterRoute(Services.Workouts.WorkoutRoutes.ProgressionSession, typeof(Views.WorkoutProgressionSessionPage));
        Routing.RegisterRoute(Services.Workouts.WorkoutRoutes.SetWorkout, typeof(Views.WorkoutSetWorkoutPage));
        Routing.RegisterRoute(Services.Workouts.WorkoutRoutes.SetWorkoutSession, typeof(Views.WorkoutSetSessionPage));
    }
}
