using System;
using System.Collections.Generic;
using System.Linq;
using Diarion.Models;
using Diarion.Models.Ai.Reports;
using Diarion.Models.Reports;
using Diarion.Models.Workouts;
using Diarion.Services.Reports;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The review is arithmetic over two snapshots, and the arithmetic has one rule worth guarding
/// above the rest: a period that logged nothing is unknown, never zero. Most tests here are that
/// rule applied to one metric at a time.
/// </summary>
public class PeriodReviewCalculatorTests
{
    private static readonly StatsRange Week = new(new DateTime(2026, 10, 5), new DateTime(2026, 10, 11));
    private static readonly StatsRange Before = new(new DateTime(2026, 9, 28), new DateTime(2026, 10, 4));

    private static PeriodSnapshot Empty() => new();

    private static string Day(int offset) => Week.Start.AddDays(offset).ToString("yyyy-MM-dd");

    [Fact]
    public void Days_written_counts_text_mood_and_sleep_once_per_date()
    {
        var current = new PeriodSnapshot
        {
            Days = new List<SnapshotDay>
            {
                new() { Date = Day(0), Gratitude = "coffee" },
                new() { Date = Day(1) },
                new() { Date = Day(2), SleepNotes = "late" }
            },
            Mood = new SnapshotMood
            {
                Daily = new List<SnapshotMoodDay>
                {
                    new() { Date = Day(0), Valence = 1 },   // same day as the gratitude line
                    new() { Date = Day(3), Valence = -1 },
                    new() { Date = Day(4), Valence = null }
                }
            },
            Sleep = new SnapshotSleep
            {
                Daily = new List<SnapshotSleepDay>
                {
                    new() { Date = Day(5), Hours = 7.5 },
                    new() { Date = Day(6), Hours = null }
                }
            }
        };

        var review = PeriodReviewCalculator.Compare(current, Empty(), Week, Before);

        review.DayCount.Should().Be(7);
        review.DaysWritten.Current.Should().Be(4, "days 0, 2, 3 and 5 have something on them");
        review.DaysWritten.Previous.Should().Be(0, "a count is always known, even when it is zero");
    }

    [Fact]
    public void Mood_is_the_mean_valence_over_days_that_have_one_and_unknown_otherwise()
    {
        var current = new PeriodSnapshot
        {
            Mood = new SnapshotMood
            {
                Daily = new List<SnapshotMoodDay>
                {
                    new() { Date = Day(0), Valence = 2 },
                    new() { Date = Day(1), Valence = null },
                    new() { Date = Day(2), Valence = -1 }
                },
                TopEmotion = "Happy"
            }
        };

        var review = PeriodReviewCalculator.Compare(current, Empty(), Week, Before);

        review.Mood.Current.Should().BeApproximately(0.5, 1e-9);
        review.Mood.Previous.Should().BeNull("a week with no mood logged is not a week of neutral mood");
        review.Mood.Delta.Should().BeNull();
        review.TopEmotion.Should().Be("Happy");
    }

    [Fact]
    public void Sleep_averages_only_the_nights_that_were_logged()
    {
        var current = new PeriodSnapshot
        {
            Sleep = new SnapshotSleep
            {
                AverageHours = 3.0, // the statistics layer's own average, which counts blank nights as zero
                Daily = new List<SnapshotSleepDay>
                {
                    new() { Date = Day(0), Hours = 8, Quality = 4 },
                    new() { Date = Day(1), Hours = null, Quality = null },
                    new() { Date = Day(2), Hours = 6, Quality = 2 }
                }
            }
        };

        var review = PeriodReviewCalculator.Compare(current, Empty(), Week, Before);

        review.SleepHours.Current.Should().Be(7, "the blank night is not a night of zero sleep");
        review.SleepQuality.Current.Should().Be(3);
    }

    [Fact]
    public void Habit_completion_weighs_habits_by_how_often_they_were_due()
    {
        var current = new PeriodSnapshot
        {
            Habits = new SnapshotHabits
            {
                Good = new List<SnapshotHabit>
                {
                    new() { Name = "Water", CompletedDays = 7, ScheduledDays = 7 },
                    new() { Name = "Gym", CompletedDays = 0, ScheduledDays = 1 },
                    new() { Name = "Retired", CompletedDays = 0, ScheduledDays = 0 }
                }
            }
        };

        var review = PeriodReviewCalculator.Compare(current, Empty(), Week, Before);

        review.HabitCompletion.Current.Should().BeApproximately(7.0 / 8.0, 1e-9,
            "seven of eight due ticks, not the average of 100% and 0%");
        review.HabitCompletion.Previous.Should().BeNull("nothing was due in an empty period");
        review.Habits.Select(h => h.Name).Should().Equal("Gym", "Water");
        review.Habits.Should().OnlyContain(h => h.ScheduledDays > 0, "a habit that was never due has nothing to review");
    }

