using System.Linq;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>The marks of spec 22: first workout; 10, 50 and 100 sessions; streaks of 7 and 30; a plan done; a built workout done.</summary>
public class WorkoutAchievementsTests
{
    private static bool Earned(WorkoutAchievementKind kind, int sessions = 0, int streak = 0, int plans = 0, int custom = 0) =>
        WorkoutAchievements.Evaluate(sessions, streak, plans, custom).Single(a => a.Kind == kind).IsEarned;

    [Fact]
    public void BeforeTheFirstWorkout_EveryMarkIsListed_AndNoneIsEarned()
    {
        var marks = WorkoutAchievements.Evaluate(0, 0, 0, 0);

        marks.Select(a => a.Kind).Should().Equal(
            WorkoutAchievementKind.FirstWorkout,
            WorkoutAchievementKind.TenSessions,
            WorkoutAchievementKind.FiftySessions,
            WorkoutAchievementKind.HundredSessions,
            WorkoutAchievementKind.SevenDayStreak,
            WorkoutAchievementKind.ThirtyDayStreak,
            WorkoutAchievementKind.PlanCompleted,
            WorkoutAchievementKind.FirstCustomWorkout);
        marks.Should().OnlyContain(a => !a.IsEarned && a.Progress == 0);
    }

    [Theory]
    [InlineData(WorkoutAchievementKind.FirstWorkout, 1)]
    [InlineData(WorkoutAchievementKind.TenSessions, 10)]
    [InlineData(WorkoutAchievementKind.FiftySessions, 50)]
    [InlineData(WorkoutAchievementKind.HundredSessions, 100)]
    public void SessionMarks_AreEarnedAtTheirNumber_AndNotOneBefore(WorkoutAchievementKind kind, int sessions)
    {
        Earned(kind, sessions: sessions - 1).Should().BeFalse();
        Earned(kind, sessions: sessions).Should().BeTrue();
    }

    [Theory]
    [InlineData(WorkoutAchievementKind.SevenDayStreak, 7)]
    [InlineData(WorkoutAchievementKind.ThirtyDayStreak, 30)]
    public void StreakMarks_ReadTheBestStreak(WorkoutAchievementKind kind, int streak)
    {
        Earned(kind, sessions: 200, streak: streak - 1).Should().BeFalse();
        Earned(kind, sessions: 200, streak: streak).Should().BeTrue();
    }

    [Fact]
    public void APlanDone_AndABuiltWorkoutDone_AreTheirOwnMarks()
    {
        Earned(WorkoutAchievementKind.PlanCompleted, sessions: 100).Should().BeFalse();
        Earned(WorkoutAchievementKind.PlanCompleted, plans: 1).Should().BeTrue();
        Earned(WorkoutAchievementKind.FirstCustomWorkout, sessions: 100).Should().BeFalse();
        Earned(WorkoutAchievementKind.FirstCustomWorkout, custom: 1).Should().BeTrue();
    }

    [Fact]
    public void Progress_NeverPassesTheTarget()
    {
        var marks = WorkoutAchievements.Evaluate(sessionsDone: 37, bestStreak: 9, plansCompleted: 3, customSessionsDone: 5);

        marks.Single(a => a.Kind == WorkoutAchievementKind.TenSessions).Should().Be(new WorkoutAchievement(WorkoutAchievementKind.TenSessions, 10, 10));
        marks.Single(a => a.Kind == WorkoutAchievementKind.FiftySessions).Should().Be(new WorkoutAchievement(WorkoutAchievementKind.FiftySessions, 37, 50));
        marks.Single(a => a.Kind == WorkoutAchievementKind.ThirtyDayStreak).Progress.Should().Be(9);
        marks.Single(a => a.Kind == WorkoutAchievementKind.PlanCompleted).Progress.Should().Be(1);
        marks.Should().OnlyContain(a => a.Progress <= a.Target);
    }

    [Fact]
    public void NewlyEarned_NamesWhatTheLastSessionBrought()
    {
        var before = WorkoutAchievements.Evaluate(sessionsDone: 9, bestStreak: 6, plansCompleted: 0, customSessionsDone: 0);
        var after = WorkoutAchievements.Evaluate(sessionsDone: 10, bestStreak: 7, plansCompleted: 0, customSessionsDone: 0);

        WorkoutAchievements.NewlyEarned(before, after).Should().Equal(
            WorkoutAchievementKind.TenSessions, WorkoutAchievementKind.SevenDayStreak);
        WorkoutAchievements.NewlyEarned(after, after).Should().BeEmpty();
    }
}
