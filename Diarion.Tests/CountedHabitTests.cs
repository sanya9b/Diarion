using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.ViewModels;
using FluentAssertions;
using LiteDB;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>The rules of a counted habit (spec 24, step C): when the day counts, and what a number is.</summary>
public class HabitCountingTests
{
    private static HabitMeasure Water(double goal = 2000, double step = 250) => new() { Unit = "мл", DailyGoal = goal, Step = step };

    [Theory]
    [InlineData(1999.99, false)]
    [InlineData(2000, true)]
    [InlineData(2600, true)]
    public void The_day_counts_when_the_amount_reaches_the_goal(double amount, bool reaches)
    {
        HabitCounting.Reaches(amount, Water()).Should().Be(reaches);
    }

    [Fact]
    public void Nothing_counted_reaches_nothing_and_a_yes_no_habit_has_no_goal_to_reach()
    {
        HabitCounting.Reaches(null, Water()).Should().BeFalse();
        HabitCounting.Reaches(5000, null).Should().BeFalse();
    }

    [Theory]
    // was ticked, had reached, reaches now -> ticked after
    [InlineData(false, false, true, true)]   // the goal is reached: the day counts
    [InlineData(true, true, false, false)]   // a mistaken + taken back: the day no longer counts
    [InlineData(true, false, false, true)]   // a tick that did not come from counting stays
    [InlineData(false, false, false, false)] // short of the goal, as before
    [InlineData(true, true, true, true)]     // past the goal, more is added
    public void The_tick_follows_the_count_and_a_tick_from_elsewhere_is_left_alone(
        bool wasTicked, bool hadReached, bool reaches, bool ticked)
    {
        HabitCounting.Judge(wasTicked, hadReached, reaches).Should().Be(ticked);
    }

    [Fact]
    public void A_measure_without_a_positive_goal_is_no_measure_and_a_bad_step_becomes_one()
    {
        HabitCounting.Usable(null).Should().BeNull();
        HabitCounting.Usable(new HabitMeasure { DailyGoal = 0 }).Should().BeNull();
        HabitCounting.Usable(new HabitMeasure { DailyGoal = -5 }).Should().BeNull();
        HabitCounting.Usable(new HabitMeasure { DailyGoal = double.NaN }).Should().BeNull();

        var usable = HabitCounting.Usable(new HabitMeasure { Unit = " стор. ", DailyGoal = 20, Step = 0 })!;
        usable.Step.Should().Be(1);
        usable.Unit.Should().Be("стор.");
    }

    [Fact]
    public void A_row_given_a_lower_goal_is_judged_again_by_what_it_already_carries()
    {
        var row = new HabitItem { Measure = Water(), Amount = 1600 };

        HabitCounting.Adopt(row, Water(goal: 1500)).Should().BeTrue("the tick changed");

        row.IsCompleted.Should().BeTrue();
        row.Measure!.DailyGoal.Should().Be(1500);
    }

    [Fact]
    public void A_row_given_a_higher_goal_loses_the_tick_the_old_goal_gave_it()
    {
        var row = new HabitItem { Measure = Water(), Amount = 2000, IsCompleted = true };

        HabitCounting.Adopt(row, Water(goal: 2500)).Should().BeTrue();

        row.IsCompleted.Should().BeFalse();
    }

    [Fact]
    public void A_row_whose_measure_did_not_change_is_not_touched()
    {
        var row = new HabitItem { Measure = Water(), Amount = 2000, IsCompleted = false };

        // Not ticked although the goal is reached: whatever made it so, an unchanged habit is not a reason to judge.
        HabitCounting.Adopt(row, Water()).Should().BeFalse();

        row.IsCompleted.Should().BeFalse();
    }

    [Fact]
    public void A_yes_no_habit_that_becomes_counted_keeps_the_tick_it_had()
    {
        var row = new HabitItem { IsCompleted = true };

        HabitCounting.Adopt(row, Water()).Should().BeFalse();

        row.IsCompleted.Should().BeTrue();
        row.Measure.Should().NotBeNull();
    }