    [Fact]
    public void Habit_rows_find_their_previous_period_by_name_and_say_so_when_there_is_none()
    {
        var current = new PeriodSnapshot
        {
            Habits = new SnapshotHabits
            {
                Good = new List<SnapshotHabit>
                {
                    new() { Name = "Water", CompletedDays = 5, ScheduledDays = 7 },
                    new() { Name = "Reading", CompletedDays = 2, ScheduledDays = 3 }
                }
            }
        };
        var previous = new PeriodSnapshot
        {
            Habits = new SnapshotHabits
            {
                Good = new List<SnapshotHabit> { new() { Name = "Water", CompletedDays = 3, ScheduledDays = 7 } }
            }
        };

        var review = PeriodReviewCalculator.Compare(current, previous, Week, Before);

        var water = review.Habits.Single(h => h.Name == "Water");
        water.PreviousCompletedDays.Should().Be(3);
        water.PreviousRatio.Should().BeApproximately(3.0 / 7.0, 1e-9);

        var reading = review.Habits.Single(h => h.Name == "Reading");
        reading.PreviousCompletedDays.Should().BeNull("the habit did not exist last period");
        reading.PreviousRatio.Should().BeNull();
    }

    [Fact]
    public void Tasks_are_unknown_when_the_period_had_none()
    {
        var withTasks = new PeriodSnapshot { Tasks = new SnapshotTasks { Completed = 3, Total = 5 } };

        var review = PeriodReviewCalculator.Compare(withTasks, Empty(), Week, Before);

        review.TasksCompleted.Current.Should().Be(3);
        review.TasksTotal.Current.Should().Be(5);
        review.TasksCompleted.Previous.Should().BeNull("zero tasks done out of zero tasks is not a failure");
    }

    [Fact]
    public void Money_is_unknown_when_nothing_moved_in_either_direction()
    {
        var spent = new PeriodSnapshot { Finance = new SnapshotFinance { Expense = 1200.50m, Income = 0 } };

        var review = PeriodReviewCalculator.Compare(spent, Empty(), Week, Before);

        review.Expense.Current.Should().Be(1200.50);
        review.Income.Current.Should().Be(0, "income is a real zero once the period has any money in it");
        review.Expense.Previous.Should().BeNull("a period with no transactions did not spend nothing — it logged nothing");
        review.Expense.Delta.Should().BeNull();
    }

    [Fact]
    public void Delta_exists_only_when_both_halves_do()
    {
        var current = new PeriodSnapshot { Tasks = new SnapshotTasks { Completed = 4, Total = 4 } };
        var previous = new PeriodSnapshot { Tasks = new SnapshotTasks { Completed = 1, Total = 6 } };

        var review = PeriodReviewCalculator.Compare(current, previous, Week, Before);

        review.TasksCompleted.Delta.Should().Be(3);
        review.TasksTotal.Delta.Should().Be(-2);
    }

    [Fact]
    public void Empty_means_nothing_at_all_in_the_current_period()
    {
        PeriodReviewCalculator.Compare(Empty(), Empty(), Week, Before).IsEmpty.Should().BeTrue();

        var habitsSetUpButUntouched = new PeriodSnapshot
        {
            Habits = new SnapshotHabits
            {
                Good = new List<SnapshotHabit> { new() { Name = "Water", CompletedDays = 0, ScheduledDays = 7 } }
            }
        };
        PeriodReviewCalculator.Compare(habitsSetUpButUntouched, Empty(), Week, Before).IsEmpty
            .Should().BeTrue("habits that exist but were never ticked are not a start");

        var oneLine = new PeriodSnapshot
        {
            Days = new List<SnapshotDay> { new() { Date = Day(0), SoulFood = "walked" } }
        };
        PeriodReviewCalculator.Compare(oneLine, Empty(), Week, Before).IsEmpty.Should().BeFalse();
    }

    // ---- Workouts: not in the snapshot, read beside it ---------------------------------

    /// <summary>A whole workout of twelve exercises on a day, so many seconds long.</summary>
    private static WorkoutSessionRecord Workout(DateTime day, int seconds) => new()
    {
        Date = day,
        ActiveSeconds = seconds,
        ExercisesPlanned = 12,
        ExercisesDone = 12,
        Outcome = WorkoutOutcome.Completed
    };

