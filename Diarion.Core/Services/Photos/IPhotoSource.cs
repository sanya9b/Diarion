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
}

/// <summary>
/// Where pictures come from (spec 24, step E). For now the system's own window for choosing photos:
/// it hands over only what was chosen, so the app asks for no access to the gallery. Taking a
/// picture with the camera is the next way in and belongs here as well.
/// </summary>
public interface IPhotoSource
{
    /// <summary>
    /// Lets the person choose up to <paramref name="limit"/> pictures and returns them scaled down
    /// (<see cref="PhotoRules.MaxSide"/>), turned the right way up, as JPEG, each with its small copy.
    /// Nothing when the person backed out. Some system windows do not hold the limit: the caller
    /// takes no more than it has room for.
    /// </summary>
    Task<PhotoPickResult> PickAsync(int limit);
}
