using System;
using System.Globalization;

namespace Diarion.Models;

/// <summary>
/// What a photo can belong to (spec 24, step E). The photo module is one for the whole app (the
/// owner's word, 2026-12-20: «універсальний модуль для фото»): a new kind of owner is a line here
/// and a limit in <see cref="PhotoRules"/>, with nothing to change in how photos are kept.
/// The numbers are written into the database; a kind is added at the end and never renumbered.
/// </summary>
public enum PhotoOwnerKind
{
    /// <summary>A day of the diary.</summary>
    Day = 0,

    /// <summary>A happy moment.</summary>
    HappyMoment = 1,

    /// <summary>A meal of a day: the breakfast of 20 December (spec 24, step F).</summary>
    Meal = 2,
}

/// <summary>The meals of the day's food block, in the order the block shows them.</summary>
public enum DayMeal
{
    Breakfast,
    SecondBreakfast,
    Lunch,
    Snack,
    Dinner,
}

/// <summary>
/// The thing a photo belongs to: its kind and its key within that kind. As text it is the value kept
/// with every photo and indexed — "day:20261220", "moment:3f2a…".
/// </summary>
public readonly record struct PhotoOwner(PhotoOwnerKind Kind, string Key)
{
    /// <summary>
    /// The day as the number yyyyMMdd, for the reason <see cref="HealthDay"/> gives: a date is kept
    /// as a moment, and a moment read in another time zone can be another day. The photos of a day
    /// belong to the day itself, whether or not anything else was written that day.
    /// </summary>
    public static PhotoOwner Day(DateTime day) => new(PhotoOwnerKind.Day, DayNumber(day));

    /// <summary>The moment's own id: it stays the same however often the moment is saved again.</summary>
    public static PhotoOwner HappyMoment(Guid momentId) => new(PhotoOwnerKind.HappyMoment, momentId.ToString("N"));

    /// <summary>
    /// A meal of a day: the day as in <see cref="Day"/>, then the meal by a name of its own, so
    /// that the list of meals can change without the kept photos changing hands.
    /// </summary>
    public static PhotoOwner Meal(DateTime day, DayMeal meal)
        => new(PhotoOwnerKind.Meal, $"{DayNumber(day)}-{MealName(meal)}");

    /// <summary>How many photos this owner can have.</summary>
    public int Limit => PhotoRules.LimitFor(Kind);

    public override string ToString() => $"{Prefix(Kind)}:{Key}";

    private static string Prefix(PhotoOwnerKind kind) => kind switch
    {
        PhotoOwnerKind.Day => "day",
        PhotoOwnerKind.HappyMoment => "moment",
        PhotoOwnerKind.Meal => "meal",
        _ => ((int)kind).ToString(CultureInfo.InvariantCulture),
    };

    private static string DayNumber(DateTime day)
        => (day.Year * 10000 + day.Month * 100 + day.Day).ToString(CultureInfo.InvariantCulture);

    private static string MealName(DayMeal meal) => meal switch
    {
        DayMeal.Breakfast => "breakfast",
        DayMeal.SecondBreakfast => "second-breakfast",
        DayMeal.Lunch => "lunch",
        DayMeal.Snack => "snack",
        DayMeal.Dinner => "dinner",
        _ => throw new ArgumentOutOfRangeException(nameof(meal), meal, null),
    };
}

/// <summary>
/// A photo as lists show it: whose it is, its place among the owner's photos and a small picture.
/// The picture itself is in <see cref="PhotoFile"/>, a document of its own, so that reading a day
/// never reads megabytes.
/// </summary>
public class Photo
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary><see cref="PhotoOwner.ToString"/> of the owner.</summary>
    public string Owner { get; set; } = string.Empty;

    /// <summary>The place among the owner's photos: the one added first is first.</summary>
    public int Order { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Of the picture as it is shown (turned upright), in pixels.</summary>
    public int Width { get; set; }

    public int Height { get; set; }

    /// <summary>A JPEG of <see cref="PhotoRules.ThumbnailSide"/> at most on its longer side.</summary>
    public byte[] Thumbnail { get; set; } = Array.Empty<byte>();
}

/// <summary>The picture of a <see cref="Photo"/>: a JPEG, read only when the photo is opened.</summary>
public class PhotoFile
{
    /// <summary>The id of its <see cref="Photo"/>.</summary>
    public Guid Id { get; set; }

    public byte[] Bytes { get; set; } = Array.Empty<byte>();
}

/// <summary>A picture made ready to be kept: scaled down, as a JPEG, with its small copy.</summary>
public sealed record PreparedPhoto(byte[] Image, byte[] Thumbnail);

/// <summary>The sizes and the limits of the photo module (spec 24, step E).</summary>
public static class PhotoRules
{
    /// <summary>The longer side of a kept picture, in pixels: enough for a phone's full screen.</summary>
    public const int MaxSide = 1600;

    /// <summary>The longer side of the small picture a list shows.</summary>
    public const int ThumbnailSide = 320;

    /// <summary>JPEG quality of the picture and of its small copy, 0 to 100.</summary>
    public const int ImageQuality = 82, ThumbnailQuality = 75;

    /// <summary>
    /// The most a kept picture and its small copy may weigh. A picture of <see cref="MaxSide"/> is
    /// some 200 to 500 KB; one far heavier was not scaled down, and is not kept as it is: every copy
    /// of the diary carries the photos.
    /// </summary>
    public const int MaxImageBytes = 3 * 1024 * 1024, MaxThumbnailBytes = 200 * 1024;

    public const int MaxPerDay = 5, MaxPerHappyMoment = 1, MaxPerMeal = 1;

    public static int LimitFor(PhotoOwnerKind kind) => kind switch
    {
        PhotoOwnerKind.Day => MaxPerDay,
        PhotoOwnerKind.HappyMoment => MaxPerHappyMoment,
        PhotoOwnerKind.Meal => MaxPerMeal,
        _ => 1,
    };
}
