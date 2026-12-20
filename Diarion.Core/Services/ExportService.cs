using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Services.Database;
using Diarion.Services.Workouts;
using LiteDB;

namespace Diarion.Services;

/// <summary>
/// Produces open, portable exports of the local data — full JSON dump, finance CSV, and a diary
/// Markdown document — entirely on-device. The content builders are pure and unit-testable; only
/// <see cref="ExportAndShareAsync"/> touches the platform (temp file + share sheet).
/// </summary>
public class ExportService : IExportService
{
    private const string ExportPrefix = "DiarionExport_";

    private static readonly string[] AllCollections =
    {
        DatabaseConstants.EntriesCollection,
        DatabaseConstants.TodosCollection,
        DatabaseConstants.HabitDefinitionsCollection,
        DatabaseConstants.HarmfulHabitTrackersCollection,
        DatabaseConstants.ReadingTrackerBooksCollection,
        DatabaseConstants.HappyMomentsCollection,
        DatabaseConstants.GoodDeedsCollection,
        DatabaseConstants.ProfileCollection,
        DatabaseConstants.WishlistCollection,
        DatabaseConstants.FinanceCollection,
        DatabaseConstants.NotesCollection,
        DatabaseConstants.BudgetsCollection,
        DatabaseConstants.AccountsCollection,
        DatabaseConstants.TransfersCollection,
        DatabaseConstants.RecurringTransactionsCollection,
        DatabaseConstants.GuidedPromptsCollection,
        DatabaseConstants.CycleLogsCollection,
        DatabaseConstants.RecurringTasksCollection,
        DatabaseConstants.WorkoutSessionsCollection,
        DatabaseConstants.CustomWorkoutsCollection,
        DatabaseConstants.WorkoutPlanProgressCollection,
        DatabaseConstants.ProgressionRunsCollection,
        DatabaseConstants.ProgressionDaysCollection,
        DatabaseConstants.WorkoutLoadsCollection,
        DatabaseConstants.HealthDaysCollection,
        DatabaseConstants.BodyMeasurementsCollection,

        // The photos (spec 24, step E) are not here on purpose: this export is text, and a picture
        // as text is megabytes of letters nobody can open. The backup carries them.
    };

    private readonly IDatabaseContext _dbContext;
    private readonly IFileSystemService _fileSystem;
    private readonly IShareService _shareService;

    public ExportService(IDatabaseContext dbContext, IFileSystemService fileSystem, IShareService shareService)
    {
        _dbContext = dbContext;
        _fileSystem = fileSystem;
        _shareService = shareService;
    }

    public Task<string> BuildAsync(ExportFormat format) => format switch
    {
        ExportFormat.Csv => Task.Run(BuildFinanceCsv),
        ExportFormat.Markdown => Task.Run(BuildDiaryMarkdown),
        _ => Task.Run(BuildJson)
    };

    public async Task<bool> ExportAndShareAsync(ExportFormat format)
    {
        try
        {
            CleanupOldExports();

            var content = await BuildAsync(format);
            var ext = format switch
            {
                ExportFormat.Csv => "csv",
                ExportFormat.Markdown => "md",
                _ => "json"
            };

            var path = Path.Combine(_fileSystem.CacheDirectory, $"{ExportPrefix}{DateTime.Now:yyyyMMdd_HHmmss}.{ext}");
            await File.WriteAllTextAsync(path, content, new UTF8Encoding(false));

            await _shareService.ShareFileAsync("Diarion Export", path);

            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Export Error: {ex.Message}");
            return false;
        }
    }

    private string BuildJson()
    {
        var sb = new StringBuilder();
        sb.Append('{');
        for (int i = 0; i < AllCollections.Length; i++)
        {
            var name = AllCollections[i];
            var array = new BsonArray(_dbContext.GetCollection<BsonDocument>(name).FindAll());
            if (i > 0)
            {
                sb.Append(',');
            }
            sb.Append('"').Append(name).Append("\":").Append(JsonSerializer.Serialize(array));
        }
        sb.Append('}');
        return sb.ToString();
    }