    [Fact]
    public void A_counted_habit_that_becomes_yes_no_keeps_its_tick_and_shows_no_count()
    {
        var row = new HabitItem { Measure = Water(), Amount = 2000, IsCompleted = true };

        HabitCounting.Adopt(row, null).Should().BeFalse();

        row.Measure.Should().BeNull();
        row.IsCompleted.Should().BeTrue();
    }

    [Fact]
    public void The_row_keeps_its_own_copy_of_the_measure()
    {
        var habits = Water();
        var row = new HabitItem();

        HabitCounting.Adopt(row, habits);
        habits.DailyGoal = 9999;

        row.Measure!.DailyGoal.Should().Be(2000);
    }

    [Theory]
    [InlineData("250", 250)]
    [InlineData("0,5", 0.5)]
    [InlineData("0.5", 0.5)]
    [InlineData(" 1 500 ", 1500)]
    [InlineData("1 500", 1500)]
    [InlineData("2.345", 2.35)]
    [InlineData("0", 0)]
    public void A_typed_number_is_read_with_a_comma_or_a_point(string typed, double amount)
    {
        HabitCounting.TryParse(typed, out var parsed).Should().BeTrue();
        parsed.Should().Be(amount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("багато")]
    [InlineData("-5")]
    [InlineData("1.500,5")]
    [InlineData("1e3")]
    [InlineData("99999999")]
    public void What_is_not_an_amount_is_refused(string? typed)
    {
        HabitCounting.TryParse(typed, out _).Should().BeFalse();
    }

    [Fact]
    public void The_progress_is_written_as_the_language_writes_numbers_without_a_thousands_gap()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("uk-UA");
            HabitCounting.Progress(750, Water()).Should().Be("750 / 2000 мл");
            HabitCounting.Progress(null, Water()).Should().Be("0 / 2000 мл");
            HabitCounting.Progress(1.5, new HabitMeasure { Unit = "л", DailyGoal = 2 }).Should().Be("1,5 / 2 л");
            HabitCounting.Progress(3, new HabitMeasure { DailyGoal = 8 }).Should().Be("3 / 8");

            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            HabitCounting.Progress(1.5, new HabitMeasure { Unit = "l", DailyGoal = 2 }).Should().Be("1.5 / 2 l");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void A_day_carries_a_record_with_a_tick_or_with_an_amount_of_a_counted_habit()
    {
        HabitCounting.HasRecord(new HabitItem()).Should().BeFalse();
        HabitCounting.HasRecord(new HabitItem { IsCompleted = true }).Should().BeTrue();
        HabitCounting.HasRecord(new HabitItem { Measure = Water(), Amount = 250 }).Should().BeTrue();
        HabitCounting.HasRecord(new HabitItem { Measure = Water() }).Should().BeFalse();

        // An amount left from the time the habit was counted is not shown on a yes/no row, so it is no record.
        HabitCounting.HasRecord(new HabitItem { Amount = 250 }).Should().BeFalse();
    }
}

/// <summary>The row of a counted habit on the day screen.</summary>
public class CountedHabitRowTests
{
    private static HabitItemViewModel Row(double? amount = null, bool ticked = false, double goal = 2000, double step = 250)
        => new(new HabitItem
        {
            HabitId = Guid.NewGuid(),
            Name = "Вода",
            Amount = amount,
            IsCompleted = ticked,
            Measure = new HabitMeasure { Unit = "мл", DailyGoal = goal, Step = step },
        });

    [Fact]
    public void The_plus_button_adds_its_step_and_says_so()
    {
        var row = Row();
        row.StepText.Should().Be("+250");

        row.AddStepCommand.Execute(null);
        row.AddStepCommand.Execute(null);
        row.AddStepCommand.Execute(null);

        row.Amount.Should().Be(750);
        row.Model.Amount.Should().Be(750);
        row.ProgressText.Should().Be("750 / 2000 мл");
        row.IsCompleted.Should().BeFalse();
    }

