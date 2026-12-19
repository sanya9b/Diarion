using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Store;
using Diarion.Services.Workouts;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// What the phone tells the Apple Watch app (spec 22, R15): the level, the app's language and which
/// workouts may be started. The example in <c>Fixtures/watch-messages</c> is shared with the
/// watch's tests, which read it; these hold the phone to writing exactly it.
/// </summary>
public class WatchStateTests : IDisposable
{
    private static readonly DateTime Later = new(2027, 6, 1);
    private static readonly AccessState Plus = new(true, AccessTier.Plus, AccessSource.Subscription, Later, true);
    private static readonly AccessState Base = new(true, AccessTier.Base, AccessSource.Subscription, Later, true);
    private static readonly WorkoutAccessPolicy Enforced = new(PlusRequired: true);
    private static readonly WorkoutAccessPolicy NotAskedYet = new(PlusRequired: false);

    private readonly CultureInfo? _previousCulture = AppResources.Culture;
    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly ProfileService _profiles;
    private readonly WorkoutService _workouts;
    private readonly FixedEntitlementService _entitlements = new(Plus);
    private readonly Sink _sink = new();

    // The morning of Monday the 7th of December 2026.
    private readonly FakeTimeProvider _clock = new(new DateTime(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc));

    public WatchStateTests()
    {
        AppResources.Culture = new CultureInfo("uk");
        _profiles = new ProfileService(_db);
        _workouts = new WorkoutService(_db, WorkoutCatalog.LoadEmbedded(), _profiles);
    }

    public void Dispose()
    {
        AppResources.Culture = _previousCulture;
        WeakReferenceMessenger.Default.Reset();
        _db.Dispose();
    }

    private sealed class Sink : IWatchStateSink
    {
        private readonly List<string> _sent = [];

        public bool IsSupported { get; set; } = true;

        public IReadOnlyList<string> Sent
        {
            get
            {
                lock (_sent) return _sent.ToList();
            }
        }

        public void Send(string json)
        {
            lock (_sent) _sent.Add(json);
        }
    }

    private WatchStateSource Source(WorkoutAccessPolicy? policy = null) =>
        new(_profiles, _workouts, new WorkoutAccess(_entitlements, policy ?? Enforced), new AccessGuard(_entitlements), _clock);

    private WatchStateCoordinator Coordinator() => new(Source(), _sink, _entitlements, TimeSpan.FromMilliseconds(30));

    private async Task SetLevelAsync(WorkoutLevel level)
    {
        var profile = await _profiles.GetUserProfileAsync();
        profile.WorkoutLevel = level;
        await _profiles.SaveUserProfileAsync(profile);
    }

    // ---- The message -----------------------------------------------------------