    /// <summary>
    /// Recurring rules are deliberately absent. Their posted rows are already in the transactions block,
    /// which is the complete answer to "what happened to my money"; a block of rules would be a table of
    /// things that have not happened, in a file people sum in a spreadsheet.
    /// </summary>
    private string BuildFinanceCsv()
    {
        var accountNames = _dbContext.GetCollection<Account>(DatabaseConstants.AccountsCollection)
            .FindAll()
            .ToDictionary(a => a.Id, AccountLocalization.ResolveName);

        var sb = new StringBuilder();
        sb.Append("Date,Type,Account,Category,Amount,Note\n");

        var rows = _dbContext.GetCollection<FinanceTransaction>(DatabaseConstants.FinanceCollection)
            .FindAll()
            .OrderBy(t => t.Date);

        foreach (var t in rows)
        {
            sb.Append(t.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(',')
              .Append(t.Type).Append(',')
              .Append(Csv(AccountName(accountNames, t.AccountId))).Append(',')
              .Append(Csv(t.Category)).Append(',')
              .Append(t.Amount.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(Csv(t.Note)).Append('\n');
        }

        var transfers = _dbContext.GetCollection<Transfer>(DatabaseConstants.TransfersCollection)
            .FindAll()
            .OrderBy(t => t.Date)
            .ToList();

        if (transfers.Count > 0)
        {
            // Transfers are neither income nor expense, so they get their own block rather than a
            // third Type value that would break anything summing the first table.
            sb.Append("\nDate,From,To,Amount,Note\n");
            foreach (var t in transfers)
            {
                sb.Append(t.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(',')
                  .Append(Csv(AccountName(accountNames, t.FromAccountId))).Append(',')
                  .Append(Csv(AccountName(accountNames, t.ToAccountId))).Append(',')
                  .Append(t.Amount.ToString(CultureInfo.InvariantCulture)).Append(',')
                  .Append(Csv(t.Note)).Append('\n');
            }
        }

        return sb.ToString();
    }

    private static string AccountName(Dictionary<Guid, string> names, Guid? id) =>
        id is Guid key && names.TryGetValue(key, out var name) ? name : string.Empty;

    private string BuildDiaryMarkdown()
    {
        var sb = new StringBuilder();
        sb.Append("# Diary Export\n\n");

        var entries = _dbContext.GetCollection<DiaryEntry>(DatabaseConstants.EntriesCollection)
            .FindAll()
            .OrderBy(e => e.Date);

        var prompts = new PromptLibrary(
            _dbContext.GetCollection<GuidedPrompt>(DatabaseConstants.GuidedPromptsCollection).FindAll());

        foreach (var e in entries)
        {
            sb.Append("## ").Append(e.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('\n');
            if (e.Emotion != Emotion.None)
            {
                sb.Append("- Mood: ").Append(e.Emotion).Append('\n');
            }
            if (e.HourlyMood.Count > 0)
            {
                var hours = e.HourlyMood
                    .Where(h => h.Mood != Emotion.None)
                    .OrderBy(h => h.Hour)
                    .Select(h => $"{h.Hour:00}:00 {h.Mood}");
                sb.Append("- Mood by hour: ").Append(string.Join(", ", hours)).Append('\n');
            }
            if (e.SleepQuality > 0)
            {
                sb.Append("- Sleep quality: ").Append(e.SleepQuality).Append('/').Append(DiaryEntry.MaxRating).Append('\n');
            }
            AppendField(sb, "Gratitude", e.Gratitude);
            AppendField(sb, "Triggers", e.Triggers);
            AppendField(sb, "Soul food", e.SoulFood);
            AppendField(sb, "Support for others", e.SupportForOthers);
            // Only when answered: an unanswered question was picked by the app, not written by the user.
            if (!string.IsNullOrWhiteSpace(e.PromptAnswer))
            {
                AppendField(sb, "Prompt", PromptLocalization.ResolveText(prompts.Find(e.PromptResourceKey)));
                AppendField(sb, "Answer", e.PromptAnswer);
            }
            if (!string.IsNullOrWhiteSpace(e.Content))
            {
                sb.Append('\n').Append(e.Content.Trim()).Append('\n');
            }
            sb.Append('\n');
        }

        AppendCycleLog(sb);
        AppendWorkouts(sb);
        AppendProgressions(sb);

        return sb.ToString();
    }

    /// <summary>
    /// The cycle as its own section rather than a line under each day: a logged period day very often has
    /// no diary entry at all, and hanging it off the entries would drop exactly those days from the copy.
    ///
    /// Exported whenever rows exist, without consulting the gender gate. The gate hides the feature; it
    /// does not disown the data, and an export that quietly omits part of the database is not portable.
    /// This also keeps Markdown consistent with the JSON export, which carries `cycle_logs` unconditionally.
    /// </summary>
    private void AppendCycleLog(StringBuilder sb)
    {
        var logs = _dbContext.GetCollection<CycleLog>(DatabaseConstants.CycleLogsCollection)
            .FindAll()
            .OrderBy(l => l.Date)
            .ToList();

        if (logs.Count == 0) return;

        sb.Append("# Cycle\n\n");

        var history = CycleForecastCalculator.BuildHistory(
            logs.Where(l => !l.IsSymptomOnly).Select(l => l.Date).ToList());

        if (history.Episodes.Count > 0)
        {
            sb.Append("## Periods\n");
            CycleEpisode? previous = null;
            foreach (var episode in history.Episodes)
            {
                sb.Append("- ").Append(episode.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                  .Append(" — ").Append(episode.Length).Append(" day(s)");
                if (previous != null)
                {
                    sb.Append(", ").Append((episode.Start - previous.Start).Days).Append(" days since the previous start");
                }
                sb.Append('\n');
                previous = episode;
            }
            sb.Append('\n');
        }

        var withSymptoms = logs.Where(l => l.HasSymptoms).ToList();
        if (withSymptoms.Count > 0)
        {
            sb.Append("## Symptoms\n");
            foreach (var log in withSymptoms)
            {
                sb.Append("- ").Append(log.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                  .Append(": ").Append(string.Join(", ", log.Symptoms)).Append('\n');
            }
            sb.Append('\n');
        }
    }

    /// <summary>
    /// The workouts as their own section, for the reason the cycle has one: a day with a workout
    /// very often has no diary entry, and a line under the entries would drop exactly those days
    /// (spec 22, AC5). Every session is listed, one broken off too: it is part of the diary, and
    /// its line says how it ended. A shipped workout is named in the app's language, a built one
    /// by the name it had that day. A session done with weights lists them under its line.
    /// </summary>
    private void AppendWorkouts(StringBuilder sb)
    {
        var sessions = _dbContext.GetCollection<WorkoutSessionRecord>(DatabaseConstants.WorkoutSessionsCollection)
            .FindAll()
            .OrderBy(s => s.StartedAt)
            .ToList();

        if (sessions.Count == 0) return;

        var loads = _dbContext.GetCollection<WorkoutLoadRecord>(DatabaseConstants.WorkoutLoadsCollection)
            .FindAll()
            .ToDictionary(load => load.Id);

        sb.Append("# Workouts\n\n");
        foreach (var session in sessions)
        {
            sb.Append("- ").Append(session.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
              .Append(": ").Append(WorkoutText.SessionName(session).Replace("\r", " ").Replace("\n", " ").Trim())
              .Append(", ").Append(WorkoutText.Clock(session.ActiveSeconds))
              .Append(", ").Append(session.ExercisesDone).Append(" of ").Append(session.ExercisesPlanned).Append(" exercises")
              .Append(", ").Append(session.Outcome);
            if (session.Rating != WorkoutRating.None)
            {
                sb.Append(", ").Append(session.Rating);
            }

            // What the watch measured (spec 22, AC9); a session done on the phone has neither.
            if (session.AverageHeartRate is { } beats)
            {
                sb.Append(", ").Append(beats.ToString(CultureInfo.InvariantCulture)).Append(" bpm");
            }

            if (session.ActiveCalories is { } calories)
            {
                sb.Append(", ").Append(Math.Round(calories).ToString(CultureInfo.InvariantCulture)).Append(" kcal");
            }

            sb.Append('\n');

            if (loads.TryGetValue(session.Id, out var load))
            {
                AppendLoads(sb, load);
            }
        }

        sb.Append('\n');
    }

    /// <summary>
    /// The weights of a session by sets (spec 22, R19), a line per exercise under the session's
    /// own: "10 × 40 kg" is ten repetitions with forty kilograms, which is the weight of one
    /// dumbbell or of the whole barbell with its bar.
    /// </summary>
    private static void AppendLoads(StringBuilder sb, WorkoutLoadRecord load)
    {
        foreach (var exercise in WorkoutLoads.Exercises(load))
        {
            var name = OneLine(WorkoutText.ExerciseName(exercise.ExerciseId));
            sb.Append("  - ").Append(name.Length > 0 ? name : exercise.ExerciseId).Append(": ")
              .Append(string.Join(", ", exercise.Sets.Select(set =>
                  set.Amount.ToString(CultureInfo.InvariantCulture) + " × "
                  + set.WeightKg.ToString("0.##", CultureInfo.InvariantCulture) + " kg")))
              .Append('\n');
        }
    }

    /// <summary>
    /// The days of the programs to a result (spec 22, R18) as their own section: a day says more
    /// than the session it left among the workouts (what every set was asked for and what was
    /// done: "9 of 6+" is nine in a set of six or more), and a day whose session was deleted is
    /// still a day of its run. The numbers of a hold are seconds, and say so.
    /// </summary>
    private void AppendProgressions(StringBuilder sb)
    {
        var days = _dbContext.GetCollection<ProgressionDayRecord>(DatabaseConstants.ProgressionDaysCollection)
            .FindAll()
            .OrderBy(d => d.StartedAt)
            .ToList();

        if (days.Count == 0) return;

        var programs = _dbContext.GetCollection<ProgressionRun>(DatabaseConstants.ProgressionRunsCollection)
            .FindAll()
            .ToDictionary(run => run.Id, run => run.ProgramId);

        sb.Append("# Progressions\n\n");
        foreach (var day in days)
        {
            var programId = programs.GetValueOrDefault(day.RunId);
            var program = OneLine(ProgressionText.Name(programId));
            var exercise = OneLine(WorkoutText.ExerciseName(day.ExerciseId));

            sb.Append("- ").Append(day.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(": ");
            if (program.Length > 0) sb.Append(program).Append(", ");
            if (exercise.Length > 0 && exercise != program) sb.Append(exercise).Append(", ");

            sb.Append(day.Kind)
              .Append(", step ").Append((day.StepIndex + 1).ToString(CultureInfo.InvariantCulture)).Append(": ");
            if (day.Sets.Count == 0)
            {
                sb.Append("no set done");
            }
            else
            {
                sb.Append(string.Join(", ", day.Sets.Select(set =>
                    set.Done.ToString(CultureInfo.InvariantCulture) + " of "
                    + set.Planned.ToString(CultureInfo.InvariantCulture) + (set.Open ? "+" : string.Empty))));
                if (ProgressionPrograms.Find(programId)?.Unit == ProgressionUnit.Seconds) sb.Append(" s");
            }

            if (day.StepReached) sb.Append(", step reached");
            sb.Append('\n');
        }

        sb.Append('\n');
    }

    private static string OneLine(string? value) =>
        (value ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();

    private static void AppendField(StringBuilder sb, string label, string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            sb.Append("- ").Append(label).Append(": ")
              .Append(value.Replace("\r", " ").Replace("\n", " ").Trim()).Append('\n');
        }
    }

    private static string Csv(string value)
    {
        value ??= string.Empty;
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
        {
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
        return value;
    }

    private void CleanupOldExports()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_fileSystem.CacheDirectory, $"{ExportPrefix}*"))
            {
                try { File.Delete(file); } catch { /* best-effort */ }
            }
        }
        catch
        {
            // Best-effort hygiene.
        }
    }
}
