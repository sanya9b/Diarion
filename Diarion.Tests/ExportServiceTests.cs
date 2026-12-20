using System;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Workouts;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

public class ExportServiceTests : IDisposable
{
    private readonly DatabaseContext _dbContext;
    private readonly ExportService _service;

    public ExportServiceTests()
    {
        _dbContext = new DatabaseContext(useInMemory: true);
        _service = new ExportService(_dbContext, new Mock<IFileSystemService>().Object, new Mock<IShareService>().Object);

        _dbContext.GetCollection<DiaryEntry>(DatabaseConstants.EntriesCollection).Insert(new DiaryEntry
        {
            Date = new DateTime(2026, 1, 10),
            Emotion = Emotion.Happy,
            SleepQuality = 8,
            Gratitude = "Sunny morning"
        });

        _dbContext.GetCollection<FinanceTransaction>(DatabaseConstants.FinanceCollection).Insert(new FinanceTransaction
        {
            Date = new DateTime(2026, 1, 10),
            Type = TransactionType.Expense,
            Category = "Food",
            Amount = 12.50m,
            Note = "Lunch, with a comma"
        });
    }

    public void Dispose() => _dbContext.Dispose();

    [Fact]
    public async Task Json_ContainsAllCollectionsAndData()
    {
        var json = await _service.BuildAsync(ExportFormat.Json);

        json.Should().Contain("\"entries\"");
        json.Should().Contain("\"finance_transactions\"");
        json.Should().Contain("Sunny morning");
        json.Should().Contain("Food");
    }

    [Fact]
    public async Task Json_IncludesCycleHistory()
    {
        // It was missing from the whitelist entirely, so a user's portable copy silently lost every
        // logged period — the one export nobody would think to check until they needed it.
        _dbContext.GetCollection<CycleLog>(DatabaseConstants.CycleLogsCollection)
            .Insert(new CycleLog { Date = new DateTime(2026, 6, 10) });

        var json = await _service.BuildAsync(ExportFormat.Json);

        // Asserting on the collection carrying a row, not on the date text: LiteDB writes dates as UTC,
        // so a local midnight lands in the file as the previous evening.
        json.Should().Contain("\"cycle_logs\":[{");
    }

    [Fact]
    public async Task Json_IncludesRecurringTransactions()
    {
        // Absent from the whitelist, rules would silently drop out of the user's portable copy.
        _dbContext.GetCollection<RecurringTransaction>(DatabaseConstants.RecurringTransactionsCollection)
            .Insert(new RecurringTransaction { Amount = 8000m, Category = "RentRule" });

        var json = await _service.BuildAsync(ExportFormat.Json);

        json.Should().Contain("\"finance_recurring\"");
        json.Should().Contain("RentRule");
    }

    [Fact]
    public async Task Json_IncludesRecurringTasks()
    {
        // Worse here than a missing block: a restored copy would hold tasks whose RecurringTaskId points
        // at a rule that no longer exists, and those rows are pinned out of auto-migration forever.
        _dbContext.GetCollection<RecurringTask>(DatabaseConstants.RecurringTasksCollection)
            .Insert(new RecurringTask { TaskDescription = "StretchRule" });

        var json = await _service.BuildAsync(ExportFormat.Json);

        json.Should().Contain("\"todo_recurring\"");
        json.Should().Contain("StretchRule");
    }

    [Fact]
    public async Task Csv_LeavesRecurringRulesOut()
    {
        // Posted rows are already in the transactions block; a block of rules would be a table of things
        // that have not happened, in a file people sum in a spreadsheet.
        _dbContext.GetCollection<RecurringTransaction>(DatabaseConstants.RecurringTransactionsCollection)
            .Insert(new RecurringTransaction { Amount = 8000m, Category = "RentRule" });

        var csv = await _service.BuildAsync(ExportFormat.Csv);

        csv.Should().NotContain("RentRule");
    }

    [Fact]
    public async Task Csv_HasHeaderAndQuotesFieldsWithCommas()
    {
        var csv = await _service.BuildAsync(ExportFormat.Csv);

        csv.Should().StartWith("Date,Type,Account,Category,Amount,Note");
        csv.Should().Contain("2026-01-10,Expense,,Food,12.50,");
        csv.Should().Contain("\"Lunch, with a comma\""); // comma-bearing field is quoted
    }