    [Fact]
    public void Write_SaysExactlyWhatTheSharedExampleSays()
    {
        var written = WatchStateMessage.Write(new WatchState
        {
            Level = WorkoutLevel.Intermediate,
            Language = "uk",
            Access = WatchWorkoutAccess.TrialOnly
        });

        var example = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "watch-messages", "state-v1.json"));
        JsonNode.DeepEquals(JsonNode.Parse(written), JsonNode.Parse(example))
            .Should().BeTrue($"the watch is held to reading the example, and the phone wrote: {written}");
    }

    [Fact]
    public void Write_AStateWithBuiltWorkoutsAndAPlan_SaysExactlyWhatTheFullExampleSays()
    {
        var first = Guid.Parse("3d5f9a10-7c2e-4b61-9e0a-4f1b8c2d6e73");
        var second = Guid.Parse("a84c1e52-0b9d-4f37-8a26-c5d7e9f01b24");
        var written = WatchStateMessage.Write(new WatchState
        {
            Level = WorkoutLevel.Advanced,
            Language = "en",
            Access = WatchWorkoutAccess.Open,
            CustomWorkouts =
            [
                new WatchCustomWorkout
                {
                    Id = first,
                    DefinitionId = new CustomWorkout { Id = first }.DefinitionId,
                    Name = "Ранкове",
                    Exercises = ["jumping-jacks", "squat", "plank"],
                    WorkSeconds = 40,
                    RestSeconds = 15
                },
                new WatchCustomWorkout
                {
                    Id = second,
                    DefinitionId = new CustomWorkout { Id = second }.DefinitionId,
                    Name = "No rests",
                    Exercises = ["push-up", "push-up"],
                    WorkSeconds = 20,
                    RestSeconds = 0
                }
            ],
            Plan = new WatchPlanDay
            {
                RunId = Guid.Parse("5b1e7c94-2f6a-4d08-b3c1-9a7e0d2f4c66"),
                DayIndex = 4,
                WorkoutId = "core",
                DueFrom = new DateTime(2026, 12, 11)
            }
        });

        var example = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "watch-messages", "state-v1-full.json"));
        JsonNode.DeepEquals(JsonNode.Parse(written), JsonNode.Parse(example))
            .Should().BeTrue($"the watch is held to reading the example, and the phone wrote: {written}");
        written.Should().Contain("Ранкове", "the person's own words go as they are, not as escapes");
    }

    // ---- What the state is read from -------------------------------------------

    [Fact]
    public async Task Read_CarriesTheWorkoutsFromTheBuilder_InTheOrderTheyWereMade()
    {
        // The times are given: two workouts made within one tick of the clock have no order, and a
        // fast machine makes them so (the test failed on CI once for that, 2026-12-10).
        var first = await _workouts.SaveCustomWorkoutAsync(new CustomWorkout
        {
            Name = "Ранкове", Exercises = ["jumping-jacks", "squat", "plank"], WorkSeconds = 40, RestSeconds = 15,
            CreatedAt = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc)
        });
        var second = await _workouts.SaveCustomWorkoutAsync(new CustomWorkout
        {
            Name = "Вечірнє", Exercises = ["plank"], WorkSeconds = 60, RestSeconds = 0,
            CreatedAt = new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc)
        });

        var state = await Source().ReadAsync();

        state.CustomWorkouts.Select(w => w.Name).Should().Equal("Ранкове", "Вечірнє");
        state.CustomWorkouts[0].Id.Should().Be(first.Id);
        state.CustomWorkouts[0].DefinitionId.Should().Be(first.DefinitionId);
        state.CustomWorkouts[0].Exercises.Should().Equal("jumping-jacks", "squat", "plank");
        state.CustomWorkouts[0].WorkSeconds.Should().Be(40);
        state.CustomWorkouts[0].RestSeconds.Should().Be(15);
        state.CustomWorkouts[1].Id.Should().Be(second.Id);
        state.CustomWorkouts[1].RestSeconds.Should().Be(0);
    }

    [Fact]
    public async Task Read_WithoutAPlan_SaysNoPlanDay()
    {
        var state = await Source().ReadAsync();

        state.Plan.Should().BeNull();
        state.CustomWorkouts.Should().BeEmpty();
    }

    [Fact]
    public async Task Read_OnATrainingDayOfThePlan_SaysTodaysWorkout_DueToday()
    {
        var monday = new DateTime(2026, 12, 7);
        var plan = await _workouts.StartPlanAsync(
            "month", [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday], monday);

        var day = (await Source().ReadAsync()).Plan;

        day.Should().NotBeNull();
        day!.RunId.Should().Be(plan.Run.Id);
        day.DayIndex.Should().Be(0);
        day.WorkoutId.Should().Be(plan.Plan!.Weeks[0].Days[0].Workout);
        day.DueFrom.Should().Be(monday);
    }

    [Fact]
    public async Task Read_OnceTodaysDayIsDone_SaysTheNextOne_DueOnTheNextTrainingDay()
    {
        var monday = new DateTime(2026, 12, 7);
        var plan = await _workouts.StartPlanAsync(
            "month", [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday], monday);
        var start = new DateTimeOffset(monday.AddHours(7), TimeSpan.Zero);
        await _workouts.RecordSessionAsync(
            new WorkoutSessionResult
            {
                WorkoutId = plan.Plan!.Weeks[0].Days[0].Workout,
                Level = WorkoutLevel.Beginner,
                StartedAt = start,
                EndedAt = start.AddSeconds(350),
                Completed = true,
                EndedEarly = false,
                PlannedSeconds = 350,
                ActiveSeconds = 350,
                ExercisesDone = 9,
                ExercisesPlanned = 9
            },
            new WorkoutSessionContext { PlanRunId = plan.Run.Id, PlanDayIndex = 0 });

        var day = (await Source().ReadAsync()).Plan;

        day!.DayIndex.Should().Be(1);
        day.WorkoutId.Should().Be(plan.Plan!.Weeks[0].Days[1].Workout);
        day.DueFrom.Should().Be(new DateTime(2026, 12, 9), "Wednesday is the next of the person's weekdays");
    }

    [Fact]
    public async Task Read_ADayLeftUndone_StaysDueFromTheDayItIsReadOn()
    {
        await _workouts.StartPlanAsync(
            "month", [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday], new DateTime(2026, 12, 7));
        _clock.Advance(TimeSpan.FromDays(1));

        var day = (await Source().ReadAsync()).Plan;

        day!.DayIndex.Should().Be(0, "Monday's workout was not done, so it is still the next one");
        day.DueFrom.Should().Be(new DateTime(2026, 12, 8), "it waits on Tuesday too, a day of rest by the weekdays");
    }

    [Fact]
    public async Task Read_TakesTheLevelOfTheProfile_AndTheLanguageOfTheApp()
    {
        await SetLevelAsync(WorkoutLevel.Advanced);

        var state = await Source().ReadAsync();

        state.Level.Should().Be(WorkoutLevel.Advanced);
        state.Language.Should().Be("uk");
    }

    [Theory]
    [InlineData("uk", "uk")]
    [InlineData("uk-UA", "uk")]
    [InlineData("en", "en")]
    [InlineData("en-GB", "en")]
    [InlineData("de", "en")]
    [InlineData("pl-PL", "en")]
    public void LanguageOf_IsUkrainianOrEnglish_AsTheAppIs(string culture, string expected)
    {
        WatchStateSource.LanguageOf(new CultureInfo(culture)).Should().Be(expected);
    }

    [Fact]
    public async Task Read_SaysWhichWorkoutsMayStart_ByThePhonesOwnRule()
    {
        (await Source().ReadAsync()).Access.Should().Be(WatchWorkoutAccess.Open, "Plus starts everything");

        _entitlements.Set(Base);
        (await Source().ReadAsync()).Access.Should().Be(WatchWorkoutAccess.TrialOnly, "Base starts the trial workout only");
        (await Source(NotAskedYet).ReadAsync()).Access.Should().Be(
            WatchWorkoutAccess.Open, "while nobody asks about the tier, nothing is locked on the watch either");

        _entitlements.Set(AccessState.ReadOnly);
        (await Source().ReadAsync()).Access.Should().Be(WatchWorkoutAccess.ReadOnly);
        (await Source(NotAskedYet).ReadAsync()).Access.Should().Be(
            WatchWorkoutAccess.ReadOnly, "a read-only diary starts nothing, whatever is asked about the tier");
    }

    // ---- When it is sent ---------------------------------------------------------

    [Fact]
    public async Task Start_SendsTheStateOnce()
    {
        Coordinator().Start();
        await Task.Delay(250);

        var sent = _sink.Sent.Should().ContainSingle().Subject;
        JsonNode.Parse(sent)!["level"]!.GetValue<string>().Should().Be("Beginner");
        JsonNode.Parse(sent)!["access"]!.GetValue<string>().Should().Be("Open");
    }

    [Fact]
    public async Task AWriteOfTheWorkoutModule_SendsTheStateAgain()
    {
        var coordinator = Coordinator();
        coordinator.Start();
        await Task.Delay(250);

        WeakReferenceMessenger.Default.Send(new WorkoutStoreChangedMessage());
        WeakReferenceMessenger.Default.Send(new WorkoutStoreChangedMessage());
        await Task.Delay(300);

        _sink.Sent.Should().HaveCount(2, "a burst of writes costs one sending");
        GC.KeepAlive(coordinator);
    }

    [Fact]
    public async Task AChangeOfTheSubscription_SendsTheNewAccess()
    {
        var coordinator = Coordinator();
        coordinator.Start();
        await Task.Delay(250);

        _entitlements.Set(AccessState.ReadOnly);
        await Task.Delay(300);

        JsonNode.Parse(_sink.Sent[^1])!["access"]!.GetValue<string>().Should().Be("ReadOnly");
        GC.KeepAlive(coordinator);
    }

    [Fact]
    public async Task AChangeOfTheLanguage_SendsTheNewLanguage()
    {
        var coordinator = Coordinator();
        coordinator.Start();
        await Task.Delay(250);

        AppResources.Culture = new CultureInfo("en");
        WeakReferenceMessenger.Default.Send(new WidgetRefreshRequestedMessage());
        await Task.Delay(300);

        JsonNode.Parse(_sink.Sent[^1])!["language"]!.GetValue<string>().Should().Be("en");
        GC.KeepAlive(coordinator);
    }

    [Fact]
    public async Task Refresh_OnTheWayToTheBackground_CarriesTheLevelAsItIsNow()
    {
        // Saving the profile announces nothing; the app leaving the screen is what sends the level.
        var coordinator = Coordinator();
        await SetLevelAsync(WorkoutLevel.Advanced);

        await coordinator.RefreshAsync();

        JsonNode.Parse(_sink.Sent.Should().ContainSingle().Subject)!["level"]!.GetValue<string>().Should().Be("Advanced");
    }

    [Fact]
    public async Task WithoutAWatchToTalkTo_NothingIsSent()
    {
        _sink.IsSupported = false;
        var coordinator = Coordinator();

        coordinator.Start();
        coordinator.RequestRefresh();
        await coordinator.RefreshAsync();
        await Task.Delay(150);

        _sink.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task AStateThatCouldNotBeRead_IsNotSent_AndFailsNothing()
    {
        var profiles = new Mock<IProfileService>();
        profiles.Setup(p => p.GetUserProfileAsync()).ThrowsAsync(new InvalidOperationException("the database is being replaced"));
        var source = new WatchStateSource(
            profiles.Object, _workouts, new WorkoutAccess(_entitlements, Enforced), new AccessGuard(_entitlements), _clock);
        var coordinator = new WatchStateCoordinator(source, _sink, _entitlements, TimeSpan.FromMilliseconds(30));

        var refresh = async () => await coordinator.RefreshAsync();

        await refresh.Should().NotThrowAsync();
        _sink.Sent.Should().BeEmpty();
    }
}
