using System;
using LiteDB;

namespace Diarion.Models;

/// <summary>
/// What Apple Health measured for one day (spec 23, D2): hours of sleep and steps, and nothing else.
/// No intervals, no stages, no names of the devices that measured them: the correlations need a
/// number per day, and what is not stored cannot leak.
/// <para>
/// These rows travel in the copies a person makes; the recovery copy in iCloud is built without them
/// (<see cref="Diarion.Services.Database.CloudCopyRules"/>).
/// </para>
/// </summary>
public class HealthDay
{
    /// <summary>
    /// The day as the number yyyyMMdd. A number and not a date on purpose: LiteDB keeps a date as a
    /// moment, and a moment read back in another time zone can be another day.
    /// </summary>
    public int Id { get; set; }

    /// <summary>Hours asleep in the night that ended on this day; null when nothing was measured.</summary>
    public double? SleepHours { get; set; }

    /// <summary>Steps of the whole day; null when nothing was measured. Never today's.</summary>
    public int? Steps { get; set; }

    [BsonIgnore]
    public DateTime Date => DayOf(Id);

    /// <summary>A row that says nothing is not kept.</summary>
    [BsonIgnore]
    public bool IsEmpty => SleepHours is null && Steps is null;

    public static int KeyOf(DateTime day) => day.Year * 10000 + day.Month * 100 + day.Day;

    public static DateTime DayOf(int key) => new(key / 10000, key / 100 % 100, key % 100);
}
