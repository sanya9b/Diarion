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
#if DEBUG || FIGURE_PROTO
        Routing.RegisterRoute(Views.FigurePrototypePage.Route, typeof(Views.FigurePrototypePage));
        // The simulator run in CI has nothing to tap with: this variable opens the harness by itself.
        if (Environment.GetEnvironmentVariable("DIARION_OPEN_FIGURE") == "1")
        {
            Loaded += async (_, _) => await GoToAsync(Views.FigurePrototypePage.Route);
        }
#endif
    }
}
