using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Diagnostics;
using Diarion.Messages;
using Diarion.Models;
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
/// A workout that counts ticks the built-in habit "Physical activity" on its day (the owner's
/// word, 2026-12-12), on an in-memory diary. The messenger is the test's own, so that no home
/// screen left over from another test answers for the day.
/// </summary>
public class WorkoutHabitMarkerTests : IDisposable
{
    private static readonly DateTime Day = new(2026, 12, 10);

    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly WeakReferenceMessenger _messenger = new();
    private readonly HabitService _habits;
    private readonly DiaryService _diary;
    private readonly WorkoutHabitMarker _marker;

    private readonly HabitDefinition _activity = new()
    {
        Name = "Physical activity", ResourceKey = HabitLocalization.PhysicalActivityKey,
        Order = 0, CreatedAt = DateTime.MinValue,
    };

    private readonly HabitDefinition _water = new()
    {
        Name = "Water", ResourceKey = "HabitWater", Order = 1, CreatedAt = DateTime.MinValue,
    };

    public WorkoutHabitMarkerTests()
    {
        _habits = new HabitService(_db);
        _diary = new DiaryService(_db, new Mock<ITodoService>().Object, new ProfileService(_db));
        _marker = MarkerOver(_diary);

        var kept = _db.GetCollection<HabitDefinition>(DatabaseConstants.HabitDefinitionsCollection);
        kept.Insert(_activity);
        kept.Insert(_water);
    }

    public void Dispose() => _db.Dispose();

    // ---- Helpers ----------------------------------------------------------------

    private WorkoutHabitMarker MarkerOver(IDiaryService diary, ICrashReporter? crashes = null) =>
        new(_habits, diary, new DiaryHabitSyncService(_habits), crashes, _messenger)
        {
            Patience = TimeSpan.FromMilliseconds(200),
        };

    private static WorkoutSessionRecord Session(int done = 12, WorkoutOutcome outcome = WorkoutOutcome.Completed) => new()
    {
        Date = Day, WorkoutId = "classic-circuit", ExercisesPlanned = 12, ExercisesDone = done, Outcome = outcome,
    };

    private List<DiaryEntry> EntriesOfTheDay() =>
        _db.GetCollection<DiaryEntry>(DatabaseConstants.EntriesCollection).Find(entry => entry.Date == Day).ToList();

    /// <summary>A home screen with a day open: it answers the question about a tick as told.</summary>
    private sealed class HomeScreen
    {
        public HomeScreen(IMessenger messenger, Task<bool> answer) =>
            messenger.Register<HabitTickRequestedMessage>(this, (_, request) =>
            {
                Asked.Add(request);
                request.Take(answer);
            });

        public List<HabitTickRequestedMessage> Asked { get; } = [];
    }

    private sealed class LapsedSubscription : IAccessGuard
    {
        public bool CanWrite => false;

        public void EnsureWritable() => throw new ReadOnlyAccessException();
    }

    // ---- A day nobody holds open --------------------------------------------------

    [Fact]
    public async Task ASessionThatCounts_TicksPhysicalActivityOnItsDay_AndOnlyThat()
    {
        (await _marker.MarkAsync(Session())).Should().BeTrue();

        var entry = EntriesOfTheDay().Should().ContainSingle().Subject;
        entry.HabitsList.Select(habit => habit.HabitId).Should().Equal(_activity.Id, _water.Id);
        entry.HabitsList[0].IsCompleted.Should().BeTrue();
        entry.HabitsList[1].IsCompleted.Should().BeFalse();
        entry.HasContent().Should().BeTrue("a ticked habit makes the day a written one, for the diary's streak too");
    }

    [Fact]
    public async Task ASessionEndedEarlyWithHalfDone_Counts_AndTicks()
    {
        (await _marker.MarkAsync(Session(done: 6, WorkoutOutcome.EndedEarly))).Should().BeTrue();

        EntriesOfTheDay().Should().ContainSingle().Which.HabitsList[0].IsCompleted.Should().BeTrue();
    }

    // ---- A habit counted in minutes (the owner's word, 2026-12-20) --------------------

    private void TheActivityIsCounted(string unit, double goal)
    {
        _activity.Measure = new HabitMeasure { Unit = unit, DailyGoal = goal, Step = 5 };
        _db.GetCollection<HabitDefinition>(DatabaseConstants.HabitDefinitionsCollection).Update(_activity);
    }

    private static WorkoutSessionRecord SessionOf(int minutes)
    {
        var session = Session();
        session.ActiveSeconds = minutes * 60;
        return session;
    }