    [Fact]
    public async Task Csv_NamesTheOwningAccount_AndAppendsTransferBlock()
    {
        var cash = new Account { Name = "Cash" };
        var card = new Account { Name = "Card" };
        _dbContext.GetCollection<Account>(DatabaseConstants.AccountsCollection).InsertBulk(new[] { cash, card });

        _dbContext.GetCollection<FinanceTransaction>(DatabaseConstants.FinanceCollection).Insert(new FinanceTransaction
        {
            Date = new DateTime(2026, 2, 1),
            Type = TransactionType.Income,
            Category = "Salary",
            Amount = 900m,
            AccountId = card.Id
        });

        _dbContext.GetCollection<Transfer>(DatabaseConstants.TransfersCollection).Insert(new Transfer
        {
            Date = new DateTime(2026, 2, 2),
            FromAccountId = card.Id,
            ToAccountId = cash.Id,
            Amount = 300m,
            Note = "Withdrawal"
        });

        var csv = await _service.BuildAsync(ExportFormat.Csv);

        csv.Should().Contain("2026-02-01,Income,Card,Salary,900,");
        csv.Should().Contain("Date,From,To,Amount,Note");
        csv.Should().Contain("2026-02-02,Card,Cash,300,Withdrawal");
    }

    [Fact]
    public async Task Json_IncludesAccountsAndTransfers()
    {
        var json = await _service.BuildAsync(ExportFormat.Json);

        json.Should().Contain("\"finance_accounts\"");
        json.Should().Contain("\"finance_transfers\"");
    }

    [Fact]
    public async Task Markdown_IncludesHourlyMoodWhenLogged()
    {
        _dbContext.GetCollection<DiaryEntry>(DatabaseConstants.EntriesCollection).Insert(new DiaryEntry
        {
            Date = new DateTime(2026, 3, 4),
            Emotion = Emotion.Calm,
            HourlyMood =
            {
                new HourMood { Hour = 9, Mood = Emotion.Anxious },
                new HourMood { Hour = 21, Mood = Emotion.Happy }
            }
        });

        var md = await _service.BuildAsync(ExportFormat.Markdown);

        md.Should().Contain("- Mood by hour: 09:00 Anxious, 21:00 Happy");
    }

    [Fact]
    public async Task Markdown_OmitsHourlyMoodLineWhenNoneLogged()
    {
        var md = await _service.BuildAsync(ExportFormat.Markdown);

        md.Should().NotContain("Mood by hour");
    }

    [Fact]
    public async Task Markdown_IncludesTheCycleLogAsItsOwnSection()
    {
        var logs = _dbContext.GetCollection<CycleLog>(DatabaseConstants.CycleLogsCollection);
        // Two periods 28 days apart, plus a symptom logged on a day that is not one.
        foreach (var i in Enumerable.Range(0, 4))
        {
            logs.Insert(new CycleLog { Date = new DateTime(2026, 2, 1).AddDays(i) });
            logs.Insert(new CycleLog { Date = new DateTime(2026, 3, 1).AddDays(i) });
        }
        logs.Insert(new CycleLog
        {
            Date = new DateTime(2026, 2, 20),
            IsSymptomOnly = true,
            Symptoms = new List<string> { CycleSymptoms.Headache }
        });

        var md = await _service.BuildAsync(ExportFormat.Markdown);

        md.Should().Contain("# Cycle");
        md.Should().Contain("2026-02-01");
        md.Should().Contain("28 days since the previous start");
        md.Should().Contain("2026-02-20");
        md.Should().Contain(CycleSymptoms.Headache);
    }

