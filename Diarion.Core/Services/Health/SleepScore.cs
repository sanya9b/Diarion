using System;
using System.Collections.Generic;
using System.Linq;

namespace Diarion.Services.Health;

/// <summary>
/// A measured night out of a hundred, and the stars that gives (spec 23, D19; the owner's word,
/// 2026-12-10 and 2026-12-11: the quality of sleep set from the system's score, a star for every
/// twenty points and one more when over eleven are left).
/// <para>
/// Apple shows such a score in its own Sleep app and hands it to no other app: HealthKit has no
/// type for it. So this is the app's own count, of the three parts Apple names, with the weights
/// Apple names: duration 50, bedtime consistency 30, interruptions 20 (support.apple.com/108906).
/// How Apple counts inside each part is not published. How it is counted here is written at each
/// number below, and is this app's choice: the score will not always be the watch's.
/// </para>
/// <para>
/// Everything comes from what is kept already: the hours asleep and the two ends of the night.
/// Nothing more is read from Health for it, and the score itself is not kept.
/// </para>
/// </summary>
public static class SleepScore
{
    public const int DurationPoints = 50;
    public const int BedtimePoints = 30;
    public const int InterruptionPoints = 20;

    /// <summary>Hours asleep that earn all of the duration part: the goal Apple's Sleep starts a person with.</summary>
    public const double FullHours = 8;

    /// <summary>Hours asleep that earn none of it; between the two the points rise evenly.</summary>
    public const double NoHours = 4;

    /// <summary>How many days back "when a person usually falls asleep" looks: Apple's thirteen nights.</summary>
    public const int BedtimeNights = 13;

    /// <summary>Fewer earlier nights than this say nothing of "usually".</summary>
    public const int FewestBedtimeNights = 3;

    /// <summary>Falling asleep within this many minutes of the usual time earns all of the bedtime part.</summary>
    public const double FullBedtimeMinutes = 15;

    /// <summary>This many minutes off, or more, earns none of it.</summary>
    public const double NoBedtimeMinutes = 120;

    /// <summary>Up to this many minutes awake between falling asleep and getting up cost nothing: a night has them.</summary>
    public const double FullAwakeMinutes = 20;

    /// <summary>This many, or more, earn none of the interruptions part.</summary>
    public const double NoAwakeMinutes = 90;

    public const int PointsPerStar = 20;

    /// <summary>More points than this left over after the whole stars count as one more star.</summary>
    public const int RemainderForStar = 11;

    public const int MostStars = 5;

    /// <summary>
    /// The score of a night; null for a night kept without its two times, whose length alone says
    /// nothing of its bedtime or of the minutes awake in it.
    /// </summary>
    /// <param name="hours">Hours asleep.</param>
    /// <param name="start">When the night began, by the clock.</param>
    /// <param name="end">When it ended.</param>
    /// <param name="earlierBedtimes">When the nights of the thirteen days before began, in any order.</param>
    public static int? Of(double hours, TimeSpan? start, TimeSpan? end, IReadOnlyCollection<TimeSpan> earlierBedtimes)
    {
        ArgumentNullException.ThrowIfNull(earlierBedtimes);

        if (hours <= 0 || double.IsNaN(hours) || start is not { } from || end is not { } to)
        {
            return null;
        }

        var duration = DurationPoints * Share(hours, NoHours, FullHours);

        // What the night holds besides sleep. A nap counted into the hours can make them longer
        // than the night: that is no time awake, not less than none.
        var awake = Math.Max(0, ShownNight.Between(from, to).TotalMinutes - hours * 60);
        var interruptions = InterruptionPoints * (1 - Share(awake, FullAwakeMinutes, NoAwakeMinutes));

        double total;
        if (earlierBedtimes.Count >= FewestBedtimeNights)
        {
            var off = MinutesApart(FromNoon(from), Usual(earlierBedtimes));
            var bedtime = BedtimePoints * (1 - Share(off, FullBedtimeMinutes, NoBedtimeMinutes));
            total = duration + bedtime + interruptions;
        }
        else
        {
            // No "usually" yet: the two parts that can be counted stand for the whole hundred.
            total = (duration + interruptions) * 100 / (DurationPoints + InterruptionPoints);
        }

        return (int)Math.Round(Math.Clamp(total, 0, 100), MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// The stars of a score, by the owner's rule: one for every twenty points, and one more when
    /// more than eleven are left over. Never none: a night that was measured has a rating, and no
    /// stars would read as a night nobody rated.
    /// </summary>
    public static int Stars(int score)
    {
        var points = Math.Clamp(score, 0, 100);
        var stars = points / PointsPerStar + (points % PointsPerStar > RemainderForStar ? 1 : 0);
        return Math.Clamp(stars, 1, MostStars);
    }

    /// <summary>How far along the way from one number to the other a value is, from nought to one.</summary>
    private static double Share(double value, double from, double to) =>
        Math.Clamp((value - from) / (to - from), 0, 1);

    /// <summary>
    /// A time of day as minutes from noon. Bedtimes lie around midnight, half of them before it and
    /// half after: counted from noon they are neighbours, as they are on a clock.
    /// </summary>
    private static double FromNoon(TimeSpan time)
    {
        var minutes = (time.TotalMinutes - 12 * 60) % (24 * 60);
        return minutes < 0 ? minutes + 24 * 60 : minutes;
    }

    /// <summary>The middle one of the earlier bedtimes: one very late night does not move it.</summary>
    private static double Usual(IReadOnlyCollection<TimeSpan> bedtimes)
    {
        var sorted = bedtimes.Select(FromNoon).OrderBy(minutes => minutes).ToList();
        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    private static double MinutesApart(double one, double other)
    {
        var apart = Math.Abs(one - other);
        return Math.Min(apart, 24 * 60 - apart);
    }
}