    [Fact]
    public void Workouts_are_counted_as_the_workouts_tab_counts_them_with_whole_minutes()
    {
        var brokenOff = Workout(Week.Start.AddDays(2), 200);
        brokenOff.Outcome = WorkoutOutcome.Aborted;
        var skippedThrough = Workout(Week.Start.AddDays(3), 90);
        skippedThrough.ExercisesDone = 3;
        var sessions = new[]
        {
            Workout(Before.Start, 300),
            Workout(Before.End, 310),
            Workout(Before.End, 100),
            Workout(Week.Start, 480),
            Workout(Week.End, 200),
            brokenOff,
            skippedThrough
        };

        var review = PeriodReviewCalculator.Compare(Empty(), Empty(), Week, Before, sessions);

        review.Workouts.Should().Be(new ReviewMetric(2, 3), "a session broken off or skipped through is not a workout done");
        review.WorkoutMinutes.Should().Be(new ReviewMetric(11, 12), "680 seconds are eleven minutes, 710 are twelve");
        review.Workouts.Delta.Should().Be(-1);
    }

    [Fact]
    public void Before_the_first_workout_ever_the_workout_tiles_have_no_number()
    {
        PeriodReviewCalculator.Compare(Empty(), Empty(), Week, Before).Workouts
            .Should().Be(ReviewMetric.None, "workouts were not looked at");

        var none = PeriodReviewCalculator.Compare(Empty(), Empty(), Week, Before, Array.Empty<WorkoutSessionRecord>());
        none.Workouts.Should().Be(ReviewMetric.None);
        none.WorkoutMinutes.Should().Be(ReviewMetric.None);

        var onlyBrokenOff = Workout(Week.Start, 60);
        onlyBrokenOff.Outcome = WorkoutOutcome.Aborted;
        PeriodReviewCalculator.Compare(Empty(), Empty(), Week, Before, new[] { onlyBrokenOff }).Workouts
            .Should().Be(ReviewMetric.None, "a first workout that was broken off is not a first workout");

        var stillAhead = PeriodReviewCalculator.Compare(Empty(), Empty(), Week, Before, new[] { Workout(Week.End.AddDays(3), 480) });
        stillAhead.Workouts.Should().Be(ReviewMetric.None, "a window that ended before the first workout is not a window without workouts");
    }

    [Fact]
    public void A_person_who_began_this_period_has_nothing_to_compare_with()
    {
        var review = PeriodReviewCalculator.Compare(Empty(), Empty(), Week, Before, new[] { Workout(Week.Start.AddDays(1), 480) });

        review.Workouts.Should().Be(new ReviewMetric(1, null));
        review.WorkoutMinutes.Should().Be(new ReviewMetric(8, null));
        review.Workouts.Delta.Should().BeNull("began this week is not one more than last week");
    }

    [Fact]
    public void Once_a_person_trains_a_period_without_a_workout_is_zero_not_unknown()
    {
        var longAgo = Workout(Before.Start.AddDays(-30), 480);

        var restedNow = PeriodReviewCalculator.Compare(Empty(), Empty(), Week, Before, new[] { longAgo, Workout(Before.End, 480) });
        restedNow.Workouts.Should().Be(new ReviewMetric(0, 1));
        restedNow.WorkoutMinutes.Should().Be(new ReviewMetric(0, 8));

        var restedBoth = PeriodReviewCalculator.Compare(Empty(), Empty(), Week, Before, new[] { longAgo });
        restedBoth.Workouts.Should().Be(new ReviewMetric(0, 0));
        restedBoth.IsEmpty.Should().BeTrue("two periods of rest and nothing else are not a review");
    }

    [Fact]
    public void A_period_with_nothing_but_a_workout_is_not_empty()
    {
        PeriodReviewCalculator.Compare(Empty(), Empty(), Week, Before, new[] { Workout(Week.Start, 480) }).IsEmpty
            .Should().BeFalse();
    }

    [Fact]
    public void Ranges_are_normalized_and_kept()
    {
        var inverted = new StatsRange(Week.End.AddHours(5), Week.Start.AddHours(9));

        var review = PeriodReviewCalculator.Compare(Empty(), Empty(), inverted, Before);

        review.Range.Should().Be(Week);
        review.PreviousRange.Should().Be(Before);
        review.DayCount.Should().Be(7);
    }
}