    [Fact]
    public async Task OnAHabitCountedInMinutes_AWorkoutAddsItsMinutes_AndTheTickFollowsTheGoal()
    {
        TheActivityIsCounted("хв", goal: 30);

        (await _marker.MarkAsync(SessionOf(12))).Should().BeTrue();

        var row = EntriesOfTheDay().Should().ContainSingle().Subject.HabitsList[0];
        row.Amount.Should().Be(12);
        row.IsCompleted.Should().BeFalse("twelve minutes of thirty: the goal decides, as when the person counts by hand");

        (await _marker.MarkAsync(SessionOf(20))).Should().BeTrue();

        row = EntriesOfTheDay().Should().ContainSingle().Subject.HabitsList[0];
        row.Amount.Should().Be(32);
        row.IsCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task OnAHabitCountedInSomethingElse_AWorkoutPutsTheTickAlone()
    {
        TheActivityIsCounted("км", goal: 5);

        (await _marker.MarkAsync(SessionOf(12))).Should().BeTrue();

        var row = EntriesOfTheDay().Should().ContainSingle().Subject.HabitsList[0];
        row.IsCompleted.Should().BeTrue();
        row.Amount.Should().BeNull("minutes are not kilometres");
    }

    [Fact]
    public async Task TheScreenThatHoldsTheDay_IsAskedWithTheMinutesOfTheWorkout()
    {
        var screen = new HomeScreen(_messenger, Task.FromResult(true));

        (await _marker.MarkAsync(SessionOf(7))).Should().BeTrue();

        screen.Asked.Should().ContainSingle().Which.Minutes.Should().Be(7);
        EntriesOfTheDay().Should().BeEmpty("the screen writes the day it holds");
    }

    [Theory]
    [InlineData(5, WorkoutOutcome.EndedEarly)]
    [InlineData(12, WorkoutOutcome.Aborted)]
    public async Task ASessionThatDoesNotCount_LeavesTheDayAlone(int done, WorkoutOutcome outcome)
    {
        (await _marker.MarkAsync(Session(done, outcome))).Should().BeFalse();

        EntriesOfTheDay().Should().BeEmpty();
    }

    [Fact]
    public async Task WhatTheDayAlreadyHolds_Stays_AndTheDayStaysOneEntry()
    {
        var written = new DiaryEntry
        {
            Date = Day,
            Gratitude = "A quiet morning",
            HabitsList =
            {
                new HabitItem { HabitId = _activity.Id, Name = "Physical activity" },
                new HabitItem { HabitId = _water.Id, Name = "Water", IsCompleted = true },
            },
        };
        await _diary.SaveEntryAsync(written);

        (await _marker.MarkAsync(Session())).Should().BeTrue();

        var entry = EntriesOfTheDay().Should().ContainSingle().Subject;
        entry.Id.Should().Be(written.Id);
        entry.Gratitude.Should().Be("A quiet morning");
        entry.HabitsList.Should().OnlyContain(habit => habit.IsCompleted);
    }

    [Fact]
    public async Task ADayAlreadyTicked_IsNotWrittenAgain()
    {
        await _marker.MarkAsync(Session());
        // The diary announces every save of a day to the whole app.
        var saves = 0;
        WeakReferenceMessenger.Default.Register<DocumentChangedMessage>(this, (_, _) => saves++);
        try
        {
            (await _marker.MarkAsync(Session())).Should().BeTrue();
        }
        finally
        {
            WeakReferenceMessenger.Default.Unregister<DocumentChangedMessage>(this);
        }

        saves.Should().Be(0);
        EntriesOfTheDay().Should().ContainSingle();
    }

    [Fact]
    public async Task ADayWrittenHere_IsAnnounced_ForAScreenThatOpenedItMeanwhile()
    {
        var announced = new List<DateTime>();
        _messenger.Register<DayEntryChangedElsewhereMessage>(this, (_, word) => announced.Add(word.Day));

        await _marker.MarkAsync(Session());
        // The second mark finds the tick in place and writes nothing.
        await _marker.MarkAsync(Session());

        announced.Should().Equal(Day);
    }

    [Fact]
    public async Task AHabitThePersonMade_IsNotTicked_WhateverItsName()
    {
        // The built-in one is gone; the person keeps a habit of their own with the same name.
        await _habits.DeleteHabitDefinitionAsync(_activity.Id, Day.AddDays(-30));
        await _habits.AddHabitDefinitionAsync(new HabitDefinition { Name = "Physical activity", CreatedAt = Day.AddDays(-20) });

        (await _marker.MarkAsync(Session())).Should().BeFalse();

        EntriesOfTheDay().Should().BeEmpty();
    }

    [Fact]
    public async Task OnAWeekdayTheHabitIsNotPlannedFor_NothingIsTicked()
    {
        // The day is a Thursday; the habit is kept on Mondays only.
        _activity.Schedule = new RecurrenceRule { Kind = RecurrenceKind.Weekly, DaysOfWeek = { (int)DayOfWeek.Monday } };
        await _habits.UpdateHabitDefinitionAsync(_activity);

        (await _marker.MarkAsync(Session())).Should().BeFalse();

        EntriesOfTheDay().Should().BeEmpty();
    }

    // ---- A day the home screen holds open -------------------------------------------

    [Fact]
    public async Task ADayOpenOnTheHomeScreen_IsTickedByTheScreen_AndNothingIsWrittenPastIt()
    {
        var screen = new HomeScreen(_messenger, Task.FromResult(true));
        var announced = 0;
        _messenger.Register<DayEntryChangedElsewhereMessage>(this, (_, _) => announced++);

        (await _marker.MarkAsync(Session())).Should().BeTrue();

        var asked = screen.Asked.Should().ContainSingle().Subject;
        asked.Day.Should().Be(Day);
        asked.HabitId.Should().Be(_activity.Id);
        EntriesOfTheDay().Should().BeEmpty("the screen saves its own copy of the day");
        announced.Should().Be(0, "nothing was written past the screen");
    }

    [Fact]
    public async Task AHomeScreenWithAnotherDayOpen_LeavesTheWritingToTheMarker()
    {
        var screen = new HomeScreen(_messenger, Task.FromResult(false));

        (await _marker.MarkAsync(Session())).Should().BeTrue();

        screen.Asked.Should().ContainSingle();
        EntriesOfTheDay().Should().ContainSingle().Which.HabitsList[0].IsCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task AHomeScreenStillOpeningTheDay_IsNotWaitedForWithoutEnd_AndNothingIsWrittenPastIt()
    {
        var opening = new TaskCompletionSource<bool>();
        var screen = new HomeScreen(_messenger, opening.Task);

        (await _marker.MarkAsync(Session())).Should().BeFalse();

        screen.Asked.Should().ContainSingle();
        EntriesOfTheDay().Should().BeEmpty("the screen ticks its own copy when the day is open");
    }

    [Fact]
    public async Task ASessionThatDoesNotCount_AsksNobody()
    {
        var screen = new HomeScreen(_messenger, Task.FromResult(true));

        await _marker.MarkAsync(Session(done: 2, WorkoutOutcome.EndedEarly));

        screen.Asked.Should().BeEmpty();
    }

    // ---- What must not break the end of a workout -----------------------------------

    [Fact]
    public async Task WhileTheDiaryIsReadOnly_NothingIsWritten_AndNothingIsThrown()
    {
        var crashes = new Mock<ICrashReporter>();
        var lapsed = new DiaryService(
            _db, new Mock<ITodoService>().Object, new ProfileService(_db), new LapsedSubscription());

        (await MarkerOver(lapsed, crashes.Object).MarkAsync(Session())).Should().BeFalse();

        EntriesOfTheDay().Should().BeEmpty();
        crashes.Verify(c => c.Record(It.IsAny<string>(), It.IsAny<Exception?>()), Times.Never);
    }

    [Fact]
    public async Task ADiaryThatFails_IsReported_AndNothingIsThrown()
    {
        var crashes = new Mock<ICrashReporter>();
        var broken = new Mock<IDiaryService>();
        broken.Setup(d => d.GetEntryForDateAsync(It.IsAny<DateTime>())).ThrowsAsync(new InvalidOperationException("disk full"));

        (await MarkerOver(broken.Object, crashes.Object).MarkAsync(Session())).Should().BeFalse();

        crashes.Verify(c => c.Record("WorkoutHabitMarker.Mark (survived)", It.IsAny<InvalidOperationException>()), Times.Once);
    }

    [Fact]
    public async Task AHomeScreenThatFails_IsReported_AndNothingIsWrittenPastIt()
    {
        var crashes = new Mock<ICrashReporter>();
        var screen = new HomeScreen(_messenger, Task.FromException<bool>(new InvalidOperationException("no such day")));

        (await MarkerOver(_diary, crashes.Object).MarkAsync(Session())).Should().BeFalse();

        screen.Asked.Should().ContainSingle();
        EntriesOfTheDay().Should().BeEmpty();
        crashes.Verify(c => c.Record("WorkoutHabitMarker.Mark (survived)", It.IsAny<InvalidOperationException>()), Times.Once);
    }
}
