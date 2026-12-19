using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.ViewModels.Statistics;
using FluentAssertions;
using Moq;
using Xunit;
using static Diarion.Tests.WorkoutSessionDoubles;

namespace Diarion.Tests;

/// <summary>
/// Training as two factors of the correlation engine (spec 22, D9): whether the day had a workout,
/// and how long it was on the days that had one.
/// </summary>
public class WorkoutCorrelationTests
{
    private const int Days = 24;

    /// <summary>Six sad days, six anxious, six calm, six happy: the mood climbs with the index.</summary>
    private static Emotion Tier(int i) => i switch
    {
        < 6 => Emotion.Sad,
        < 12 => Emotion.Anxious,
        < 18 => Emotion.Calm,
        _ => Emotion.Happy
    };

    /// <summary>Day index 0 is the oldest.</summary>
    private static DateTime DateFor(int i) => DateTime.Today.AddDays(-(Days - 1 - i));

    private static StatsRange Window => StatsRange.LastDays(Days);

    private static CorrelationService Build(params WorkoutSessionRecord[] sessions)
    {
        var entries = Enumerable.Range(0, Days)
            .Select(i => new DiaryEntryStatsDto { Date = DateFor(i), Emotion = Tier(i) })
            .ToList();

        var diary = new Mock<IDiaryService>();
        diary.Setup(s => s.GetDiaryEntriesForStatsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>()))
             .ReturnsAsync(entries);

        var cycle = new Mock<ICycleLogService>();
        cycle.Setup(s => s.GetLogsAsync()).ReturnsAsync(new List<CycleLog>());

        var profile = new Mock<IProfileService>();
        profile.Setup(s => s.GetUserProfileAsync()).ReturnsAsync(new UserProfile());

