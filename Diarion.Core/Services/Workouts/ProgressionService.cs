using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Models.Workouts;
using Diarion.Services.Database;
using Diarion.Services.Store;
using LiteDB;

namespace Diarion.Services.Workouts;

public class ProgressionService : IProgressionService
{
    private readonly IDatabaseContext _dbContext;
    private readonly IAccessGuard _accessGuard;

    public ProgressionService(IDatabaseContext dbContext, IAccessGuard? accessGuard = null)
    {
        _dbContext = dbContext;
        _accessGuard = accessGuard ?? AccessGuard.Unrestricted;
    }

    private ILiteCollection<ProgressionRun> Runs =>
        _dbContext.GetCollection<ProgressionRun>(DatabaseConstants.ProgressionRunsCollection);

    private ILiteCollection<ProgressionDayRecord> Days =>
        _dbContext.GetCollection<ProgressionDayRecord>(DatabaseConstants.ProgressionDaysCollection);

    /// <summary>The module's records changed: the same word the sessions and the plans say.</summary>
    private static void Announce() => WeakReferenceMessenger.Default.Send(new WorkoutStoreChangedMessage());

    public Task<List<ProgressionStatus>> GetStatusesAsync() =>
        Task.Run(() =>
        {
            var runs = Runs.FindAll().ToList();
            return ProgressionPrograms.All.Select(program => Status(program, Latest(runs, program.Id))).ToList();
        });

    public Task<ProgressionStatus?> GetStatusAsync(string programId) =>
        Task.Run(() => ProgressionPrograms.Find(programId) is { } program ? Status(program) : null);

    public async Task<ProgressionStatus> StartAsync(string programId, DateTime today)
    {
        _accessGuard.EnsureWritable();
        var program = ProgressionPrograms.Find(programId)
            ?? throw new ArgumentException($"There is no program '{programId}'.", nameof(programId));

        var day = today.Date;
        var status = await Task.Run(() =>
        {
            var earlier = RunsOf(program);

            // One run of a program at a time: the one that is on ends where the new one begins.
            foreach (var run in earlier.Where(r => r.StoppedOn is null && Status(program, r).IsActive))
            {
                run.StoppedOn = day;
                Runs.Update(run);
            }

            var begun = new ProgressionRun { ProgramId = program.Id, StartDate = day };

            // The run begun last speaks for the program, and two begun on one day are told apart
            // by the instant alone: it is kept later than every earlier one, by more than the
            // millisecond the database rounds to.
            if (earlier.Count > 0)
            {
                var latest = earlier.Max(r => r.CreatedAt.ToUniversalTime()).AddMilliseconds(2);
                if (begun.CreatedAt < latest) begun.CreatedAt = latest;
            }

            Runs.Insert(begun);
            return ProgressionStatus.From(program, begun, []);
        });

        Announce();
        return status;
    }

    public async Task<ProgressionDayResult> RecordDayAsync(
        Guid runId,
        ProgressionDayPlan plan,
        IReadOnlyList<int> done,
        DateTimeOffset startedAt,
        DateTimeOffset endedAt)
    {
        _accessGuard.EnsureWritable();
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(done);

        var result = await Task.Run(() =>
        {
            var run = Runs.FindById(runId)
                ?? throw new InvalidOperationException($"There is no run {runId} of a program.");
            var program = ProgressionPrograms.Find(run.ProgramId)
                ?? throw new InvalidOperationException($"This build has no program '{run.ProgramId}'.");

            var status = Status(program, run);
            var day = ProgressionPlanner.Day(status, plan, done, startedAt, endedAt);
            if (day is null) return new ProgressionDayResult(status, null);

            Days.Insert(day);

            // Read back, so that the day in the answer is the one a later read gives: its instants
            // come from the database in local time.
            var after = Status(program, run);
            return new ProgressionDayResult(after, after.Days.FirstOrDefault(d => d.Id == day.Id));
        });

        if (result.Day is not null) Announce();
        return result;
    }

    public async Task<bool> LinkSessionAsync(Guid dayId, Guid sessionId)
    {
        _accessGuard.EnsureWritable();
        var linked = await Task.Run(() =>
        {
            var day = Days.FindById(dayId);
            if (day is null) return false;

            day.SessionId = sessionId;
            return Days.Update(day);
        });

        if (linked) Announce();
        return linked;
    }

    public async Task StopAsync(string programId, DateTime today)
    {
        _accessGuard.EnsureWritable();
        var day = today.Date;
        var stopped = await Task.Run(() =>
        {
            if (ProgressionPrograms.Find(programId) is not { } program) return false;

            var status = Status(program);
            if (!status.IsActive || status.Run is null) return false;

            status.Run.StoppedOn = day;
            return Runs.Update(status.Run);
        });

        if (stopped) Announce();
    }

    private ProgressionStatus Status(ProgressionProgram program) =>
        Status(program, Latest(RunsOf(program), program.Id));

    private ProgressionStatus Status(ProgressionProgram program, ProgressionRun? run)
    {
        if (run is null) return ProgressionStatus.From(program, null, []);

        var runId = run.Id;
        return ProgressionStatus.From(program, run, Days.Find(d => d.RunId == runId).ToList());
    }

    private List<ProgressionRun> RunsOf(ProgressionProgram program)
    {
        var id = program.Id;
        return Runs.Find(r => r.ProgramId == id).ToList();
    }

    /// <summary>The run of a program that speaks for it: the one begun last.</summary>
    private static ProgressionRun? Latest(IEnumerable<ProgressionRun> runs, string programId) =>
        runs.Where(r => r.ProgramId == programId)
            .OrderBy(r => r.StartDate).ThenBy(r => r.CreatedAt)
            .LastOrDefault();
}