    [Fact]
    public void Reaching_the_goal_ticks_the_day_in_the_stored_row_too()
    {
        var row = Row(amount: 1750);

        row.AddStepCommand.Execute(null);

        row.IsCompleted.Should().BeTrue();
        row.Model.IsCompleted.Should().BeTrue("statistics, widgets and the streak read the stored tick");
    }

    [Fact]
    public void An_amount_typed_back_under_the_goal_takes_the_tick_away()
    {
        var row = Row(amount: 2000, ticked: true);

        row.SetAmount(1500);

        row.IsCompleted.Should().BeFalse();
        row.Amount.Should().Be(1500);
    }

    [Fact]
    public void A_tick_put_by_a_workout_stays_when_something_is_counted_after_it()
    {
        // «Фізична активність», counted in minutes by its owner; the workout ticked it without an amount.
        var row = Row(ticked: true, goal: 30, step: 10);

        row.AddStepCommand.Execute(null);

        row.Amount.Should().Be(10);
        row.IsCompleted.Should().BeTrue();
    }

    [Fact]
    public void Zero_is_nothing_counted_and_is_stored_as_no_amount()
    {
        var row = Row(amount: 500);

        row.SetAmount(0);

        row.Amount.Should().BeNull();
        row.Model.Amount.Should().BeNull();
        row.ProgressText.Should().Be("0 / 2000 мл");
        row.AmountText.Should().BeEmpty();
    }

    [Fact]
    public void Steps_of_a_tenth_do_not_drift()
    {
        var row = Row(goal: 2, step: 0.1);

        for (var i = 0; i < 3; i++) row.AddStepCommand.Execute(null);

        row.Amount.Should().Be(0.3);
    }

    [Fact]
    public void A_changed_amount_is_announced_so_that_the_day_saves_itself()
    {
        var row = Row();
        var raised = new List<string?>();
        row.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        row.AddStepCommand.Execute(null);

        raised.Should().Contain(nameof(HabitItemViewModel.Amount));
        raised.Should().Contain(nameof(HabitItemViewModel.ProgressText));
    }

    [Fact]
    public void A_yes_no_row_has_no_count_and_takes_none()
    {
        var row = new HabitItemViewModel(new HabitItem { Name = "Читання" });

        row.IsMeasured.Should().BeFalse();
        row.IsYesNo.Should().BeTrue();
        row.ProgressText.Should().BeEmpty();
        row.StepText.Should().BeEmpty();

        row.AddStepCommand.Execute(null);
        row.SetAmount(5);

        row.Amount.Should().BeNull();
        row.IsCompleted.Should().BeFalse();
    }
}

/// <summary>What a day gets from its habits when it is opened.</summary>
public class CountedHabitSyncTests
{
    private static readonly DateTime Today = DateTime.Today;

    private readonly Mock<IHabitService> _habits = new();
    private readonly HabitDefinition _water = new()
    {
        Name = "Вода",
        CreatedAt = Today.AddDays(-30),
        Measure = new HabitMeasure { Unit = "мл", DailyGoal = 2000, Step = 250 },
    };

    private DiaryHabitSyncService Sync(params HabitDefinition[] definitions)
    {
        _habits.Setup(s => s.GetActiveHabitsForDateAsync(It.IsAny<DateTime>())).ReturnsAsync(definitions.ToList());
        return new DiaryHabitSyncService(_habits.Object);
    }

    private HabitItem Counted(double? amount, bool ticked = false, double goal = 2000)
        => new()
        {
            HabitId = _water.Id,
            Name = "Вода",
            Amount = amount,
            IsCompleted = ticked,
            Measure = new HabitMeasure { Unit = "мл", DailyGoal = goal, Step = 250 },
        };

    [Fact]
    public async Task A_new_day_gets_the_counted_habit_with_its_measure_and_nothing_counted()
    {
        var entry = new DiaryEntry { Date = Today };

        var recounted = await Sync(_water).SyncHabitsForEntryAsync(entry);

        recounted.Should().BeFalse();
        var row = entry.HabitsList.Should().ContainSingle().Subject;
        row.Measure!.DailyGoal.Should().Be(2000);
        row.Measure.Unit.Should().Be("мл");
        row.Amount.Should().BeNull();
        row.IsCompleted.Should().BeFalse();
        row.Measure.Should().NotBeSameAs(_water.Measure);
    }

