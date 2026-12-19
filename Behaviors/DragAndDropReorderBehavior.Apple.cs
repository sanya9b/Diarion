#if IOS || MACCATALYST
using System;
using CoreGraphics;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using UIKit;

namespace Diarion.Behaviors;

/// <summary>
/// The Apple half of the reorder: what UIKit carries under the finger, and the mark it puts on it.
/// </summary>
public partial class DragAndDropReorderBehavior
{
    /// <summary>
    /// Gives the drag a picture of the tile, taken now, while the tile is whole.
    /// </summary>
    /// <remarks>
    /// Left alone, UIKit keeps carrying the lifted view itself, live, on a backing of its own: the tile
    /// could never leave its place without the carried one going blank, and its transparent margin and
    /// corners travelled as a white rectangle. A picture is free of the view, and it travels with a
    /// clear backing cut to the tile's own rounded shape. MAUI offers no say over the moment before, while
    /// the finger still rests: there the tile is shown live on the system's backing.
    /// </remarks>
    partial void CarryTheTile(DragStartingEventArgs e, View tile)
    {
        if (e.PlatformArgs is null || tile.Handler?.PlatformView is not UIView platformTile)
        {
            return;
        }

        var size = platformTile.Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0)
        {
            return;
        }

        using var renderer = new UIGraphicsImageRenderer(size);
        var picture = renderer.CreateImage(context => platformTile.Layer.RenderInContext(context.CGContext));
        var radius = tile is Border { StrokeShape: RoundRectangle shape } ? shape.CornerRadius.TopLeft : 0;

        e.PlatformArgs.SetPreviewProvider(() =>
        {
            var carried = new UIImageView(picture) { Frame = new CGRect(CGPoint.Empty, size) };
            var parameters = new UIDragPreviewParameters
            {
                BackgroundColor = UIColor.Clear,
                VisiblePath = UIBezierPath.FromRoundedRect(carried.Bounds, (nfloat)radius),
            };

            return new UIDragPreview(carried, parameters);
        });
    }

    /// <summary>
    /// A tile over another tile moves there. MAUI's default answer is "copy", which UIKit marks with a
    /// green plus on the carried picture.
    /// </summary>
    partial void ProposeMove(DragEventArgs e) =>
        e.PlatformArgs?.SetDropProposal(new UIDropProposal(UIDropOperation.Move));
}
#endif
