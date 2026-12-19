using System.Collections.Generic;
using System.Threading.Tasks;
using Diarion.Models.Workouts;

namespace Diarion.Services.Workouts;

/// <summary>
/// The small pictures of exercises a list shows (spec 22, R11), kept as files between runs.
/// <para>
/// Nothing here is shipped with the app. A picture is drawn on the phone from the figure the person
/// chose, in the colours they chose (D17), and kept so the list does not wait for the figure the
/// next time. What a picture looks like is named by its "look": the figure, its colours, what it
/// stands on and its size, as one text. Pictures of one look are kept; a person who changes a colour
/// gets new ones, and the old ones go.
/// </para>
/// </summary>
public interface IExercisePictureStore
{
    /// <summary>The files of the pictures of this look that are kept, by exercise. An exercise without one is not in the answer.</summary>
    IReadOnlyDictionary<string, string> Find(string look, IEnumerable<string> exerciseIds);

    /// <summary>
    /// Keeps pictures of a look (PNG, by exercise) and answers with their files. Pictures of any
    /// other look are dropped. A picture that could not be written is left out of the answer: the
    /// list then shows that exercise without one, which is all that is lost.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> SaveAsync(string look, IReadOnlyDictionary<string, byte[]> pictures);
}

/// <summary>
/// Everything that makes a picture what it is, as one text: the figure, its four colours, and what
/// the screen draws it on and how large. Another figure or another colour is another look, and the
/// pictures of the old one are no longer shown. Every screen that shows the pictures names the look
/// through here, so that they all mean the same files.
/// </summary>
public static class ExercisePictureLook
{
    public static string Of(ExerciseFigure? figure, string? skin, string? hair, string? shirt, string? shorts, string style) =>
        string.Join('|', figure?.ToString(), skin, hair, shirt, shorts, style);
}
