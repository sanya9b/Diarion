using System;
using Diarion.Models;

namespace Diarion.Services;

/// <summary>What the day screen may say about the next period.</summary>
public enum CycleOutlookKind
{
    /// <summary>Nothing worth a line: no forecast, a period under way, or the next one over a week off.</summary>
    None,

    /// <summary>Expected in <see cref="CycleOutlook.Days"/> days, two to <see cref="CycleOutlookCalculator.HorizonDays"/>.</summary>
    InDays,

    Tomorrow,

    Today,

    /// <summary>
    /// The expected day went by <see cref="CycleOutlook.Days"/> days ago with no period recorded since;
    /// said for <see cref="CycleOutlookCalculator.MaxLateDays"/> days and no longer.
    /// </summary>
    Late
}

/// <summary>The next period as today sees it: which of the few things there is to say, and the number in it.</summary>
public readonly record struct CycleOutlook(CycleOutlookKind Kind, int Days)
{
    public static readonly CycleOutlook None = new(CycleOutlookKind.None, 0);
}

/// <summary>
/// Turns the forecast into the one line the health block shows on today's screen (spec 24, A1). It
/// speaks only from a week before the expected day until a period is recorded, or until the period is
/// two weeks late: the block lost its "period today" toggle because that mattered five days a month
/// and took room on all thirty, and a line that stood there all month would be the same mistake in
/// words. On pause there is no predicted day, so there is no line.
///
/// Pure: "today" is passed in, and the forecast must be the one described for that same day.
/// </summary>
public static class CycleOutlookCalculator
{
    /// <summary>How many days ahead the line starts to appear.</summary>
    public const int HorizonDays = 7;

    /// <summary>
    /// How many days the line goes on saying the period is late (spec 24, A2). Past two weeks it is no
    /// longer a late period but a gap in the records or a time without periods, and a number that grows
    /// on the home screen every day is the nagging this line must not become. The cycle page still
    /// gives the count, and the pause is there for the months without periods.
    /// </summary>
    public const int MaxLateDays = 14;

    public static CycleOutlook For(CycleForecast? forecastForToday, DateTime today)
    {
        if (forecastForToday is not { IsAvailable: true, PredictedNextStart: DateTime predicted }) return CycleOutlook.None;

        // A day already recorded as a period day needs no forecast; the cycle day beside it says the rest.
        if (forecastForToday.IsPeriodDay) return CycleOutlook.None;

        var daysUntil = (predicted.Date - today.Date).Days;

        return daysUntil switch
        {
            > HorizonDays => CycleOutlook.None,
            > 1 => new CycleOutlook(CycleOutlookKind.InDays, daysUntil),
            1 => new CycleOutlook(CycleOutlookKind.Tomorrow, 1),
            0 => new CycleOutlook(CycleOutlookKind.Today, 0),
            >= -MaxLateDays => new CycleOutlook(CycleOutlookKind.Late, -daysUntil),
            _ => CycleOutlook.None
        };
    }
}
