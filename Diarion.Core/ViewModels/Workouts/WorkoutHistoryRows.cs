using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services.Workouts;

namespace Diarion.ViewModels.Workouts;

/// <summary>A past session in the history.</summary>
public sealed record WorkoutHistoryRow
{
    public required Guid Id { get; init; }

    public required string Name { get; init; }

    /// <summary>The day, as "7 December".</summary>
    public required string DateText { get; init; }

    /// <summary>"8:00 · 12 of 12": the time spent and the exercises done.</summary>
    public required string Detail { get; init; }

    /// <summary>How it felt, or how it ended when it did not run to its end; empty when there is neither.</summary>
    public required string Note { get; init; }

    public bool HasNote => Note.Length > 0;

    /// <summary>How it felt, for the mark beside the words; <see cref="WorkoutRating.None"/> for a session nobody rated.</summary>
    public WorkoutRating Rating { get; init; }

    /// <summary>False for a session that keeps no streak: one broken off, or skipped through.</summary>
    public bool Counts { get; init; }
}

/// <summary>The sessions of one calendar month, the latest first.</summary>
public sealed record WorkoutHistoryMonth
{
    /// <summary>"December 2026".</summary>
    public required string Title { get; init; }

    /// <summary>How many of the month's sessions count, and the minutes they took: "3 · 24 min".</summary>
    public required string Summary { get; init; }

    public required IReadOnlyList<WorkoutHistoryRow> Rows { get; init; }
}

/// <summary>A day of the week in hand on the module's screen: was there a workout.</summary>
public sealed record WorkoutWeekDay
{
    /// <summary>The shortest name of the weekday: "Mo".</summary>
    public required string Label { get; init; }

    /// <summary>A session that counts was done that day.</summary>
    public required bool IsDone { get; init; }

    public required bool IsToday { get; init; }

    /// <summary>A day that has not come yet: nothing is missing on it.</summary>
    public required bool IsAhead { get; init; }
}

/// <summary>Lays past sessions out as the module's screen reads them.</summary>
public static class WorkoutHistory
{
    /// <summary>Every session, by calendar month, the latest month and the latest session first.</summary>
    public static IReadOnlyList<WorkoutHistoryMonth> Months(IEnumerable<WorkoutSessionRecord> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        var culture = AppResources.Culture ?? CultureInfo.CurrentCulture;
        return sessions
            .OrderByDescending(session => session.StartedAt)
            .GroupBy(session => new DateTime(session.Date.Year, session.Date.Month, 1))
            .Select(month => new WorkoutHistoryMonth
            {
                Title = MonthTitle(month.Key, culture),
                Summary = Summary(month.Where(session => session.Counts).ToList(), culture),
                Rows = month.Select(Row).ToList()
            })
            .ToList();
    }

    /// <summary>
    /// The seven days of the week <paramref name="today"/> stands in, from the first day of the
    /// week in the app's language, each with whether a session that counts was done on it.
    /// </summary>
    public static IReadOnlyList<WorkoutWeekDay> Week(IEnumerable<WorkoutSessionRecord> sessions, DateTime today)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        var culture = AppResources.Culture ?? CultureInfo.CurrentCulture;
        var day = today.Date;
        var first = day.AddDays(-(((int)day.DayOfWeek - (int)culture.DateTimeFormat.FirstDayOfWeek + 7) % 7));
        var done = sessions.Where(session => session.Counts).Select(session => session.Date).ToHashSet();

        return Enumerable.Range(0, 7)
            .Select(offset => first.AddDays(offset))
            .Select(date => new WorkoutWeekDay
            {
                Label = culture.DateTimeFormat.GetShortestDayName(date.DayOfWeek),
                IsDone = done.Contains(date),
                IsToday = date == day,
                IsAhead = date > day
            })
            .ToList();
    }

    public static WorkoutHistoryRow Row(WorkoutSessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);

        return new WorkoutHistoryRow
        {
            Id = session.Id,
            Name = WorkoutText.SessionName(session),
            DateText = session.Date.ToString("d MMMM", AppResources.Culture ?? CultureInfo.CurrentCulture),
            Detail = WorkoutText.Clock(session.ActiveSeconds) + " · " + string.Format(
                CultureInfo.CurrentCulture, AppResources.WorkoutExercisesDoneFormat, session.ExercisesDone, session.ExercisesPlanned),
            Note = session.Outcome switch
            {
                WorkoutOutcome.Aborted => AppResources.WorkoutOutcomeAborted,
                WorkoutOutcome.EndedEarly when session.Rating == WorkoutRating.None => AppResources.WorkoutOutcomeEndedEarly,
                _ => WorkoutText.RatingName(session.Rating)
            },
            Rating = session.Rating,
            Counts = session.Counts
        };
    }

    /// <summary>"December 2026", with a capital: a month named on its own is a heading.</summary>
    private static string MonthTitle(DateTime month, CultureInfo culture)
    {
        var title = month.ToString("MMMM yyyy", culture);
        return title.Length == 0 ? title : culture.TextInfo.ToUpper(title[0]) + title[1..];
    }

    private static string Summary(List<WorkoutSessionRecord> counted, CultureInfo culture)
    {
        if (counted.Count == 0) return string.Empty;

        var seconds = counted.Sum(session => session.ActiveSeconds);
        var minutes = Math.Max(1, (int)Math.Round(seconds / 60.0, MidpointRounding.AwayFromZero));
        return counted.Count.ToString(culture) + " · " + string.Format(culture, AppResources.WorkoutHistoryMinutesFormat, minutes);
    }
}