    [Fact]
    public async Task Markdown_ListsTheWorkoutsAsTheirOwnSection_TheOneBrokenOffToo()
    {
        var sessions = _dbContext.GetCollection<WorkoutSessionRecord>(DatabaseConstants.WorkoutSessionsCollection);
        // A day with a workout and no diary entry: the reason the section is its own.
        sessions.Insert(new WorkoutSessionRecord
        {
            Date = new DateTime(2026, 3, 5),
            StartedAt = new DateTime(2026, 3, 5, 18, 0, 0),
            EndedAt = new DateTime(2026, 3, 5, 18, 8, 0),
            WorkoutId = "custom",
            CustomWorkoutId = Guid.NewGuid(),
            WorkoutName = "Ранкове",
            ActiveSeconds = 455,
            ExercisesPlanned = 12,
            ExercisesDone = 12,
            Outcome = WorkoutOutcome.Completed,
            Rating = WorkoutRating.JustRight
        });
        sessions.Insert(new WorkoutSessionRecord
        {
            Date = new DateTime(2026, 3, 6),
            StartedAt = new DateTime(2026, 3, 6, 7, 30, 0),
            EndedAt = new DateTime(2026, 3, 6, 7, 31, 0),
            WorkoutId = "classic-circuit",
            ActiveSeconds = 62,
            ExercisesPlanned = 12,
            ExercisesDone = 1,
            Outcome = WorkoutOutcome.Aborted
        });

        var md = await _service.BuildAsync(ExportFormat.Markdown);

        md.Should().Contain("# Workouts");
        md.Should().Contain("- 2026-03-05: Ранкове, 7:35, 12 of 12 exercises, Completed, JustRight\n");
        md.Should().Contain("- 2026-03-06: ").And.Contain(", 1:02, 1 of 12 exercises, Aborted\n");
        md.IndexOf("2026-03-05: ", StringComparison.Ordinal).Should().BeLessThan(md.IndexOf("2026-03-06: ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Markdown_AWorkoutDoneOnTheWatch_CarriesWhatTheWatchMeasured()
    {
        _dbContext.GetCollection<WorkoutSessionRecord>(DatabaseConstants.WorkoutSessionsCollection).Insert(new WorkoutSessionRecord
        {
            Date = new DateTime(2026, 12, 10),
            StartedAt = new DateTime(2026, 12, 10, 7, 30, 0),
            EndedAt = new DateTime(2026, 12, 10, 7, 38, 0),
            WorkoutId = "custom",
            CustomWorkoutId = Guid.NewGuid(),
            WorkoutName = "Ранкове",
            ActiveSeconds = 455,
            ExercisesPlanned = 12,
            ExercisesDone = 11,
            Outcome = WorkoutOutcome.Completed,
            Source = WorkoutSource.Watch,
            AverageHeartRate = 121,
            ActiveCalories = 54.3
        });

        var md = await _service.BuildAsync(ExportFormat.Markdown);

        md.Should().Contain("- 2026-12-10: Ранкове, 7:35, 11 of 12 exercises, Completed, 121 bpm, 54 kcal\n");
    }

    [Fact]
    public async Task Markdown_AWorkoutDoneWithWeights_ListsWhatWasLiftedUnderItsLine()
    {
        var session = new WorkoutSessionRecord
        {
            Date = new DateTime(2026, 12, 20),
            StartedAt = new DateTime(2026, 12, 20, 19, 0, 0),
            EndedAt = new DateTime(2026, 12, 20, 19, 23, 0),
            WorkoutId = SetWorkouts.BarbellFullBody,
            ActiveSeconds = 1380,
            ExercisesPlanned = 15,
            ExercisesDone = 15,
            Outcome = WorkoutOutcome.Completed
        };
        _dbContext.GetCollection<WorkoutSessionRecord>(DatabaseConstants.WorkoutSessionsCollection).Insert(session);
        _dbContext.GetCollection<WorkoutLoadRecord>(DatabaseConstants.WorkoutLoadsCollection).Insert(new WorkoutLoadRecord
        {
            Id = session.Id,
            Date = session.Date,
            StartedAt = session.StartedAt,
            WorkoutId = session.WorkoutId,
            Sets =
            [
                new WorkoutLoadSet { ExerciseId = "barbell-squat", Number = 1, Amount = 10, WeightKg = 40 },
                new WorkoutLoadSet { ExerciseId = "barbell-squat", Number = 2, Amount = 9, WeightKg = 42.5 },
                new WorkoutLoadSet { ExerciseId = "barbell-row", Number = 1, Amount = 8, WeightKg = 30 }
            ]
        });
        // A session of the same day without a weight: its line stands alone.
        _dbContext.GetCollection<WorkoutSessionRecord>(DatabaseConstants.WorkoutSessionsCollection).Insert(new WorkoutSessionRecord
        {
            Date = new DateTime(2026, 12, 20),
            StartedAt = new DateTime(2026, 12, 20, 21, 0, 0),
            EndedAt = new DateTime(2026, 12, 20, 21, 8, 0),
            WorkoutId = "classic-circuit",
            ActiveSeconds = 470,
            ExercisesPlanned = 12,
            ExercisesDone = 12,
            Outcome = WorkoutOutcome.Completed
        });

        var md = await _service.BuildAsync(ExportFormat.Markdown);

        md.Should().Contain(
            ", 23:00, 15 of 15 exercises, Completed\n" +
            "  - " + WorkoutText.ExerciseName("barbell-squat") + ": 10 × 40 kg, 9 × 42.5 kg\n" +
            "  - " + WorkoutText.ExerciseName("barbell-row") + ": 8 × 30 kg\n" +
            "- 2026-12-20: ");
        md.Should().EndWith(", 7:50, 12 of 12 exercises, Completed\n\n");
    }

    [Fact]
    public async Task Markdown_ListsTheDaysOfTheProgressions_WithWhatEverySetWasAskedForAndWhatWasDone()
    {
        var pushUps = new ProgressionRun { ProgramId = ProgressionPrograms.PushUps, StartDate = new DateTime(2026, 12, 14) };
        var plank = new ProgressionRun { ProgramId = ProgressionPrograms.PlankHold, StartDate = new DateTime(2026, 12, 14) };
        var runs = _dbContext.GetCollection<ProgressionRun>(DatabaseConstants.ProgressionRunsCollection);
        runs.Insert(pushUps);
        runs.Insert(plank);

        var days = _dbContext.GetCollection<ProgressionDayRecord>(DatabaseConstants.ProgressionDaysCollection);
        days.Insert(new ProgressionDayRecord
        {
            RunId = pushUps.Id,
            Date = new DateTime(2026, 12, 16),
            StartedAt = new DateTime(2026, 12, 16, 8, 0, 0),
            EndedAt = new DateTime(2026, 12, 16, 8, 6, 0),
            Kind = ProgressionDayKind.Training,
            StepIndex = 0,
            ExerciseId = "knee-push-up",
            Sets =
            [
                new ProgressionSetResult { Planned = 6, Done = 6, RestSeconds = 60 },
                new ProgressionSetResult { Planned = 7, Done = 7, RestSeconds = 60 },
                new ProgressionSetResult { Planned = 6, Done = 9, Open = true }
            ]
        });
        // A test of a hold, the day before: seconds, and the step is reached. No session stands for it.
        days.Insert(new ProgressionDayRecord
        {
            RunId = plank.Id,
            Date = new DateTime(2026, 12, 15),
            StartedAt = new DateTime(2026, 12, 15, 8, 0, 0),
            EndedAt = new DateTime(2026, 12, 15, 8, 2, 0),
            Kind = ProgressionDayKind.Test,
            StepIndex = 1,
            ExerciseId = "plank",
            Sets = [new ProgressionSetResult { Planned = 120, Done = 125, Open = true }],
            StepReached = true
        });

        var md = await _service.BuildAsync(ExportFormat.Markdown);

        md.Should().NotContain("# Workouts", "neither day left a session here");
        md.Should().Contain("# Progressions\n\n- 2026-12-15: " + ProgressionText.Name(ProgressionPrograms.PlankHold) + ", ");
        md.Should().Contain(", Test, step 2: 125 of 120+ s, step reached\n");
        md.Should().EndWith(
            "- 2026-12-16: " + ProgressionText.Name(ProgressionPrograms.PushUps) + ", " + WorkoutText.ExerciseName("knee-push-up")
            + ", Training, step 1: 6 of 6, 7 of 7, 9 of 6+\n\n");
    }

    [Fact]
    public async Task Markdown_OmitsTheWorkoutsSectionWhenThereAreNone()
    {
        var md = await _service.BuildAsync(ExportFormat.Markdown);

        md.Should().NotContain("# Workouts");
        md.Should().NotContain("# Progressions");
    }

    [Fact]
    public async Task Markdown_OmitsTheCycleSectionWhenNothingIsLogged()
    {
        var md = await _service.BuildAsync(ExportFormat.Markdown);

        md.Should().NotContain("# Cycle");
    }

    [Fact]
    public async Task Markdown_HasDatedSectionAndFields()
    {
        var md = await _service.BuildAsync(ExportFormat.Markdown);

        md.Should().Contain("# Diary Export");
        md.Should().Contain("## 2026-01-10");
        md.Should().Contain("Mood: Happy");
        md.Should().Contain("Gratitude: Sunny morning");
    }

    [Fact]
    public async Task Markdown_IncludesTheAnsweredPromptAndItsQuestion()
    {
        var prompt = new GuidedPrompt { TextEn = "What went well?", TextUk = "Що вдалося?" };
        _dbContext.GetCollection<GuidedPrompt>(DatabaseConstants.GuidedPromptsCollection).Insert(prompt);

        var entries = _dbContext.GetCollection<DiaryEntry>(DatabaseConstants.EntriesCollection);
        var entry = entries.FindAll().First();
        entry.PromptResourceKey = prompt.Id.ToString();
        entry.PromptAnswer = "Finished the chapter";
        entries.Update(entry);

        var md = await _service.BuildAsync(ExportFormat.Markdown);

        // The answer is the user's own writing; exporting it without the question loses its meaning.
        md.Should().Contain("Finished the chapter");
        md.Should().MatchRegex("Prompt: (What went well\\?|Що вдалося\\?)");
    }

    [Fact]
    public async Task Markdown_OmitsAnUnansweredPrompt()
    {
        var entries = _dbContext.GetCollection<DiaryEntry>(DatabaseConstants.EntriesCollection);
        var entry = entries.FindAll().First();
        entry.PromptResourceKey = Guid.NewGuid().ToString();
        entries.Update(entry);

        var md = await _service.BuildAsync(ExportFormat.Markdown);

        // An unanswered question was picked by the app, not written by the user.
        md.Should().NotContain("Prompt:");
    }

    [Fact]
    public async Task Json_IncludesThePromptCollection()
    {
        _dbContext.GetCollection<GuidedPrompt>(DatabaseConstants.GuidedPromptsCollection)
            .Insert(new GuidedPrompt { TextEn = "my own question" });

        var json = await _service.BuildAsync(ExportFormat.Json);

        json.Should().Contain(DatabaseConstants.GuidedPromptsCollection);
        json.Should().Contain("my own question");
    }
}
