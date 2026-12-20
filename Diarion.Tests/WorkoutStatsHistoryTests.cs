using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Workouts;
using Diarion.ViewModels.Statistics;
using Diarion.ViewModels.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The marks and the history on the workouts tab of the statistics (spec 22; the owner's word of
/// 2026-12-09: the history leaves the module's own screen for this tab). The diary behind it is
/// real and in memory, so what is listed is what the service worked out.
/// </summary>
public class WorkoutStatsHistoryTests : IDisposable
{
    // A Monday.
    private static readonly DateTime Now = new(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc);

    private readonly CultureInfo? _previousCulture = AppResources.Culture;
    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly WorkoutService _workouts;

    public WorkoutStatsHistoryTests()
    {
        AppResources.Culture = new CultureInfo("uk");
        _workouts = new WorkoutService(_db, WorkoutCatalog.LoadEmbedded(), new ProfileService(_db));
    }

    public void Dispose()
    {
        AppResources.Culture = _previousCulture;
        _db.Dispose();
    }

    private static StatsRange Last(int days) => new(Now.Date.AddDays(-(days - 1)), Now.Date);

    private async Task<WorkoutStatsViewModel> Loaded(int days = 30)
    {
        var tab = new WorkoutStatsViewModel(_workouts, _clock, new WorkoutLoadService(_db));
        await tab.LoadDataAsync(Last(days));
        return tab;
    }

    /// <summary>A classic circuit begun <paramref name="daysAgo"/> days before now.</summary>
    private Task<WorkoutSessionRecord> Session(int daysAgo, WorkoutOutcome outcome = WorkoutOutcome.Completed, int done = 12)
    {
        var start = new DateTimeOffset(Now.AddDays(-daysAgo).AddMinutes(-10));
        return _workouts.RecordSessionAsync(new WorkoutSessionResult
        {
            WorkoutId = "classic-circuit",
            Level = WorkoutLevel.Beginner,
            StartedAt = start,
            EndedAt = start.AddSeconds(470),
            Completed = outcome != WorkoutOutcome.Aborted,
            EndedEarly = outcome != WorkoutOutcome.Completed,
            PlannedSeconds = 470,
            ActiveSeconds = done * 470 / 12,
            ExercisesDone = done,
            ExercisesPlanned = 12
        });
    }

    // ---- The marks ----------------------------------------------------------------------

    [Fact]
    public async Task TheMarks_AreListed_TheEarnedOnesTicked_TheOthersWithHowFarTheyAre()
    {
        await Session(daysAgo: 1);
        await Session(daysAgo: 0);
        await Session(daysAgo: 3, WorkoutOutcome.Aborted, done: 4);

        var tab = await Loaded();

        tab.HasMarks.Should().BeTrue();
        tab.Marks.Select(m => m.Name).Should().Equal(
            "Перше тренування", "10 тренувань", "50 тренувань", "100 тренувань",
            "Серія 7 днів", "Серія 30 днів", "Пройдений план", "Власне тренування");
        tab.Marks.Where(m => m.IsEarned).Select(m => m.Kind).Should().Equal(WorkoutAchievementKind.FirstWorkout);
        tab.Marks.Select(m => m.Progress).Should().Equal(
            "", "2 з 10", "2 з 50", "2 з 100", "2 з 7", "2 з 30", "", "");
        tab.MarksText.Should().Be("1 з 8");
    }

    [Fact]
    public async Task BeforeTheFirstWorkout_TheMarksAreNotShown()
    {
        await Session(0, WorkoutOutcome.Aborted, done: 1);

        var tab = await Loaded();

        tab.HasMarks.Should().BeFalse("a row of eight empty rings says nothing");
        tab.Marks.Should().HaveCount(8).And.OnlyContain(m => !m.IsEarned);
        tab.MarksText.Should().Be("0 з 8");
    }

    [Fact]
    public async Task TheMarks_AreOfAllTime_WhateverTheWindow()
    {
        await Session(daysAgo: 40);

        var tab = await Loaded(days: 7);

        tab.IsEmpty.Should().BeTrue("the window holds no workout");
        tab.HasHistory.Should().BeFalse();
        tab.HasMarks.Should().BeTrue();
        tab.Marks.Where(m => m.IsEarned).Select(m => m.Kind).Should().Equal(WorkoutAchievementKind.FirstWorkout);
    }

    // ---- The history --------------------------------------------------------------------

    [Fact]
    public async Task TheHistory_IsTheSessionsOfTheWindow_ByMonth_TheLatestFirst_WithWhatEachMonthCameTo()
    {
        await Session(40);                                                  // 28 October: before the window
        await Session(12);                                                  // 25 November
        await Session(10);                                                  // 27 November
        await Session(0);                                                   // 7 December
        await Session(1, WorkoutOutcome.Aborted, done: 2);                  // 6 December, does not count

        var tab = await Loaded(days: 30);

        tab.HasHistory.Should().BeTrue();
        tab.HasMoreHistory.Should().BeFalse();
        tab.History.Select(m => m.Title).Should().Equal("Грудень 2026", "Листопад 2026");
        tab.History[0].Rows.Select(r => r.DateText).Should().Equal("7 грудня", "6 грудня");
        tab.History[0].Summary.Should().Be("1 · 8 хв", "the one broken off is listed and not counted");
        tab.History[1].Rows.Select(r => r.DateText).Should().Equal("27 листопада", "25 листопада");
        tab.History[1].Summary.Should().Be("2 · 16 хв");
    }

    [Fact]
    public async Task ASession_SaysWhatItWas_AndHowItEnded()
    {
        await Session(2, WorkoutOutcome.Aborted, done: 2);
        var early = await Session(1, WorkoutOutcome.EndedEarly, done: 8);
        var rated = await Session(0, WorkoutOutcome.EndedEarly, done: 9);
        await _workouts.SetRatingAsync(rated.Id, WorkoutRating.Hard);

        var tab = await Loaded();

        var rows = tab.History.SelectMany(month => month.Rows).ToList();
        rows[0].Name.Should().Be("Класичне коло");
        rows[0].Rating.Should().Be(WorkoutRating.Hard);
        rows.Select(r => r.Note).Should().Equal("Важко", "Завершено достроково", "Перервано");
        rows[1].Id.Should().Be(early.Id);
        rows[2].Detail.Should().Be("1:18 · 2 з 12");
        rows.Select(r => r.Counts).Should().Equal(true, true, false);
    }

    [Fact]
    public async Task ASessionDoneWithWeights_ListsItsExercises_EachWithTheWeightsOfItsSets()
    {
        var start = Now.AddMinutes(-30);
        var session = new WorkoutSessionRecord
        {
            Date = start.Date,
            StartedAt = start,
            EndedAt = start.AddMinutes(23),
            WorkoutId = SetWorkouts.BarbellFullBody,
            PlannedSeconds = 1380,
            ActiveSeconds = 1380,
            ExercisesPlanned = 15,
            ExercisesDone = 15,
            Outcome = WorkoutOutcome.Completed
        };
        await _workouts.SaveSessionAsync(session);
        await new WorkoutLoadService(_db).SaveAsync(new WorkoutLoadRecord
        {
            Id = session.Id,
            Date = session.Date,
            StartedAt = session.StartedAt,
            WorkoutId = session.WorkoutId,
            Sets =
            [
                new WorkoutLoadSet { ExerciseId = "barbell-squat", Number = 1, Amount = 10, WeightKg = 40 },
                new WorkoutLoadSet { ExerciseId = "barbell-squat", Number = 2, Amount = 10, WeightKg = 40 },
                new WorkoutLoadSet { ExerciseId = "barbell-squat", Number = 3, Amount = 10, WeightKg = 42.5 },
                new WorkoutLoadSet { ExerciseId = "barbell-row", Number = 1, Amount = 10, WeightKg = 30 }
            ]
        });
        await Session(daysAgo: 1);

        var tab = await Loaded();

        var rows = tab.History.SelectMany(month => month.Rows).ToList();
        rows[0].Name.Should().Be("Штанга: усе тіло");
        rows[0].HasLoads.Should().BeTrue();
        rows[0].Loads.Should().Equal(
            new WorkoutHistoryLoad("Присідання зі штангою", "40 · 40 · 42,5 кг"),
            new WorkoutHistoryLoad("Тяга штанги в нахилі", "30 кг"));
        rows[1].HasLoads.Should().BeFalse("a circuit is done with no weight in the hands");
        rows[1].Loads.Should().BeEmpty();
    }

    [Fact]
    public async Task AMonthWithNothingThatCounts_SaysNothingAboutItsTotal()
    {
        await Session(0, WorkoutOutcome.Aborted, done: 1);

        var tab = await Loaded();

        tab.IsEmpty.Should().BeTrue("a session broken off is no workout");
        tab.History.Should().ContainSingle().Which.Summary.Should().BeEmpty();
    }

    [Fact]
    public async Task WithNothingInTheWindow_ThereIsNoHistory()
    {
        var tab = await Loaded();

        tab.HasHistory.Should().BeFalse();
        tab.History.Should().BeEmpty();
        tab.HasMoreHistory.Should().BeFalse();
    }

    [Fact]
    public async Task ALongHistory_ListsItsLatestMonthsWhole_AndTheRestWhenAsked()
    {
        for (var day = 0; day <= 6; day++) await Session(day);              // 1-7 December: 7
        for (var day = 7; day <= 21; day++) await Session(day);             // 16-30 November: 15
        for (var day = 40; day <= 44; day++) await Session(day);            // 24-28 October: 5

        var tab = await Loaded(days: 60);

        tab.History.Select(m => m.Title).Should().Equal("Грудень 2026", "Листопад 2026");
        tab.History.Sum(m => m.Rows.Count).Should().Be(22, "November is listed whole: a month cut short would not add up to its own total");
        tab.History[1].Summary.Should().Be("15 · 118 хв");
        tab.HasMoreHistory.Should().BeTrue();
        tab.MoreHistoryText.Should().Be("Показати всі (27)");

        tab.ShowAllHistoryCommand.Execute(null);

        tab.History.Select(m => m.Title).Should().Equal("Грудень 2026", "Листопад 2026", "Жовтень 2026");
        tab.History.Sum(m => m.Rows.Count).Should().Be(27);
        tab.HasMoreHistory.Should().BeFalse();
    }

    [Fact]
    public async Task AnotherWindow_BeginsWithItsLatestMonthsAgain()
    {
        for (var day = 0; day <= 21; day++) await Session(day);
        for (var day = 40; day <= 44; day++) await Session(day);
        var tab = await Loaded(days: 60);
        tab.ShowAllHistoryCommand.Execute(null);

        await tab.LoadDataAsync(Last(60));

        tab.HasMoreHistory.Should().BeTrue("what was asked of one window is not asked of the next");
        tab.History.Should().HaveCount(2);
    }
}
