using System.Collections.Generic;
using System.Linq;
using Diarion.Models;
using Diarion.ViewModels;

namespace Diarion.Services;

public class MenuConfigurationService : IMenuConfigurationService
{
    /// <summary>Ids that are conditional, so the filters and the catalogue cannot drift apart.</summary>
    public const string SearchId = "Search";

    public const string WorkoutsId = "Workouts";

    /// <summary>
    /// Body measurements (spec 24, step D). The one tile with a hidden state: it is in the strip only
    /// while <see cref="UserProfile.IsBodyMeasurementsEnabled"/> is on (<see cref="QuickMenuViewModel"/>).
    /// </summary>
    public const string BodyId = "Body";

    /// <summary>The route of the body measurements page.</summary>
    public const string BodyRoute = "BodyMeasurements";

    /// <summary>
    /// Whether the search screen is reachable. Retired on 2026-08-16 together with the generative
    /// model, on the grounds that the notes and reading screens each had a keyword box of their own.
    /// Brought back on 2026-10-14: the diary itself had no keyword box anywhere, so a sentence
    /// written in gratitude or sleep notes three months ago could not be found at all, and that is
    /// the one half of this screen that never depended on a model.
    /// </summary>
    /// <remarks>
    /// The tile is the only way in — no other screen navigates to the route — so this one flag is the
    /// whole switch. With the encoder off the screen is keyword search over the diary and the notes,
    /// and says so on a single line; with it on, the same box also searches by meaning.
    /// </remarks>
    public static bool SearchOffered { get; } = true;

    public List<QuickMenuItem> GetDefaultMenuItems()
    {
        var items = new List<QuickMenuItem>
        {
            new QuickMenuItem
            {
                Id = SearchId,
                // Must be one of Sage/Berry/Amber/Coral: QuickMenuView.xaml resolves the stroke
                // through DataTriggers on exactly those four, and any other key leaves the icon
                // with no stroke at all — drawn, but invisible.
                StrokeColorKey = "Theme_Sage",
                UsesUniformAspect = true,
                // Two semicircular arcs rather than one full circle, matching Wishlist: an arc
                // command that returns to its own start point is degenerate and draws nothing.
                PathData = "M 28,16 A 12,12 0 0 1 28,40 A 12,12 0 0 1 28,16 M 37,37 L 48,48"
            },
            new QuickMenuItem 
            { 
                Id = "Notes", 
                StrokeColorKey = "Theme_Amber", 
                UsesUniformAspect = true,
                PathData = "M 16 10 H 34 V 40 H 16 Z M 20 16 H 30 M 20 22 H 30 M 20 28 H 30"
            },
            new QuickMenuItem 
            { 
                Id = "Reading", 
                StrokeColorKey = "Theme_Sage", 
                UsesUniformAspect = true,
                // An open book with a ribbon in the right page: reading, and the brand's bookmark. It
                // replaced a stack of three books whose spines, page lines and ribbon ran into one lump
                // at 24 px (owner, 2026-10-21: "не гарна і не зрозуміла"). A closed book was passed
                // over: beside Notes' notepad the two silhouettes were the same rectangle.
                PathData = "M 12 6.5 C 10 5 6 4.5 3 5 V 18.5 C 6 18 10 18.5 12 20 C 14 18.5 18 18 21 18.5 V 5 C 18 4.5 14 5 12 6.5 Z M 12 6.5 V 20 M 15.5 5.3 V 11.5 L 17 10.2 L 18.5 11.5 V 4.9"
            },
            new QuickMenuItem 
            { 
                Id = "Moments", 
                StrokeColorKey = "Theme_Berry", 
                PathData = "M 19 14 C 20.49 12.54 22 10.79 22 8.5 A 5.5 5.5 0 0 0 16.5 3 C 14.74 3 13.5 3.5 12 5 C 10.5 3.5 9.26 3 7.5 3 A 5.5 5.5 0 0 0 2 8.5 C 2 10.79 3.51 12.54 5 14 L 12 21.35 Z"
            },
            new QuickMenuItem 
            { 
                Id = "Deeds", 
                StrokeColorKey = "Theme_Amber", 
                FillColorKey = "Theme_Amber",
                PathData = "M 19 14 C 20.49 12.54 22 10.79 22 8.5 A 5.5 5.5 0 0 0 16.5 3 C 14.74 3 13.5 3.5 12 5 C 10.5 3.5 9.26 3 7.5 3 A 5.5 5.5 0 0 0 2 8.5 C 2 10.79 3.51 12.54 5 14 L 12 21.35 Z"
            },
            new QuickMenuItem 
            { 
                Id = "Habits", 
                StrokeColorKey = "Theme_Coral", 
                PathData = "M 7.9 20 A 9 9 0 1 0 4 16.1 L 2 22 Z M 9 12 L 11 14 L 15 10"
            },
            new QuickMenuItem 
            { 
                Id = "Wishlist", 
                StrokeColorKey = "Theme_Berry", 
                UsesUniformAspect = true,
                PathData = "M 32,18 A 14,14 0 0 1 32,46 A 14,14 0 0 1 32,18 M 32,26 A 6,6 0 0 1 32,38 A 6,6 0 0 1 32,26 M 32,10 V 15 M 32,49 V 54 M 10,32 H 15 M 49,32 H 54"
            },
            new QuickMenuItem 
            { 
                Id = "Finance", 
                StrokeColorKey = "Theme_Sage", 
                UsesUniformAspect = true,
                PathData = "M 18 26 C 18 21 21 21 22 21 H 42 C 43 21 46 21 46 26 V 42 C 46 47 43 47 42 47 H 22 C 21 47 18 47 18 42 V 26 Z M 18 26 H 46 M 38 31 H 46 V 39 H 38 C 35 39 35 31 38 31 Z M 41.5 33.5 A 1.5 1.5 0 1 1 41.5 36.5 A 1.5 1.5 0 1 1 41.5 33.5 Z"
            },
            new QuickMenuItem
            {
                // Workouts (spec 22). The last tile, by the owner's word (2026-12-07); a strip saved
                // before this tile existed gets it at its end as well.
                Id = WorkoutsId,
                StrokeColorKey = "Theme_Coral",
                UsesUniformAspect = true,
                PathData = Diarion.Resources.Icons.AppIcons.DumbbellPath
            },
            new QuickMenuItem
            {
                // Body measurements (spec 24, step D): a ruler with its marks. After the workouts,
                // and shown only when the module is switched on in the settings.
                Id = BodyId,
                StrokeColorKey = "Theme_Sage",
                UsesUniformAspect = true,
                PathData = "M 3 8 H 21 V 16 H 3 Z M 7 8 V 12 M 11 8 V 11 M 15 8 V 12 M 19 8 V 11"
            }
        };

        // Listed above and filtered here rather than left out of the list, so the tile keeps its
        // place, its colour and its icon for whenever it is offered again.
        return items.Where(item => item.Id != SearchId || SearchOffered).ToList();
    }
}