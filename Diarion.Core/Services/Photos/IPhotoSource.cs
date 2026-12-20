using System.Collections.Generic;
using System.Threading.Tasks;
using Diarion.Models;

namespace Diarion.Services.Photos;

/// <summary>
/// What the person chose, made ready to be kept; how many of the chosen could not be read; and how
/// many were chosen beyond the limit and left out without being read at all.
/// </summary>
public sealed record PhotoPickResult(IReadOnlyList<PreparedPhoto> Photos, int Failed, int LeftOut = 0)
{
    public static PhotoPickResult Nothing { get; } = new(new List<PreparedPhoto>(), 0);

    /// <summary>
    /// True when the camera was asked for and the person has refused it to the app: there is
    /// nothing to try again here, the way back is the phone's own settings.
    /// </summary>
    public bool CameraRefused { get; init; }
}

/// <summary>
/// Where pictures come from (spec 24, steps E and F): the system's own window for choosing photos,
/// which hands over only what was chosen, so the app asks for no access to the gallery; and the
/// camera, for a picture taken on the spot.
/// </summary>
public interface IPhotoSource
{
    /// <summary>
    /// True where a picture can be taken on the spot (a phone with a camera). Where it is false
    /// nobody is asked "camera or gallery": the gallery is all there is.
    /// </summary>
    bool HasCamera { get; }

    /// <summary>
    /// Lets the person choose up to <paramref name="limit"/> pictures and returns them scaled down
    /// (<see cref="PhotoRules.MaxSide"/>), turned the right way up, as JPEG, each with its small copy.
    /// Nothing when the person backed out. Some system windows do not hold the limit: the caller
    /// takes no more than it has room for.
    /// </summary>
    Task<PhotoPickResult> PickAsync(int limit);

    /// <summary>
    /// Opens the camera for one picture and returns it as <see cref="PickAsync"/> returns a chosen
    /// one. Nothing when the person backed out. On a device with no camera the person chooses one
    /// picture instead.
    /// </summary>
    Task<PhotoPickResult> TakeAsync();
}