    [Fact]
    public async Task A_habit_that_was_never_made_counted_stays_a_tick()
    {
        var reading = new HabitDefinition { Name = "Читання", CreatedAt = Today.AddDays(-30) };
        var entry = new DiaryEntry
        {
            Date = Today,
            HabitsList = { new HabitItem { HabitId = reading.Id, Name = "Читання", IsCompleted = true } },
        };

        var recounted = await Sync(reading).SyncHabitsForEntryAsync(entry);

        recounted.Should().BeFalse();
        entry.HabitsList.Single().Measure.Should().BeNull();
        entry.HabitsList.Single().IsCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task Today_takes_an_edited_goal_and_is_judged_again()
    {
        _water.Measure!.DailyGoal = 1500;
        var entry = new DiaryEntry { Date = Today, HabitsList = { Counted(1600) } };

        var recounted = await Sync(_water).SyncHabitsForEntryAsync(entry);

        recounted.Should().BeTrue("the stored tick is now different from the one on screen");
        entry.HabitsList.Single().IsCompleted.Should().BeTrue();
        entry.HabitsList.Single().Measure!.DailyGoal.Should().Be(1500);
    }

    [Fact]
    public async Task Today_takes_a_new_unit_without_anything_to_save()
    {
        _water.Measure!.Unit = "ml";
        var entry = new DiaryEntry { Date = Today, HabitsList = { Counted(500) } };

        var recounted = await Sync(_water).SyncHabitsForEntryAsync(entry);

        recounted.Should().BeFalse();
        entry.HabitsList.Single().Measure!.Unit.Should().Be("ml");
    }

    [Fact]
    public async Task A_day_that_is_over_keeps_the_goal_it_was_counted_against()
    {
        _water.Measure!.DailyGoal = 1500;
        var entry = new DiaryEntry { Date = Today.AddDays(-3), HabitsList = { Counted(1600) } };

        var recounted = await Sync(_water).SyncHabitsForEntryAsync(entry);

        recounted.Should().BeFalse();
        entry.HabitsList.Single().Measure!.DailyGoal.Should().Be(2000);
        entry.HabitsList.Single().IsCompleted.Should().BeFalse("it did not count that day, and history is not rewritten");
    }

    [Fact]
    public async Task A_tick_of_a_day_that_is_over_stays_a_tick_after_the_habit_became_counted()
    {
        var entry = new DiaryEntry
        {
            Date = Today.AddDays(-3),
            HabitsList = { new HabitItem { HabitId = _water.Id, Name = "Вода", IsCompleted = true } },
        };

        await Sync(_water).SyncHabitsForEntryAsync(entry);

        entry.HabitsList.Single().Measure.Should().BeNull("the day was recorded as yes/no and is shown so");
        entry.HabitsList.Single().IsCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task A_day_that_is_over_with_nothing_recorded_takes_the_habit_as_it_is_now()
    {
        var entry = new DiaryEntry
        {
            Date = Today.AddDays(-3),
            HabitsList = { new HabitItem { HabitId = _water.Id, Name = "Вода" } },
        };

        await Sync(_water).SyncHabitsForEntryAsync(entry);

        entry.HabitsList.Single().Measure!.DailyGoal.Should().Be(2000, "it can be filled in afterwards, in today's form");
    }

    [Fact]
    public async Task A_counted_habit_made_yes_no_again_is_a_tick_from_today_on()
    {
        _water.Measure = null;
        var entry = new DiaryEntry { Date = Today, HabitsList = { Counted(2000, ticked: true) } };

        var recounted = await Sync(_water).SyncHabitsForEntryAsync(entry);

        recounted.Should().BeFalse();
        entry.HabitsList.Single().Measure.Should().BeNull();
        entry.HabitsList.Single().IsCompleted.Should().BeTrue();
    }
}

/// <summary>The new fields in the database: optional, and absent from everything stored before them.</summary>
public class CountedHabitStorageTests : IDisposable
{
    private readonly DatabaseContext _db = new(useInMemory: true);

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task A_counted_habit_and_its_day_come_back_from_the_database_as_they_went_in()
    {
        var habits = new HabitService(_db);
        var water = new HabitDefinition
        {
            Name = "Вода",
            CreatedAt = DateTime.Today.AddDays(-5),
            Measure = new HabitMeasure { Unit = "мл", DailyGoal = 2000, Step = 250 },
        };
        await habits.AddHabitDefinitionAsync(water);

        var entries = _db.GetCollection<DiaryEntry>(DatabaseConstants.EntriesCollection);
        var entry = new DiaryEntry { Date = DateTime.Today };
        await new DiaryHabitSyncService(habits).SyncHabitsForEntryAsync(entry);
        entry.HabitsList.Single().Amount = 750;
        entries.Insert(entry);

        var storedHabit = await habits.GetHabitDefinitionByIdAsync(water.Id);
        storedHabit!.Measure!.DailyGoal.Should().Be(2000);
        storedHabit.Measure.Step.Should().Be(250);
        storedHabit.Measure.Unit.Should().Be("мл");

        var storedRow = entries.FindById(entry.Id).HabitsList.Single();
        storedRow.Amount.Should().Be(750);
        storedRow.Measure!.DailyGoal.Should().Be(2000);
        storedRow.IsCompleted.Should().BeFalse();
    }

    [Fact]
    public async Task What_was_stored_before_counted_habits_existed_reads_as_yes_no_without_a_migration()
    {
        // The documents as builds up to 1.4 wrote them: no Measure, no Amount.
        var habitId = Guid.NewGuid();
        _db.GetCollection<BsonDocument>(DatabaseConstants.HabitDefinitionsCollection).Insert(new BsonDocument
        {
            ["_id"] = habitId,
            ["Name"] = "Читання",
            ["ResourceKey"] = "",
            ["Order"] = 0,
            ["CreatedAt"] = DateTime.Today.AddDays(-40),
        });
        _db.GetCollection<BsonDocument>(DatabaseConstants.EntriesCollection).Insert(new BsonDocument
        {
            ["_id"] = Guid.NewGuid(),
            ["Date"] = DateTime.Today.AddDays(-1),
            ["HabitsList"] = new BsonArray
            {
                new BsonDocument { ["HabitId"] = habitId, ["Name"] = "Читання", ["IsCompleted"] = true },
            },
        });

        var habits = new HabitService(_db);

        var definition = await habits.GetHabitDefinitionByIdAsync(habitId);
        definition!.Measure.Should().BeNull();

        var row = _db.GetCollection<DiaryEntry>(DatabaseConstants.EntriesCollection).FindAll().Single().HabitsList.Single();
        row.Measure.Should().BeNull();
        row.Amount.Should().BeNull();
        row.IsCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task Statistics_count_a_counted_habit_by_its_tick_and_only_by_it()
    {
        var habits = new HabitService(_db);
        var today = DateTime.Today;
        var water = new HabitDefinition
        {
            Name = "Вода",
            CreatedAt = today.AddDays(-5),
            Measure = new HabitMeasure { Unit = "мл", DailyGoal = 2000, Step = 250 },
        };
        await habits.AddHabitDefinitionAsync(water);

        var entries = _db.GetCollection<DiaryEntry>(DatabaseConstants.EntriesCollection);
        HabitItem Row(double amount, bool ticked) => new()
        {
            HabitId = water.Id, Name = "Вода", Amount = amount, IsCompleted = ticked, Measure = water.Measure!.Copy(),
        };
        entries.Insert(new DiaryEntry { Date = today.AddDays(-2), HabitsList = { Row(2000, ticked: true) } });
        entries.Insert(new DiaryEntry { Date = today.AddDays(-1), HabitsList = { Row(1750, ticked: false) } });

        var history = (await habits.GetHabitCompletionsAsync(today.AddDays(-5), today)).Single();

        history.CompletedDates.Should().BeEquivalentTo(new[] { today.AddDays(-2) });
    }
}