        var todos = new Mock<ITodoService>();
        todos.Setup(s => s.GetTodosForStatsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>()))
             .ReturnsAsync(new List<TodoStatsDto>());

        var finance = new Mock<IFinanceService>();
        finance.Setup(s => s.GetFinanceTransactionsForStatsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>()))
               .ReturnsAsync(new List<FinanceTransaction>());

        return new CorrelationService(
            diary.Object, cycle.Object, profile.Object, todos.Object, finance.Object, Service(sessions));
    }

    private static MoodCorrelation? Find(IEnumerable<MoodCorrelation> found, string key) =>
        found.SingleOrDefault(c => c.FactorKey == key);

    [Fact]
    public async Task APersonWhoNeverTrained_HasNoWorkoutFactorTested()
    {
        var found = await Build().GetMoodCorrelationsAsync(Window);

        found.Should().NotContain(c => c.FactorKey == CorrelationService.Factors.WorkoutDone);
        found.Should().NotContain(c => c.FactorKey == CorrelationService.Factors.WorkoutMinutes);
    }

    [Fact]
    public async Task WorkoutDays_AreSetAgainstDaysOff_OverEveryDaySinceTheFirstWorkout()
    {
        // The first workout was long before the window, so every day of the window is a yes or a no.
        // Training falls on the calm and happy half.
        var sessions = new List<WorkoutSessionRecord> { Done(DateFor(0).AddDays(-30)) };
        sessions.AddRange(Enumerable.Range(12, 12).Select(i => Done(DateFor(i))));

        var found = await Build(sessions.ToArray()).GetMoodCorrelationsAsync(Window);

        var done = Find(found, CorrelationService.Factors.WorkoutDone);
        done.Should().NotBeNull();
        done!.SampleSize.Should().Be(Days);
        done.Coefficient.Should().BeGreaterThan(0.7);
    }

    [Fact]
    public async Task DaysBeforeTheFirstWorkoutEver_AreNotDaysOff()
    {
        // The module came into use on day 8: the eight days before it say nothing about training.
        var sessions = Enumerable.Range(8, 16).Where(i => i % 2 == 0).Select(i => Done(DateFor(i))).ToArray();

        var found = await Build(sessions).GetMoodCorrelationsAsync(Window);

        Find(found, CorrelationService.Factors.WorkoutDone)!.SampleSize.Should().Be(16);
    }

    [Fact]
    public async Task ASessionBrokenOff_IsNotAWorkout()
    {
        var sessions = Enumerable.Range(0, Days).Select(i => BrokenOff(DateFor(i))).ToArray();

        var found = await Build(sessions).GetMoodCorrelationsAsync(Window);

        found.Should().NotContain(c => c.FactorKey == CorrelationService.Factors.WorkoutDone);
        found.Should().NotContain(c => c.FactorKey == CorrelationService.Factors.WorkoutMinutes);
    }

    [Fact]
    public async Task TheLength_IsAskedOnlyOfTheDaysThatHadAWorkout()
    {
        // Sixteen training days out of twenty-four, each a little longer than the one before; the
        // eight days off are not sixteen-plus-eight "workouts", eight of them of no length.
        var sessions = Enumerable.Range(0, Days)
            .Where(i => i % 3 != 0)
            .Select(i => Done(DateFor(i), 200 + i * 20))
            .ToArray();

        var found = await Build(sessions).GetMoodCorrelationsAsync(Window);

        var minutes = Find(found, CorrelationService.Factors.WorkoutMinutes);
        minutes.Should().NotBeNull();
        minutes!.SampleSize.Should().Be(16);
        minutes.Coefficient.Should().BeGreaterThan(0.7, "longer workouts fall on the better days here");
    }

    [Fact]
    public async Task TwoSessionsOnOneDay_AreOneDayOfTraining_WithTheirMinutesAdded()
    {
        // Every day has the same eight minutes, except the happy ones, which have two sessions: the
        // length then rises with the mood, which it could not if the second session were dropped.
        var sessions = new List<WorkoutSessionRecord>();
        for (var i = 0; i < Days; i++)
        {
            sessions.Add(Done(DateFor(i)));
            if (i >= 18) sessions.Add(Done(DateFor(i)));
        }

        var found = await Build(sessions.ToArray()).GetMoodCorrelationsAsync(Window);

        var minutes = Find(found, CorrelationService.Factors.WorkoutMinutes);
        minutes!.SampleSize.Should().Be(Days);
        minutes.Coefficient.Should().BeGreaterThan(0.5);
    }

    [Fact]
    public async Task AWindowWithoutAWorkout_TestsNothingAboutTraining_WhateverCameBefore()
    {
        var sessions = Enumerable.Range(1, 20).Select(i => Done(DateFor(0).AddDays(-i))).ToArray();

        var found = await Build(sessions).GetMoodCorrelationsAsync(Window);

        found.Should().NotContain(c => c.FactorKey == CorrelationService.Factors.WorkoutDone);
        found.Should().NotContain(c => c.FactorKey == CorrelationService.Factors.WorkoutMinutes);
    }

    [Fact]
    public async Task TheEnergyPass_TestsTheSameTwoFactors()
    {
        var sessions = new List<WorkoutSessionRecord> { Done(DateFor(0).AddDays(-30)) };
        sessions.AddRange(Enumerable.Range(0, Days).Where(i => i % 3 != 0).Select(i => Done(DateFor(i), 200 + i * 20)));

        var found = await Build(sessions.ToArray()).GetEnergyCorrelationsAsync(Window);

        Find(found, CorrelationService.Factors.WorkoutDone).Should().NotBeNull();
        Find(found, CorrelationService.Factors.WorkoutMinutes).Should().NotBeNull();
    }

    [Fact]
    public async Task YesterdaysWorkout_CanBeSetAgainstTodaysMood()
    {
        var sessions = new List<WorkoutSessionRecord> { Done(DateFor(0).AddDays(-30)) };
        sessions.AddRange(Enumerable.Range(11, 12).Select(i => Done(DateFor(i))));

        var found = await Build(sessions.ToArray()).GetMoodCorrelationsAsync(Window, lagDays: 1);

        // A workout on day 11..22 stands beside the mood of day 12..23, the better half.
        var done = Find(found, CorrelationService.Factors.WorkoutDone);
        done.Should().NotBeNull();
        done!.LagDays.Should().Be(1);
        done.Coefficient.Should().BeGreaterThan(0.7);
    }

    [Fact]
    public void BothFactors_HaveANameAPersonCanRead()
    {
        FactorNames.Display(CorrelationService.Factors.WorkoutDone).Should().Be(AppResources.FactorWorkoutDone);
        FactorNames.Display(CorrelationService.Factors.WorkoutMinutes).Should().Be(AppResources.FactorWorkoutMinutes);
        AppResources.FactorWorkoutDone.Should().NotBeNullOrWhiteSpace();
        AppResources.FactorWorkoutMinutes.Should().NotBeNullOrWhiteSpace();
        AppResources.FactorWorkoutMinutes.Should().NotBe(AppResources.FactorWorkoutDone);
    }
}
