using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Diagnostics;
using Diarion.Messages;
using Diarion.Models.Workouts;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Store;
using Diarion.Services.Workouts;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// Sessions of the Apple Watch entering the diary (spec 22, D12, R15), on an in-memory database:
/// one row for a session however many times its record arrives.
/// </summary>
public class WatchSessionInboxTests : IDisposable
{
    private static readonly WorkoutCatalog Catalog = WorkoutCatalog.LoadEmbedded();
    private static readonly Guid SessionId = Guid.Parse("6f1c2b9e-4d3a-4e7b-9c21-5a8d0e3f7b14");
    private static readonly DateTime Day = new(2026, 12, 10);

    private static readonly string Message = File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "watch-messages", "session-v1.json"));

    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly WorkoutService _service;
    private readonly WatchSessionInbox _inbox;

    public WatchSessionInboxTests()
    {
        _service = new WorkoutService(_db, Catalog, new ProfileService(_db));
        _inbox = new WatchSessionInbox(_service);
    }

    public void Dispose() => _db.Dispose();

    private static string Changed(Action<JsonObject> change)
    {
        var message = JsonNode.Parse(Message)!.AsObject();
        change(message);
        return message.ToJsonString();
    }

    private sealed class LapsedSubscription : IAccessGuard
    {
        public bool CanWrite => false;

        public void EnsureWritable() => throw new ReadOnlyAccessException();
    }

    [Fact]
    public async Task Accept_KeepsTheSessionAsOneDoneOnTheWatch()
    {
        (await _inbox.AcceptAsync(Message)).Should().BeTrue();

        var sessions = await _service.GetSessionsAsync();
        sessions.Should().ContainSingle();
        sessions[0].Id.Should().Be(SessionId);
        sessions[0].Source.Should().Be(WorkoutSource.Watch);
        sessions[0].Date.Should().Be(Day);
        sessions[0].AverageHeartRate.Should().Be(121);
        sessions[0].ActiveCalories.Should().Be(54.3);

        // It is a workout like any other: the streak and the count of sessions have it.
        var overview = await _service.GetOverviewAsync(Day);
        overview.SessionsDone.Should().Be(1);
        overview.Streak.Length.Should().Be(1);
    }

    [Fact]
    public async Task Accept_TheSameRecordTwice_KeepsOneRow()
    {
        await _inbox.AcceptAsync(Message);
        (await _inbox.AcceptAsync(Message)).Should().BeTrue();

        (await _service.GetSessionsAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task Accept_ASessionThatFirstArrives_IsHandedOnForTheHabitOfItsDay()
    {
        // A workout is physical activity: the diary's habit of that name is ticked on its day.
        var marker = new Mock<IWorkoutHabitMarker>();
        var inbox = new WatchSessionInbox(_service, habitMarker: marker.Object);

        (await inbox.AcceptAsync(Message)).Should().BeTrue();

        marker.Verify(
            m => m.MarkAsync(It.Is<WorkoutSessionRecord>(session => session.Id == SessionId && session.Date == Day)),
            Times.Once);
    }

    [Fact]
    public async Task Accept_ALaterWordAboutTheSession_DoesNotPutBackATickThePersonTookOff()
    {
        var marker = new Mock<IWorkoutHabitMarker>();
        var inbox = new WatchSessionInbox(_service, habitMarker: marker.Object);
        await inbox.AcceptAsync(Changed(message => message.Remove("averageHeartRate")));

        // The final measurements come as a second word about the same session, perhaps hours later.
        await inbox.AcceptAsync(Message);

        marker.Verify(m => m.MarkAsync(It.IsAny<WorkoutSessionRecord>()), Times.Once);
    }

    [Fact]
    public async Task Accept_WhileTheDiaryIsReadOnly_TicksNoHabit()
    {
        var marker = new Mock<IWorkoutHabitMarker>();
        var closed = new WorkoutService(_db, Catalog, new ProfileService(_db), new LapsedSubscription());

        await new WatchSessionInbox(closed, habitMarker: marker.Object).AcceptAsync(Message);

        marker.Verify(m => m.MarkAsync(It.IsAny<WorkoutSessionRecord>()), Times.Never);
    }

    [Fact]
    public async Task Accept_ALaterWordAboutTheSession_TakesItsMeasurementsAndKeepsTheRating()
    {
        // The watch sends the record when the session ends and once more when Health has the
        // final numbers; between the two the person may have said how it was.
        await _inbox.AcceptAsync(Changed(message =>
        {
            message.Remove("averageHeartRate");
            message.Remove("activeCalories");
        }));
        (await _service.SetRatingAsync(SessionId, WorkoutRating.Hard)).Should().BeTrue();

        await _inbox.AcceptAsync(Message);

        var session = (await _service.GetSessionsAsync()).Should().ContainSingle().Subject;
        session.Rating.Should().Be(WorkoutRating.Hard);
        session.AverageHeartRate.Should().Be(121);
        session.ActiveCalories.Should().Be(54.3);
    }

    [Fact]
    public async Task Accept_ADayOfThePlanDoneOnTheWatch_MovesThePlanOn_AndPlacesTheRemindersAnew()
    {
        // The plan was begun on Monday the 7th; the session of the example was done on Thursday the 10th.
        var plan = await _service.StartPlanAsync(
            "month", [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday], new DateTime(2026, 12, 7));
        var reminders = new Mock<IWorkoutReminderService>();
        reminders.Setup(r => r.RefreshAsync()).Returns(Task.CompletedTask);
        var inbox = new WatchSessionInbox(_service, reminders.Object);

        (await inbox.AcceptAsync(Changed(message =>
        {
            message["workoutId"] = Catalog.FindPlan("month")!.Weeks[0].Days[0].Workout;
            message["planRunId"] = plan.Run.Id.ToString();
            message["planDayIndex"] = 0;
        }))).Should().BeTrue();

        var after = await _service.GetActivePlanAsync();
        after!.DaysDone.Should().Equal(0);
        after.NextDayIndex.Should().Be(1);
        reminders.Verify(r => r.RefreshAsync(), Times.Once);
    }

    [Fact]
    public async Task Accept_ASessionOutsideThePlan_LeavesTheRemindersAlone()
    {
        var reminders = new Mock<IWorkoutReminderService>();
        var inbox = new WatchSessionInbox(_service, reminders.Object);

        (await inbox.AcceptAsync(Message)).Should().BeTrue();

        reminders.Verify(r => r.RefreshAsync(), Times.Never);
    }

    [Fact]
    public async Task Accept_SaysTheRecordsChanged()
    {
        var heard = 0;
        var listener = new object();
        WeakReferenceMessenger.Default.Register<WorkoutStoreChangedMessage>(listener, (_, _) => heard++);
        try
        {
            await _inbox.AcceptAsync(Message);
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(listener);
        }

        // The widget's snapshot is rebuilt on this word.
        heard.Should().Be(1);
    }

    [Fact]
    public async Task Accept_WhatIsNoMessage_KeepsNothing()
    {
        (await _inbox.AcceptAsync("{\"kind\":\"settings\"}")).Should().BeFalse();
        (await _inbox.AcceptAsync(null)).Should().BeFalse();

        (await _service.GetSessionsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Accept_WhileTheDiaryIsReadOnly_KeepsNothingAndDoesNotThrow()
    {
        var closed = new WorkoutService(_db, Catalog, new ProfileService(_db), new LapsedSubscription());
        var inbox = new WatchSessionInbox(closed);

        (await inbox.AcceptAsync(Message)).Should().BeFalse();

        (await _service.GetSessionsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Accept_SurvivesADiaryThatFails_AndLeavesAReport()
    {
        var failure = new InvalidOperationException("the database is being replaced");
        var workouts = new Mock<IWorkoutService>();
        workouts.Setup(w => w.GetSessionsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>())).ThrowsAsync(failure);
        var reports = new Mock<ICrashReporter>();
        var inbox = new WatchSessionInbox(workouts.Object, crashReporter: reports.Object);

        (await inbox.AcceptAsync(Message)).Should().BeFalse();

        reports.Verify(r => r.Record(It.IsAny<string>(), failure), Times.Once);
        workouts.Verify(w => w.SaveSessionAsync(It.IsAny<WorkoutSessionRecord>()), Times.Never);
    }
}
