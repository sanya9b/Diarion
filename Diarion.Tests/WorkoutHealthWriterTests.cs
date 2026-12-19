using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Diarion.Models.Workouts;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The phone's workouts on their way to Apple Health (spec 22, R16): nothing before the person's
/// yes, the session that ended before the yes written with it, one writing for one session, and
/// the watch's sessions left to the watch. A real profile in memory gives the weight.
/// </summary>
public class WorkoutHealthWriterTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 12, 20, 7, 30, 0, DateTimeKind.Utc);

    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly ProfileService _profiles;
    private readonly WrittenDownHealth _health = new();
    private readonly InMemoryWorkoutHealthConsentStore _consent = new();
    private readonly WorkoutHealthWriter _writer;

    public WorkoutHealthWriterTests()
    {
        _profiles = new ProfileService(_db);
        _writer = new WorkoutHealthWriter(_health, _consent, _profiles);
    }

    public void Dispose() => _db.Dispose();

    private static WorkoutSessionRecord Session(
        WorkoutSource source = WorkoutSource.Phone, int exercisesDone = 12, WorkoutLevel level = WorkoutLevel.Intermediate) => new()
    {
        Date = Start,
        StartedAt = Start,
        EndedAt = Start.AddSeconds(540),
        WorkoutId = "classic-circuit",
        Level = level,
        PlannedSeconds = 480,
        ActiveSeconds = 480,
        ExercisesPlanned = 12,
        ExercisesDone = exercisesDone,
        Outcome = WorkoutOutcome.Completed,
        Source = source
    };

    private void TheSystemAllows()
    {
        _consent.Consent = WorkoutHealthConsent.Allowed;
        _health.WriteAccess = HealthWriteAccess.Allowed;
    }

    // ---- Where it stands ---------------------------------------------------------

    [Fact]
    public void WhereThereIsNoHealth_ThereIsNothingToSay()
    {
        _health.IsAvailable = false;
        _consent.Consent = WorkoutHealthConsent.Allowed;

        _writer.Status.Should().Be(WorkoutHealthStatus.Unavailable);
    }

    [Theory]
    [InlineData(WorkoutHealthConsent.NotAsked, HealthWriteAccess.NotAsked, WorkoutHealthStatus.Offered)]
    [InlineData(WorkoutHealthConsent.Declined, HealthWriteAccess.Allowed, WorkoutHealthStatus.Off)]
    [InlineData(WorkoutHealthConsent.Allowed, HealthWriteAccess.Allowed, WorkoutHealthStatus.On)]
    [InlineData(WorkoutHealthConsent.Allowed, HealthWriteAccess.Denied, WorkoutHealthStatus.Refused)]
    // A yes that came with a restored phone, whose system was never asked: it is asked.
    [InlineData(WorkoutHealthConsent.Allowed, HealthWriteAccess.NotAsked, WorkoutHealthStatus.Offered)]
    public void TheStatus_IsThePersonsWordAndTheSystemsTogether(
        WorkoutHealthConsent said, HealthWriteAccess system, WorkoutHealthStatus expected)
    {
        _consent.Consent = said;
        _health.WriteAccess = system;

        _writer.Status.Should().Be(expected);
    }

    // ---- Writing -----------------------------------------------------------------

    [Fact]
    public async Task ASessionDoneOnThePhone_GoesToHealth_WithItsTimesItsPausesAndAnEstimate()
    {
        TheSystemAllows();
        var profile = await _profiles.GetUserProfileAsync();
        profile.Weight = 80;
        await _profiles.SaveUserProfileAsync(profile);
        var session = Session();
        var pause = new WorkoutPause(new DateTimeOffset(Start.AddSeconds(100)), new DateTimeOffset(Start.AddSeconds(160)));

        var written = await _writer.WriteAsync(session, [pause]);

        written.Should().BeTrue();
        var workout = _health.Saved.Should().ContainSingle().Subject;
        workout.Id.Should().Be(session.Id);
        workout.StartedAt.Should().Be(new DateTimeOffset(Start));
        workout.EndedAt.Should().Be(new DateTimeOffset(Start.AddSeconds(540)));
        workout.Pauses.Should().Equal(pause);
        // 4.5 x 80 kg x 480 s / 3600.
        workout.ActiveKilocalories.Should().Be(48);
        _writer.EntryOf(session.Id).Should().Be(new WorkoutHealthEntry(session.Id, 48));
    }

    [Fact]
    public async Task ARecordReadBackFromTheDiary_InLocalTime_IsWrittenAtTheSameInstants()
    {
        TheSystemAllows();
        var session = Session();
        session.StartedAt = Start.ToLocalTime();
        session.EndedAt = Start.AddSeconds(540).ToLocalTime();

        await _writer.WriteAsync(session);

        _health.Saved.Should().ContainSingle().Which.StartedAt.UtcDateTime.Should().Be(Start);
    }

    [Fact]
    public async Task TheSameSession_IsWrittenOnce()
    {
        TheSystemAllows();
        var session = Session();

        (await _writer.WriteAsync(session)).Should().BeTrue();
        (await _writer.WriteAsync(session)).Should().BeTrue("Health holds it");

        _health.Saved.Should().ContainSingle();
    }

    [Fact]
    public async Task ASessionDoneOnTheWatch_IsTheWatchsToWrite()
    {
        TheSystemAllows();

        (await _writer.WriteAsync(Session(WorkoutSource.Watch))).Should().BeFalse();

        _health.Saved.Should().BeEmpty();
    }

    [Fact]
    public async Task ASessionWithNoExerciseDoneToItsEnd_IsNotAWorkout()
    {
        TheSystemAllows();

        (await _writer.WriteAsync(Session(exercisesDone: 0))).Should().BeFalse();

        _health.Saved.Should().BeEmpty();
    }

    [Theory]
    [InlineData(WorkoutHealthConsent.Declined, HealthWriteAccess.Allowed)]
    [InlineData(WorkoutHealthConsent.Allowed, HealthWriteAccess.Denied)]
    public async Task WithoutTheYesOfBoth_NothingIsWritten_AndNothingWaits(WorkoutHealthConsent said, HealthWriteAccess system)
    {
        _consent.Consent = said;
        _health.WriteAccess = system;

        (await _writer.WriteAsync(Session())).Should().BeFalse();
        _health.WriteAccess = HealthWriteAccess.Allowed;
        _health.AnswerOfTheSheet = HealthWriteAccess.Allowed;
        await _writer.EnableAsync();

        _health.Saved.Should().BeEmpty("a no was a no for that session");
    }

    [Fact]
    public async Task AHealthThatFails_IsSurvived_AndTheSessionIsNotCountedAsWritten()
    {
        TheSystemAllows();
        _health.Fails = true;
        var session = Session();

        (await _writer.WriteAsync(session)).Should().BeFalse();

        _writer.EntryOf(session.Id).Should().BeNull();
    }

    [Fact]
    public async Task AHealthThatSaysNoToTheWorkout_IsNotCountedAsWritten()
    {
        TheSystemAllows();
        _health.Takes = false;
        var session = Session();

        (await _writer.WriteAsync(session)).Should().BeFalse();

        _writer.EntryOf(session.Id).Should().BeNull();
    }

    // ---- The first time: the session waits for the answer -------------------------

    [Fact]
    public async Task BeforeAnybodyAnswered_TheSessionWaits_AndIsWrittenWithTheYes()
    {
        var session = Session();
        var told = 0;
        _writer.Changed += (_, _) => told++;

        (await _writer.WriteAsync(session)).Should().BeFalse();
        _health.Saved.Should().BeEmpty("nothing is written before the person's yes");
        _health.Asked.Should().Be(0, "and the system is not asked behind their back");

        (await _writer.EnableAsync()).Should().BeTrue();

        _health.Asked.Should().Be(1);
        _consent.Consent.Should().Be(WorkoutHealthConsent.Allowed);
        _writer.Status.Should().Be(WorkoutHealthStatus.On);
        _health.Saved.Should().ContainSingle().Which.Id.Should().Be(session.Id);
        _writer.EntryOf(session.Id).Should().NotBeNull();
        told.Should().Be(1);
    }

    [Fact]
    public async Task OnlyTheLatestSessionWaits()
    {
        var earlier = Session();
        var later = Session();
        await _writer.WriteAsync(earlier);
        await _writer.WriteAsync(later);

        await _writer.EnableAsync();

        _health.Saved.Should().ContainSingle().Which.Id.Should().Be(later.Id);
    }

    [Fact]
    public async Task ANoOnTheSystemsSheet_LeavesTheSwitchOnAndRefused_AndNothingWritten()
    {
        _health.AnswerOfTheSheet = HealthWriteAccess.Denied;
        await _writer.WriteAsync(Session());

        (await _writer.EnableAsync()).Should().BeTrue("the sheet was dealt with");

        _writer.Status.Should().Be(WorkoutHealthStatus.Refused);
        _health.Saved.Should().BeEmpty();
    }

    [Fact]
    public async Task ASystemThatCouldNotBeAsked_ChangesNothing_AndTheSessionStillWaits()
    {
        _health.SheetFails = true;
        var session = Session();
        await _writer.WriteAsync(session);

        (await _writer.EnableAsync()).Should().BeFalse();
        _consent.Consent.Should().Be(WorkoutHealthConsent.NotAsked);
        _writer.Status.Should().Be(WorkoutHealthStatus.Offered);

        _health.SheetFails = false;
        (await _writer.EnableAsync()).Should().BeTrue();
        _health.Saved.Should().ContainSingle().Which.Id.Should().Be(session.Id);
    }

    [Fact]
    public async Task ThePersonsNo_IsKept_AndTheWaitingSessionIsLetGo()
    {
        await _writer.WriteAsync(Session());
        var told = 0;
        _writer.Changed += (_, _) => told++;

        _writer.Disable();

        _consent.Consent.Should().Be(WorkoutHealthConsent.Declined);
        _writer.Status.Should().Be(WorkoutHealthStatus.Off);
        told.Should().Be(1);

        // Switched on later in the settings: that session is not brought back.
        await _writer.EnableAsync();
        _health.Saved.Should().BeEmpty();
    }

    [Fact]
    public async Task AScreenThatAsksWhileTheWritingIsOnItsWay_IsAnsweredWhenItIsDone()
    {
        TheSystemAllows();
        _health.Held = new TaskCompletionSource();
        var session = Session();

        var writing = _writer.WriteAsync(session);
        var asked = _writer.WrittenAsync(session.Id);

        asked.IsCompleted.Should().BeFalse();
        _writer.EntryOf(session.Id).Should().BeNull();

        _health.Held.SetResult();

        (await writing).Should().BeTrue();
        (await asked).Should().BeTrue();
        _writer.EntryOf(session.Id).Should().NotBeNull();
        (await _writer.WrittenAsync(Guid.NewGuid())).Should().BeFalse();
    }

    // ---- A session the watch measures (R17) ---------------------------------------

    [Fact]
    public async Task ASessionLeftToTheWatch_IsNotWrittenByThePhone_AndIsSaidSo()
    {
        TheSystemAllows();
        var told = 0;
        _writer.Changed += (_, _) => told++;
        var session = Session();

        _writer.LeaveToWatch(session);

        _health.Saved.Should().BeEmpty();
        _writer.EntryOf(session.Id).Should().Be(new WorkoutHealthEntry(session.Id, null, ByWatch: true));
        (await _writer.WrittenAsync(session.Id)).Should().BeFalse("the phone wrote nothing");
        told.Should().Be(1);
    }

    [Fact]
    public void ASessionWithNoExerciseDone_IsLeftToNobody()
    {
        var told = 0;
        _writer.Changed += (_, _) => told++;
        var session = Session(exercisesDone: 0);

        _writer.LeaveToWatch(session);

        _writer.EntryOf(session.Id).Should().BeNull("the watch throws such a workout away, as this phone would");
        told.Should().Be(0);
    }

    [Fact]
    public async Task WhenTheWatchSaysItDidNotWrite_ThePhoneWritesAfterAll()
    {
        TheSystemAllows();
        var session = Session();
        _writer.LeaveToWatch(session);

        (await _writer.WriteAsync(session)).Should().BeTrue();

        _health.Saved.Should().ContainSingle().Which.Id.Should().Be(session.Id);
        _writer.EntryOf(session.Id)!.ByWatch.Should().BeFalse();
    }

    [Fact]
    public async Task ASessionLeftToTheWatch_NoLongerWaitsForThePersonsAnswer()
    {
        var session = Session();
        (await _writer.WriteAsync(session)).Should().BeFalse("nobody has answered yet: it waits");
        _writer.LeaveToWatch(session);

        await _writer.EnableAsync();

        _health.Saved.Should().BeEmpty();
        _writer.EntryOf(session.Id)!.ByWatch.Should().BeTrue();
    }

    [Fact]
    public async Task AWritingThatFailed_IsAnsweredWithNo()
    {
        TheSystemAllows();
        _health.Fails = true;
        var session = Session();

        (await _writer.WriteAsync(session)).Should().BeFalse();

        (await _writer.WrittenAsync(session.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task WhereThereIsNoHealth_NothingIsAskedOrWritten()
    {
        _health.IsAvailable = false;

        (await _writer.WriteAsync(Session())).Should().BeFalse();
        (await _writer.EnableAsync()).Should().BeFalse();

        _health.Asked.Should().Be(0);
        _health.Saved.Should().BeEmpty();
        _consent.Consent.Should().Be(WorkoutHealthConsent.NotAsked);
    }

    /// <summary>A Health that writes down what it was given and answers its sheet as the test says.</summary>
    private sealed class WrittenDownHealth : IWorkoutHealthStore
    {
        public List<HealthWorkout> Saved { get; } = [];

        public int Asked { get; private set; }

        public bool IsAvailable { get; set; } = true;

        public HealthWriteAccess WriteAccess { get; set; } = HealthWriteAccess.NotAsked;

        public HealthWriteAccess AnswerOfTheSheet { get; set; } = HealthWriteAccess.Allowed;

        public bool SheetFails { get; set; }

        public bool Fails { get; set; }

        public bool Takes { get; set; } = true;

        /// <summary>When set, a saving waits for it: a Health that takes its time.</summary>
        public TaskCompletionSource? Held { get; set; }

        public Task<bool> RequestWriteAccessAsync(CancellationToken cancellationToken = default)
        {
            if (SheetFails) return Task.FromResult(false);

            Asked++;
            WriteAccess = AnswerOfTheSheet;
            return Task.FromResult(true);
        }

        public async Task<bool> SaveAsync(HealthWorkout workout, CancellationToken cancellationToken = default)
        {
            if (Held is { } held) await held.Task;
            if (Fails) throw new InvalidOperationException("the phone was locked");
            if (!Takes) return false;

            Saved.Add(workout);
            return true;
        }
    }
}
