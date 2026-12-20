using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Models.Workouts;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Workouts;
using FluentAssertions;
using LiteDB;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The runs of the programs to a result in the diary (spec 22, R18): two collections,
/// <c>progression_runs</c> and <c>progression_days</c>, added beside everything that was there.
/// </summary>
public class ProgressionServiceTests : IDisposable
{
    private static readonly DateTime Monday = new(2026, 12, 7);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "diarion_progression_" + Guid.NewGuid().ToString("N"));
    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly ProgressionService _service;

    public ProgressionServiceTests()
    {
        Directory.CreateDirectory(_dir);
        _service = new ProgressionService(_db);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch { /* best-effort */ }
    }

    private sealed class FixedKey : IEncryptionKeyProvider
    {
        public string GetOrCreateKey() => "progression-test-key";
    }

    private sealed class Listener
    {
        public int Heard { get; private set; }

        public Listener() =>
            WeakReferenceMessenger.Default.Register<Listener, WorkoutStoreChangedMessage>(this, static (self, _) => self.Heard++);

        public void Leave() => WeakReferenceMessenger.Default.UnregisterAll(this);
    }

    private static DateTimeOffset Evening(DateTime day) =>
        new(DateTime.SpecifyKind(day.Date.AddHours(19), DateTimeKind.Local));

    /// <summary>The day that is due, done on <paramref name="day"/>: closed sets in full, the open one as given.</summary>
    private static async Task<ProgressionDayResult> Do(IProgressionService service, ProgressionStatus status, DateTime day, int open)
    {
        var plan = ProgressionPlanner.Plan(status)!;
        var done = plan.Sets.Select(set => set.Open ? open : set.Planned).ToList();
        return await service.RecordDayAsync(status.Run!.Id, plan, done, Evening(day), Evening(day).AddMinutes(9));
    }

    private Task<ProgressionDayResult> Do(ProgressionStatus status, DateTime day, int open) => Do(_service, status, day, open);

    // ---- Reading -------------------------------------------------------------

    [Fact]
    public async Task ADiaryWithNoRun_ShowsEveryProgram_NotBegun()
    {
        var statuses = await _service.GetStatusesAsync();

        statuses.Select(status => status.Program.Id).Should().Equal(ProgressionPrograms.All.Select(program => program.Id));
        statuses.Should().OnlyContain(status => status.Run == null && !status.IsActive && !status.IsCompleted);
        (await _service.GetStatusAsync("no-such-program")).Should().BeNull();
    }

    // ---- A run ---------------------------------------------------------------

    [Fact]
    public async Task ARun_IsBegun_Tested_AndTrained_AndReadsBackAsItWasDone()
    {
        var begun = await _service.StartAsync(ProgressionPrograms.PushUps, Monday.AddHours(8));

        begun.IsActive.Should().BeTrue();
        begun.Run!.StartDate.Should().Be(Monday);
        begun.Days.Should().BeEmpty();
        begun.NextDate(Monday).Should().Be(Monday);

        var tested = await Do(begun, Monday, 10);

        tested.Day.Should().NotBeNull();
        tested.Day!.Kind.Should().Be(ProgressionDayKind.Test);
        tested.Day.Date.Should().Be(Monday);
        tested.Day.ExerciseId.Should().Be("push-up");
        tested.Day.StepIndex.Should().Be(2);
        tested.Day.LevelBefore.Should().BeNull();
        tested.Day.LevelAfter.Should().Be(10);
        tested.Day.StepAfter.Should().Be(3);
        tested.Day.StepReached.Should().BeTrue();
        tested.Day.SessionId.Should().BeNull();
        var set = tested.Day.Sets.Should().ContainSingle().Subject;
        (set.Planned, set.Done, set.Open, set.RestSeconds).Should().Be((0, 10, true, 0));
        tested.Status.Level.Should().Be(10);
        tested.Status.NextDate(Monday).Should().Be(Monday.AddDays(2));

        var trained = await Do(tested.Status, Monday.AddDays(2), 9);

        trained.Day!.Kind.Should().Be(ProgressionDayKind.Training);
        trained.Day.Sets.Select(s => s.Planned).Should().Equal(6, 7, 6, 5, 6);
        trained.Day.Sets.Select(s => s.Done).Should().Equal(6, 7, 6, 5, 9);
        trained.Day.Sets.Select(s => s.RestSeconds).Should().Equal(60, 60, 60, 60, 0);
        trained.Day.LevelBefore.Should().Be(10);
        trained.Day.LevelAfter.Should().Be(12);

        // A fresh read gives the same: nothing of it lived in the service.
        var read = (await new ProgressionService(_db).GetStatusAsync(ProgressionPrograms.PushUps))!;
        read.Run!.Id.Should().Be(begun.Run.Id);
        read.Days.Select(day => day.Id).Should().Equal(tested.Day.Id, trained.Day.Id);
        read.Days[0].StartedAt.ToUniversalTime().Should().Be(Evening(Monday).UtcDateTime);
        read.Days[1].EndedAt.ToUniversalTime().Should().Be(Evening(Monday.AddDays(2)).AddMinutes(9).UtcDateTime);
        read.Level.Should().Be(12);
        read.StepIndex.Should().Be(3);
        read.TrainingDaysSinceTest.Should().Be(1);
        read.Best.Should().Be(10);
        read.IsDueOn(Monday.AddDays(4)).Should().BeTrue();

        // The other programs know nothing of it.
        (await _service.GetStatusesAsync()).Where(status => status.Run != null)
            .Should().ContainSingle().Which.Program.Id.Should().Be(ProgressionPrograms.PushUps);
    }

    [Fact]
    public async Task ADayStartedBeforeMidnight_BelongsToTheDayItStartedOn()
    {
        var begun = await _service.StartAsync(ProgressionPrograms.Abs, Monday);
        var plan = ProgressionPlanner.Plan(begun)!;
        var late = new DateTimeOffset(DateTime.SpecifyKind(Monday.AddHours(23).AddMinutes(58), DateTimeKind.Local));

        var result = await _service.RecordDayAsync(begun.Run!.Id, plan, [30], late, late.AddMinutes(5));

        result.Day!.Date.Should().Be(Monday);
    }

    [Fact]
    public async Task NothingIsWritten_WhenNoSetWasDone_OrThePlanIsOfAnotherStep()
    {
        var begun = await _service.StartAsync(ProgressionPrograms.Squats, Monday);
        var plan = ProgressionPlanner.Plan(begun)!;

        var none = await _service.RecordDayAsync(begun.Run!.Id, plan, [], Evening(Monday), Evening(Monday));
        var stale = await _service.RecordDayAsync(begun.Run.Id, plan with { StepIndex = 2 }, [40], Evening(Monday), Evening(Monday));

        none.Day.Should().BeNull();
        stale.Day.Should().BeNull();
        stale.Status.Days.Should().BeEmpty();
        _db.GetCollection<ProgressionDayRecord>(DatabaseConstants.ProgressionDaysCollection).Count().Should().Be(0);
    }

    [Fact]
    public async Task ADayOfARunThatDoesNotExist_IsAnError()
    {
        var begun = await _service.StartAsync(ProgressionPrograms.Squats, Monday);
        var plan = ProgressionPlanner.Plan(begun)!;

        await FluentActions.Awaiting(() => _service.RecordDayAsync(Guid.NewGuid(), plan, [10], Evening(Monday), Evening(Monday)))
            .Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Awaiting(() => _service.StartAsync("no-such-program", Monday))
            .Should().ThrowAsync<ArgumentException>();
    }

    // ---- Leaving and beginning anew ------------------------------------------

    [Fact]
    public async Task AProgramThatWasLeft_KeepsItsDays_AndTakesNoMore()
    {
        var begun = await _service.StartAsync(ProgressionPrograms.Abs, Monday);
        var tested = await Do(begun, Monday, 25);

        await _service.StopAsync(ProgressionPrograms.Abs, Monday.AddDays(3));

        var left = (await _service.GetStatusAsync(ProgressionPrograms.Abs))!;
        left.IsActive.Should().BeFalse();
        left.IsCompleted.Should().BeFalse();
        left.Run!.StoppedOn.Should().Be(Monday.AddDays(3));
        left.Days.Should().ContainSingle();
        left.Level.Should().Be(25);
        left.NextDate(Monday.AddDays(3)).Should().BeNull();

        // A day that was on the screen when the program was left goes nowhere.
        var late = await Do(tested.Status, Monday.AddDays(3), 20);
        late.Day.Should().BeNull();
        (await _service.GetStatusAsync(ProgressionPrograms.Abs))!.Days.Should().ContainSingle();

        // Leaving twice, or leaving what was never begun, changes nothing.
        await _service.StopAsync(ProgressionPrograms.Abs, Monday.AddDays(5));
        await _service.StopAsync(ProgressionPrograms.Squats, Monday.AddDays(5));
        await _service.StopAsync("no-such-program", Monday.AddDays(5));
        (await _service.GetStatusAsync(ProgressionPrograms.Abs))!.Run!.StoppedOn.Should().Be(Monday.AddDays(3));
        (await _service.GetStatusAsync(ProgressionPrograms.Squats))!.Run.Should().BeNull();
    }

    [Fact]
    public async Task BeginningAnew_EndsTheRunThatWasOn_AndTheNewOneSpeaksForTheProgram()
    {
        var first = await _service.StartAsync(ProgressionPrograms.PlankHold, Monday);
        await Do(first, Monday, 45);

        // The same day, at once: the two runs are told apart all the same.
        var second = await _service.StartAsync(ProgressionPrograms.PlankHold, Monday);

        second.Run!.Id.Should().NotBe(first.Run!.Id);
        second.Days.Should().BeEmpty();
        second.Level.Should().BeNull();

        var read = (await _service.GetStatusAsync(ProgressionPrograms.PlankHold))!;
        read.Run!.Id.Should().Be(second.Run.Id);
        read.IsActive.Should().BeTrue();
        read.Days.Should().BeEmpty();
        (await _service.GetStatusesAsync()).Single(status => status.Program.Id == ProgressionPrograms.PlankHold)
            .Run!.Id.Should().Be(second.Run.Id);

        var runs = _db.GetCollection<ProgressionRun>(DatabaseConstants.ProgressionRunsCollection).FindAll().ToList();
        runs.Should().HaveCount(2);
        runs.Single(run => run.Id == first.Run.Id).StoppedOn.Should().Be(Monday);
        // What was done in the earlier run stays in the diary.
        _db.GetCollection<ProgressionDayRecord>(DatabaseConstants.ProgressionDaysCollection).Count().Should().Be(1);
    }

    [Fact]
    public async Task AProgramClimbedToTheTop_IsOver_AndMayBeBegunAgain()
    {
        var begun = await _service.StartAsync(ProgressionPrograms.Squats, Monday);

        var top = await Do(begun, Monday, 120);

        top.Status.IsCompleted.Should().BeTrue();
        top.Status.IsActive.Should().BeFalse();
        top.Status.CompletedOn.Should().Be(Monday);
        top.Status.Run!.StoppedOn.Should().BeNull("a program done to its top was not left");

        var again = await _service.StartAsync(ProgressionPrograms.Squats, Monday.AddDays(30));

        again.IsActive.Should().BeTrue();
        // The run that came to the top keeps saying so: it is not marked as left.
        _db.GetCollection<ProgressionRun>(DatabaseConstants.ProgressionRunsCollection)
            .FindById(begun.Run!.Id).StoppedOn.Should().BeNull();
    }

    [Fact]
    public async Task ADay_IsTiedToTheSessionItLeft()
    {
        var begun = await _service.StartAsync(ProgressionPrograms.Abs, Monday);
        var tested = await Do(begun, Monday, 22);
        var session = Guid.NewGuid();

        (await _service.LinkSessionAsync(tested.Day!.Id, session)).Should().BeTrue();
        (await _service.LinkSessionAsync(Guid.NewGuid(), session)).Should().BeFalse();

        (await _service.GetStatusAsync(ProgressionPrograms.Abs))!.Days.Single().SessionId.Should().Be(session);
    }

    // ---- The word that the records changed ------------------------------------

    [Fact]
    public async Task EveryWrite_SaysTheRecordsChanged_AndWhatWritesNothingSaysNothing()
    {
        var listener = new Listener();
        try
        {
            var begun = await _service.StartAsync(ProgressionPrograms.Abs, Monday);
            listener.Heard.Should().Be(1, "a run begun");

            var tested = await Do(begun, Monday, 22);
            listener.Heard.Should().Be(2, "a day done");

            await _service.LinkSessionAsync(tested.Day!.Id, Guid.NewGuid());
            listener.Heard.Should().Be(3, "a day tied to its session");

            await _service.RecordDayAsync(begun.Run!.Id, ProgressionPlanner.Plan(tested.Status)!, [], Evening(Monday), Evening(Monday));
            await _service.GetStatusesAsync();
            await _service.GetStatusAsync(ProgressionPrograms.Abs);
            await _service.LinkSessionAsync(Guid.NewGuid(), Guid.NewGuid());
            await _service.StopAsync(ProgressionPrograms.Squats, Monday);
            listener.Heard.Should().Be(3, "a read, a day with no set done and a program that was not on write nothing");

            await _service.StopAsync(ProgressionPrograms.Abs, Monday);
            listener.Heard.Should().Be(4, "a program left");
        }
        finally
        {
            listener.Leave();
        }
    }

    // ---- The collections travel with the diary --------------------------------

    [Fact]
    public void TheSchema_ListsTheTwoCollections()
    {
        DatabaseSchema.Collections.Should().Contain(new[]
        {
            new DatabaseSchema.Collection("progression_runs", typeof(ProgressionRun)),
            new DatabaseSchema.Collection("progression_days", typeof(ProgressionDayRecord))
        });
    }

    [Fact]
    public async Task TheJsonExport_CarriesTheRunsAndTheirDays()
    {
        var begun = await _service.StartAsync(ProgressionPrograms.PlankHold, Monday);
        await Do(begun, Monday, 45);

        var json = await new ExportService(_db, new Mock<IFileSystemService>().Object, new Mock<IShareService>().Object)
            .BuildAsync(ExportFormat.Json);

        json.Should().Contain("\"progression_runs\"").And.Contain("plank-hold");
        json.Should().Contain("\"progression_days\"").And.Contain(begun.Run!.Id.ToString());
    }

    [Fact]
    public async Task TheBackupCopy_CarriesThem_AndTheyReadBackFromIt()
    {
        var copy = Path.Combine(_dir, "copy.db");
        Guid runId;
        using (var db = new DatabaseContext(Path.Combine(_dir, "diary.db"), keyProvider: new FixedKey()))
        {
            var service = new ProgressionService(db);
            var begun = await service.StartAsync(ProgressionPrograms.PushUps, Monday);
            runId = begun.Run!.Id;
            var tested = await Do(service, begun, Monday, 10);
            await Do(service, tested.Status, Monday.AddDays(2), 8);

            // The same call the backup and the scheduled copy make.
            db.ExportTo(copy, "backup-key");
        }

        var candidate = Path.Combine(_dir, "candidate.db");
        using (var exported = new LiteDatabase(new ConnectionString { Filename = copy, Password = "backup-key" }))
        {
            exported.GetCollectionNames().Should().Contain(new[]
            {
                DatabaseConstants.ProgressionRunsCollection,
                DatabaseConstants.ProgressionDaysCollection
            });

            // Re-keyed for the device, as a restore does before it swaps the file in.
            using var rekeyed = new LiteDatabase(new ConnectionString { Filename = candidate, Password = new FixedKey().GetOrCreateKey() });
            EncryptedLiteDatabaseFactory.CopyAllCollections(exported, rekeyed);
        }

        using var restored = new DatabaseContext(Path.Combine(_dir, "restored.db"), keyProvider: new FixedKey());
        restored.ReplaceDatabaseFile(candidate);

        var read = (await new ProgressionService(restored).GetStatusAsync(ProgressionPrograms.PushUps))!;
        read.Run!.Id.Should().Be(runId);
        read.IsActive.Should().BeTrue();
        read.Days.Should().HaveCount(2);
        read.Days[0].Date.Should().Be(Monday);
        read.Days[1].Sets.Select(set => set.Done).Should().Equal(6, 7, 6, 5, 8);
        read.Level.Should().Be(11);
        read.NextDate(Monday).Should().Be(Monday.AddDays(4));
    }

    // ---- The person's own goal ----------------------------------------------

    [Fact]
    public async Task AnOwnGoal_IsKeptWithTheRun_AndBeginsAProgramThatWasNotBegun()
    {
        var listener = new Listener();
        try
        {
            var status = await _service.SetGoalAsync(ProgressionPrograms.PushUps, 35, Monday);

            status.IsActive.Should().BeTrue("a program never begun is begun with the goal");
            status.Run!.Goal.Should().Be(35);
            status.Program.Goal.Should().Be(35);
            listener.Heard.Should().Be(1);

            // The goal is the person's for the program: read again, and kept when it is begun anew.
            (await _service.GetStatusAsync(ProgressionPrograms.PushUps))!.Program.Goal.Should().Be(35);
            (await _service.GetStatusesAsync())[0].Program.Goal.Should().Be(35);
            var anew = await _service.StartAsync(ProgressionPrograms.PushUps, Monday.AddDays(1));
            anew.Run!.Id.Should().NotBe(status.Run.Id);
            anew.Program.Goal.Should().Be(35);

            // Changed in the run that is on; the program's own goal takes the person's away.
            var changed = await _service.SetGoalAsync(ProgressionPrograms.PushUps, 60, Monday.AddDays(1));
            changed.Run!.Id.Should().Be(anew.Run.Id);
            changed.Program.Goal.Should().Be(60);
            var own = await _service.SetGoalAsync(ProgressionPrograms.PushUps, 50, Monday.AddDays(1));
            own.Run!.Id.Should().Be(anew.Run.Id);
            own.Run.Goal.Should().BeNull();
            own.Program.Should().BeSameAs(ProgressionPrograms.Find(ProgressionPrograms.PushUps));

            // The other programs know nothing of it.
            (await _service.GetStatusAsync(ProgressionPrograms.Abs))!.Run.Should().BeNull();
        }
        finally
        {
            listener.Leave();
        }
    }

    [Fact]
    public async Task AChangedGoal_KeepsTheDaysAndWhatWasReached()
    {
        var begun = await _service.StartAsync(ProgressionPrograms.PushUps, Monday);
        var tested = (await Do(begun, Monday, 25)).Status; // ten and twenty reached, thirty in hand
        tested.Step!.Target.Should().Be(30);

        var changed = await _service.SetGoalAsync(ProgressionPrograms.PushUps, 28, Monday);

        changed.Run!.Id.Should().Be(begun.Run!.Id);
        changed.Days.Should().HaveCount(1);
        changed.Step!.Target.Should().Be(28);
        changed.Level.Should().Be(25);

        // The next day is planned and written against the ladder of the goal.
        var day = await Do(changed, Monday.AddDays(2), 20);
        day.Day.Should().NotBeNull();
        day.Day!.ReachedAfter.Should().Be(20);
        day.Status.Step!.Target.Should().Be(28);
        day.Status.Level.Should().Be(28, "five over the least: three more");

        // A program that was left has no run to keep a goal in: it is begun with the new one.
        await _service.StopAsync(ProgressionPrograms.PushUps, Monday.AddDays(2));
        var again = await _service.SetGoalAsync(ProgressionPrograms.PushUps, 40, Monday.AddDays(3));
        again.IsActive.Should().BeTrue();
        again.Run!.Id.Should().NotBe(begun.Run.Id);
        again.Days.Should().BeEmpty();
        again.Program.Goal.Should().Be(40);
    }
}
