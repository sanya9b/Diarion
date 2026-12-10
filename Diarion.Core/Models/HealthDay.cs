using System;
using LiteDB;

namespace Diarion.Models;

/// <summary>
/// What Apple Health measured for one day (spec 23, D2 and D17): hours of sleep, when the night
/// began and ended, and steps, and nothing else. No stages, no stretches of the night, no names of
/// the devices that measured them: what is not stored cannot leak.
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

    /// <summary>
    /// When that night's sleep began, in minutes from midnight by the phone's clock of that moment
    /// (the owner's word, 2026-12-10: keep the times as well as the length). The time of day and
    /// not a moment, for the reason the day is a number: read back in another time zone it is still
    /// the time the person went to sleep at. Null in a row an earlier build wrote, until Health is
    /// read again.
    /// </summary>
    public int? SleepStartMinute { get; set; }

    /// <summary>When that night's sleep ended, the same way.</summary>
    public int? SleepEndMinute { get; set; }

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
