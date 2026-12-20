using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Store;
using Diarion.Services.Workouts;
using Diarion.ViewModels.Workouts;
using FluentAssertions;
using Moq;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The workouts by sets (spec 22, R19): what they are made of, how a level lays one out, its
/// screen before the start, the session set by set and the cards on the leaf of programs. The
/// database is a real one in memory; the clock and the timer are moved by hand.
/// </summary>
public class SetWorkoutTests : IDisposable
{
    private readonly CultureInfo? _previousCulture = AppResources.Culture;
    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly ProfileService _profiles;
    private readonly WorkoutService _workouts;
    private readonly WorkoutLoadService _loads;
    private readonly WorkoutCatalog _catalog = WorkoutCatalog.LoadEmbedded();
    private readonly FakeTimeProvider _clock = new(new DateTime(2026, 12, 7, 10, 0, 0));
    private readonly HandTimer _timer = new();
    private readonly PlayedSignals _cues = new();
    private readonly Mock<IScreenAwakeService> _screen = new();
    private readonly Mock<INavigationService> _navigation = new();
    private readonly Mock<IDialogService> _dialogs = new();
    private readonly Mock<IWorkoutAccess> _gate = new();
    private readonly Mock<IAccessGuard> _access = new();
    private readonly Mock<IWorkoutHabitMarker> _habit = new();
    private readonly List<PaywallReason> _paywalls = [];

    public SetWorkoutTests()
    {
        AppResources.Culture = new CultureInfo("uk");
        _profiles = new ProfileService(_db);
        _workouts = new WorkoutService(_db, _catalog, _profiles);
        _loads = new WorkoutLoadService(_db);
        _access.SetupGet(a => a.CanWrite).Returns(true);
        _dialogs.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(true);
        WeakReferenceMessenger.Default.Register<SetWorkoutTests, PaywallRequestedMessage>(
            this, static (test, message) => test._paywalls.Add(message.Reason));
    }

    public void Dispose()
    {
        WeakReferenceMessenger.Default.UnregisterAll(this);
        AppResources.Culture = _previousCulture;
        _db.Dispose();
    }

    // ---- Helpers -------------------------------------------------------------

    private static SetWorkout Basics => SetWorkouts.Find(SetWorkouts.BarBasics)!;

    private async Task<SetWorkoutSessionViewModel> Session(string workoutId = SetWorkouts.BarBasics)
    {
        var session = new SetWorkoutSessionViewModel(
            _catalog, _workouts, _profiles, _cues, _timer, _screen.Object, _navigation.Object, _dialogs.Object,
            _clock, habitMarker: _habit.Object, loads: _loads)
        {
            WorkoutId = workoutId
        };
        await session.LoadAsync();
        return session;
    }

    private async Task<SetWorkoutViewModel> Page(string workoutId = SetWorkouts.BarBasics)
    {
        var page = new SetWorkoutViewModel(
            _catalog, _profiles, _gate.Object, _access.Object, _navigation.Object, _dialogs.Object, _clock, _loads)
        {
            WorkoutId = workoutId
        };
        await page.LoadAsync();
        return page;
    }

    private SetWorkoutsViewModel Leaf() => new(_catalog, _gate.Object, _navigation.Object);

    private async Task Change(Action<Diarion.Models.UserProfile> change)
    {
        var profile = await _profiles.GetUserProfileAsync();
        change(profile);
        await _profiles.SaveUserProfileAsync(profile);
    }

    private void Pass(double seconds)
    {
        _clock.Advance(TimeSpan.FromSeconds(seconds));
        _timer.Tick();
    }

    /// <summary>Closes so many sets of repetitions, passing by the rest after each.</summary>
    private static async Task Do(SetSessionViewModel session, int sets)
    {
        for (var i = 0; i < sets; i++)
        {
            await session.PrimaryCommand.ExecuteAsync(null);
            session.SkipRestCommand.Execute(null);
        }
    }

    /// <summary>What the person gives the window that asks for a number; null for backing out of it.</summary>
    private void TheUserTypes(string? typed) =>
        _dialogs.Setup(d => d.ShowNumberPromptAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>()))
            .ReturnsAsync(typed);

    /// <summary>The weights of a past session: every exercise with the weight of its sets in order.</summary>
    private Task Lifted(DateTime day, params (string ExerciseId, double[] Weights)[] exercises) =>
        _loads.SaveAsync(new WorkoutLoadRecord
        {
            Id = Guid.NewGuid(),
            Date = day,
            StartedAt = day.Date.AddHours(19),
            WorkoutId = SetWorkouts.DumbbellFullBody,
            Sets = exercises
                .SelectMany(exercise => exercise.Weights.Select((kg, index) => new WorkoutLoadSet
                {
                    ExerciseId = exercise.ExerciseId,
                    Number = index + 1,
                    Amount = 12,
                    WeightKg = kg
                }))
                .ToList()
        });

    private IDictionary<string, object>? SummaryParameters()
    {
        IDictionary<string, object>? given = null;
        foreach (var call in _navigation.Invocations.Where(i => i.Method.Name == nameof(INavigationService.NavigateToAsync)))
        {
            if ((string)call.Arguments[0] == "../" + WorkoutRoutes.Summary) given = (IDictionary<string, object>?)call.Arguments[1];
        }

        return given;
    }

    // ---- What the workouts are made of ------------------------------------------

    [Fact]
    public void EveryWorkout_IsMadeOfWhatTheCatalogueHas_AndTheFigureCanShow()
    {
        SetWorkouts.All.Should().NotBeEmpty();
        SetWorkouts.All.Select(w => w.Id).Should().OnlyHaveUniqueItems();

        foreach (var workout in SetWorkouts.All)
        {
            _catalog.FindWorkout(workout.Id).Should().BeNull($"{workout.Id} is named in the resources like a catalogue workout, so its id must not be one of theirs");
            ProgressionSessions.ProgramIdOf(workout.Id).Should().BeNull();
            _catalog.Kinds.Should().Contain(k => k.Equipment == workout.Equipment && k.Available, $"{workout.Id} stands under a kind the app has");

            foreach (var id in workout.Exercises.Select(e => e.ExerciseId).Concat(workout.Warmup))
            {
                var exercise = _catalog.FindExercise(id);
                exercise.Should().NotBeNull($"{workout.Id} names '{id}'");
                exercise!.Animated.Should().BeTrue($"'{id}' of {workout.Id} would be a figure standing still");
            }

            workout.Exercises.Select(e => _catalog.Exercise(e.ExerciseId).Equipment)
                .Should().OnlyContain(needed => needed == WorkoutEquipment.None || needed == workout.Equipment, $"{workout.Id} asks for no more than its kind");
            workout.Exercises.Should().Contain(e => _catalog.Exercise(e.ExerciseId).Equipment == workout.Equipment, $"{workout.Id} belongs to its kind by at least one exercise");
            workout.Warmup.Should().HaveCount(4, "a warm-up is four moves");
            workout.Warmup.Select(id => _catalog.Exercise(id).Equipment).Should().OnlyContain(needed => needed == WorkoutEquipment.None);
        }
    }

    [Fact]
    public void EveryLevel_DoesAFewExercises_EachOfThemOnce()
    {
        foreach (var workout in SetWorkouts.All)
        {
            foreach (var level in Enum.GetValues<WorkoutLevel>())
            {
                var exercises = workout.ExercisesAt(level);
                exercises.Should().HaveCountGreaterThanOrEqualTo(3, $"{workout.Id} at {level}");
                exercises.Select(e => e.ExerciseId).Should().OnlyHaveUniqueItems($"{workout.Id} at {level}");
                exercises.Where(e => e.Unit == ProgressionUnit.Seconds).Select(e => e.Amount(level) % 5)
                    .Should().OnlyContain(rest => rest == 0, "a hold is a whole number of five seconds");
            }

            // A number rises with the level, where the exercise is done at both and the workout has levels.
            foreach (var exercise in workout.Exercises.Where(e => workout.HasLevels && e.Intermediate > 0 && e.Advanced > 0))
            {
                exercise.Advanced.Should().BeGreaterThan(exercise.Intermediate, $"{exercise.ExerciseId} of {workout.Id}");
            }
        }
    }

    // ---- With dumbbells (the owner, 2026-12-20: one section, three workouts at once) ----------

    [Fact]
    public void TheWorkoutsWithDumbbells_AreThree_AndTheirNumbersAreOneForEveryLevel()
    {
        var weights = SetWorkouts.Of(WorkoutEquipment.Weights);

        weights.Select(w => w.Id).Should().Equal(
            SetWorkouts.DumbbellFullBody, SetWorkouts.DumbbellUpper, SetWorkouts.DumbbellLowerCore,
            SetWorkouts.BarbellFullBody, SetWorkouts.BarbellUpper, SetWorkouts.BarbellLowerCore);
        weights.Should().OnlyContain(w => !w.HasLevels, "with a weight in the hands the weight is the level");
        SetWorkouts.Of(WorkoutEquipment.BarAndDips).Should().OnlyContain(w => w.HasLevels);

        foreach (var workout in weights)
        {
            workout.Exercises.Should().HaveCount(5, workout.Id);
            foreach (var level in Enum.GetValues<WorkoutLevel>())
            {
                workout.ExercisesAt(level).Should().Equal(workout.Exercises, $"{workout.Id} leaves nothing out at {level}");
            }

            // A count that covers both sides is even: as many to the left as to the right.
            workout.Exercises.Where(e => _catalog.Exercise(e.ExerciseId).Sides == ExerciseSides.Alternating)
                .Should().OnlyContain(e => e.Beginner % 2 == 0, workout.Id);
        }

        weights[0].Exercises.Select(e => (e.ExerciseId, e.Beginner)).Should().Equal(
            ("goblet-squat", 12), ("dumbbell-row", 12), ("dumbbell-floor-press", 12),
            ("dumbbell-deadlift", 12), ("dumbbell-shoulder-press", 10));
        weights[2].Exercises[^1].Should().Match<SetWorkoutExercise>(
            e => e.ExerciseId == "plank" && e.Unit == ProgressionUnit.Seconds && e.Beginner == 30);
        // The same plan whatever the level of the bar says.
        SetWorkoutPlanner.Plan(weights[1], WorkoutLevel.Advanced).Sets.Select(s => (s.ExerciseId, s.Planned))
            .Should().Equal(SetWorkoutPlanner.Plan(weights[1], WorkoutLevel.Beginner).Sets.Select(s => (s.ExerciseId, s.Planned)));
    }

    // ---- With a barbell (the owner, 2026-12-20: "complexes with a barbell", the same section) ----

    [Fact]
    public void TheWorkoutsWithABarbell_AreThree_OfExercisesWithABarbellAndAPlank()
    {
        var barbell = SetWorkouts.Of(WorkoutEquipment.Weights).Skip(3).ToList();

        barbell.Select(w => w.Id).Should().Equal(
            SetWorkouts.BarbellFullBody, SetWorkouts.BarbellUpper, SetWorkouts.BarbellLowerCore);
        barbell.SelectMany(w => w.Exercises).Where(e => e.ExerciseId != "plank")
            .Should().OnlyContain(e => _catalog.Exercise(e.ExerciseId).Barbell);
        // ...and a workout with dumbbells holds none of them: nobody is sent for a second kind of weight.
        SetWorkouts.Of(WorkoutEquipment.Weights).Take(3).SelectMany(w => w.Exercises)
            .Should().OnlyContain(e => !_catalog.Exercise(e.ExerciseId).Barbell);

        barbell[0].Exercises.Select(e => (e.ExerciseId, e.Beginner)).Should().Equal(
            ("barbell-squat", 10), ("barbell-row", 10), ("barbell-floor-press", 10),
            ("barbell-deadlift", 10), ("barbell-overhead-press", 8));
        barbell[1].Exercises.Select(e => (e.ExerciseId, e.Beginner)).Should().Equal(
            ("barbell-floor-press", 10), ("barbell-row", 10), ("barbell-overhead-press", 8),
            ("barbell-curl", 12), ("barbell-triceps-extension", 12));
        barbell[2].Exercises.Select(e => (e.ExerciseId, e.Beginner)).Should().Equal(
            ("barbell-squat", 10), ("barbell-lunge", 16), ("barbell-deadlift", 10),
            ("barbell-glute-bridge", 12), ("plank", 30));

        // The three cards differ at a glance: each pictures another exercise.
        barbell.Select(w => w.CoverAt(WorkoutLevel.Beginner))
            .Should().Equal("barbell-squat", "barbell-floor-press", "barbell-lunge");
    }

    [Fact]
    public async Task TheScreenOfAWorkoutWithABarbell_NamesItsExercises_AndOffersNoLevel()
    {
        var page = await Page(SetWorkouts.BarbellLowerCore);

        page.Title.Should().Be("Штанга: низ і кор");
        page.About.Should().Be("Ноги й сідниці, потім планка");
        page.IsLevelOffered.Should().BeFalse();
        page.IsWeightHinted.Should().BeTrue();
        page.Rows.Select(r => r.Name).Should().Equal(
            "Присідання зі штангою", "Випади назад зі штангою", "Румунська тяга зі штангою",
            "Сідничний місток зі штангою", "Планка на передпліччях");
        page.Rows.Take(4).Select(r => r.SetsText).Should().Equal("3 × 10", "3 × 16", "3 × 10", "3 × 12");
        // The screen shows the first exercise; the card on the leaf pictures the lunge, its own.
        page.ExerciseId.Should().Be("barbell-squat");
        page.IsWarmupOffered.Should().BeTrue();
    }

    [Fact]
    public async Task TheWeightOfABarbell_GoesByAPairOfPlates_AndTheScreenSaysWhoseWeightItIs()
    {
        var session = await Session(SetWorkouts.BarbellFullBody);

        session.IsWeightShown.Should().BeTrue();
        session.WeightCaption.Should().Be("вага штанги з грифом");

        TheUserTypes("40");
        await session.EnterWeightCommand.ExecuteAsync(null);
        session.IncreaseWeightCommand.Execute(null);
        session.Weight.Should().Be(42.5);
        session.DecreaseWeightCommand.Execute(null);
        session.DecreaseWeightCommand.Execute(null);
        session.Weight.Should().Be(37.5);
        _dialogs.Verify(
            d => d.ShowNumberPromptAsync(
                "Присідання зі штангою", AppResources.WorkoutLoadPromptBarbell,
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), 6),
            Times.Once);

        // A dumbbell's weight is asked for and stepped as it was.
        var dumbbells = await Session(SetWorkouts.DumbbellFullBody);
        dumbbells.WeightCaption.Should().Be("вага однієї гантелі");
        TheUserTypes("8");
        await dumbbells.EnterWeightCommand.ExecuteAsync(null);
        dumbbells.IncreaseWeightCommand.Execute(null);
        dumbbells.Weight.Should().Be(8.5);
    }

    [Fact]
    public async Task TheScreenOfAWorkoutWithDumbbells_OffersNoLevel_AndSaysHowHeavyToTake()
    {
        await Change(profile => profile.WorkoutBarLevel = WorkoutLevel.Advanced);

        var page = await Page(SetWorkouts.DumbbellUpper);

        page.Title.Should().Be("Гантелі: верх");
        page.About.Should().Be("Груди, спина, плечі й руки");
        page.IsLevelOffered.Should().BeFalse();
        page.IsWeightHinted.Should().BeTrue();
        page.Rows.Select(r => (r.Name, r.SetsText)).Should().Equal(
            ("Жим гантелей лежачи на підлозі", "3 × 12"),
            ("Тяга гантелей у нахилі", "3 × 12"),
            ("Жим гантелей стоячи", "3 × 10"),
            ("Згинання рук із гантелями", "3 × 12"),
            ("Французький жим із гантелями лежачи", "3 × 12"));
        page.ExerciseId.Should().Be("dumbbell-floor-press");
        page.IsWarmupOffered.Should().BeTrue();

        // A press on a level that is not shown changes nothing: the level of the bar stays the person's.
        await page.SelectLevelCommand.ExecuteAsync(page.Levels[0]);
        (await _profiles.GetUserProfileAsync()).WorkoutBarLevel.Should().Be(WorkoutLevel.Advanced);

        // The bar keeps its level and has no word about a weight.
        var bar = await Page();
        bar.IsLevelOffered.Should().BeTrue();
        bar.IsWeightHinted.Should().BeFalse();
    }

    [Fact]
    public async Task AWorkoutWithDumbbells_GoesSetBySet_AndStandsInTheDiaryUnderItsName()
    {
        var session = await Session(SetWorkouts.DumbbellLowerCore);

        session.ExerciseId.Should().Be("goblet-squat");
        session.StageText.Should().Be("Вправа 1 із 5 · підхід 1 із 3");
        session.AmountText.Should().Be("12");

        // Four exercises of repetitions in three sets each, closed with "Done".
        await Do(session, 12);

        session.ExerciseId.Should().Be("plank");
        session.AmountText.Should().Be("0:30");

        // Three planks of thirty seconds, each after its "get ready".
        for (var hold = 0; hold < 3; hold++)
        {
            await session.PrimaryCommand.ExecuteAsync(null);
            Pass(5);
            Pass(30);
            session.SkipRestCommand.Execute(null);
        }

        await session.Closed;

        var kept = (await _workouts.GetSessionsAsync()).Single();
        kept.WorkoutId.Should().Be(SetWorkouts.DumbbellLowerCore);
        kept.ExercisesDone.Should().Be(15);
        kept.Outcome.Should().Be(WorkoutOutcome.Completed);
        WorkoutText.SessionName(kept).Should().Be("Гантелі: низ і кор");
        _habit.Verify(h => h.MarkAsync(It.Is<WorkoutSessionRecord>(s => s.Id == kept.Id)), Times.Once);
    }

    // ---- The weight, with its history (the owner, 2026-12-20) ---------------------

    [Fact]
    public async Task ASetWithDumbbells_CarriesItsWeight_AndTheWeightIsWrittenBesideTheSession()
    {
        var session = await Session(SetWorkouts.DumbbellLowerCore);

        // Never done before: the row under the number only asks for the weight.
        session.IsWeightShown.Should().BeTrue();
        session.HasWeight.Should().BeFalse();
        session.WeightText.Should().Be("Вказати вагу");

        TheUserTypes("7,5");
        await session.EnterWeightCommand.ExecuteAsync(null);
        session.Weight.Should().Be(7.5);
        session.WeightText.Should().Be("7,5 кг");

        session.IncreaseWeightCommand.Execute(null);
        session.WeightText.Should().Be("8 кг");
        await Do(session, 1);

        // The next set of the exercise keeps the weight; a step lighter for the two that are left.
        session.Weight.Should().Be(8);
        session.DecreaseWeightCommand.Execute(null);
        await Do(session, 2);

        // Another exercise has a weight of its own, none yet; its sets are closed without one.
        session.ExerciseId.Should().Be("dumbbell-lunge");
        session.IsWeightShown.Should().BeTrue();
        session.HasWeight.Should().BeFalse();
        await Do(session, 3);

        // A weight given at the first set stands for every set of the exercise.
        session.ExerciseId.Should().Be("dumbbell-deadlift");
        TheUserTypes("20");
        await session.EnterWeightCommand.ExecuteAsync(null);
        await Do(session, 3);

        await Do(session, 3);

        // A plank among the dumbbells is done without a weight: no row asks for one.
        session.ExerciseId.Should().Be("plank");
        session.IsWeightShown.Should().BeFalse();
        session.HasWeight.Should().BeFalse();

        await session.CloseCommand.ExecuteAsync(null);
        await session.Closed;

        var kept = (await _workouts.GetSessionsAsync()).Single();
        kept.ExercisesDone.Should().Be(12);
        var row = (await _loads.GetAllAsync()).Should().ContainSingle().Subject;
        row.Id.Should().Be(kept.Id);
        row.Date.Should().Be(kept.Date);
        row.WorkoutId.Should().Be(SetWorkouts.DumbbellLowerCore);
        row.Sets.Select(set => (set.ExerciseId, set.Number, set.Amount, set.WeightKg)).Should().Equal(
            ("goblet-squat", 1, 12, 8.0),
            ("goblet-squat", 2, 12, 7.5),
            ("goblet-squat", 3, 12, 7.5),
            ("dumbbell-deadlift", 1, 12, 20.0),
            ("dumbbell-deadlift", 2, 12, 20.0),
            ("dumbbell-deadlift", 3, 12, 20.0));

        // The next time the screen starts from what the exercise was last done with.
        var again = await Session(SetWorkouts.DumbbellLowerCore);
        again.Weight.Should().Be(7.5);
        again.WeightText.Should().Be("7,5 кг");
    }

    [Fact]
    public async Task TheWeightTyped_AnEmptyFieldTakesItAway_AndBackingOutOrANonNumberChangesNothing()
    {
        var session = await Session(SetWorkouts.DumbbellFullBody);

        TheUserTypes("10");
        await session.EnterWeightCommand.ExecuteAsync(null);
        session.Weight.Should().Be(10);

        TheUserTypes(null);
        await session.EnterWeightCommand.ExecuteAsync(null);
        session.Weight.Should().Be(10, "the person backed out of the window");

        TheUserTypes("ten");
        await session.EnterWeightCommand.ExecuteAsync(null);
        session.Weight.Should().Be(10, "what is not a number is no answer");

        // The window is the exercise's, and opens with the weight in it: a correction, not a retyping.
        _dialogs.Verify(
            d => d.ShowNumberPromptAsync(
                "Кубкові присідання з гантеллю", AppResources.WorkoutLoadPrompt,
                It.IsAny<string>(), It.IsAny<string>(), "10", 6),
            Times.Exactly(2));

        TheUserTypes(string.Empty);
        await session.EnterWeightCommand.ExecuteAsync(null);
        session.HasWeight.Should().BeFalse();
        session.WeightText.Should().Be("Вказати вагу");

        // A set closed without a weight is a set done, and leaves no row of weights.
        await Do(session, 1);
        await session.CloseCommand.ExecuteAsync(null);
        await session.Closed;

        (await _workouts.GetSessionsAsync()).Should().ContainSingle();
        (await _loads.GetAllAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task ASessionOnTheBar_ShowsNoWeight_AndWritesNone()
    {
        var session = await Session();

        session.IsWeightShown.Should().BeFalse();
        session.IncreaseWeightCommand.Execute(null);
        await session.EnterWeightCommand.ExecuteAsync(null);
        session.Weight.Should().BeNull();
        _dialogs.Verify(
            d => d.ShowNumberPromptAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>()),
            Times.Never);

        await Do(session, 2);
        await session.CloseCommand.ExecuteAsync(null);
        await session.Closed;

        (await _workouts.GetSessionsAsync()).Should().ContainSingle();
        (await _loads.GetAllAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task TheScreenOfAWorkoutWithDumbbells_ShowsWhatEveryExerciseWasLastDoneWith_AndHowTheWeightGrew()
    {
        await Lifted(new DateTime(2026, 12, 1), ("goblet-squat", [6, 6, 8]), ("dumbbell-row", [10, 10, 10]));
        await Lifted(new DateTime(2026, 12, 4), ("goblet-squat", [8, 10, 8]));

        var page = await Page(SetWorkouts.DumbbellFullBody);

        page.IsLoadShown.Should().BeTrue();
        page.Rows.Select(r => (r.ExerciseId, r.WeightText)).Should().Equal(
            ("goblet-squat", "8 кг"),
            ("dumbbell-row", "10 кг"),
            ("dumbbell-floor-press", ""),
            ("dumbbell-deadlift", ""),
            ("dumbbell-shoulder-press", ""));
        page.Rows[0].Spoken.Should().Be("Кубкові присідання з гантеллю, 3 × 12, 8 кг");
        page.Rows[2].Spoken.Should().Be("Жим гантелей лежачи на підлозі, 3 × 12");

        // The card speaks of the exercise on the figure: the first one. Two days make a line.
        page.LoadExerciseName.Should().Be("Кубкові присідання з гантеллю");
        page.LoadSummary.Should().Be("Остання: 8 кг · Найбільша: 10 кг");
        page.HasLoadNote.Should().BeFalse();
        page.HasLoadChart.Should().BeTrue();
        page.LoadPoints.Select(p => (p.Date, p.Valence, p.HasData)).Should().Equal(
            (new DateTime(2026, 12, 1), 8.0, true),
            (new DateTime(2026, 12, 4), 10.0, true));
        page.LoadChartMin.Should().Be(7);
        page.LoadChartMax.Should().Be(11);
        page.LoadDays.Select(d => (d.DateText, d.WeightsText)).Should().Equal(
            ("4 грудня", "8 · 10 · 8 кг"),
            ("1 грудня", "6 · 6 · 8 кг"));

        // One day is numbers without a line.
        page.ShowExerciseCommand.Execute(page.Rows[1]);
        page.LoadExerciseName.Should().Be("Тяга гантелей у нахилі");
        page.LoadSummary.Should().Be("Остання: 10 кг · Найбільша: 10 кг");
        page.HasLoadChart.Should().BeFalse();
        page.LoadDays.Should().ContainSingle().Which.WeightsText.Should().Be("10 · 10 · 10 кг");

        // An exercise never done with a weight says where the weight is given.
        page.ShowExerciseCommand.Execute(page.Rows[2]);
        page.HasLoadSummary.Should().BeFalse();
        page.LoadNote.Should().Be("Вкажіть вагу під час підходу, і тут буде видно, як вона росте");
        page.HasLoadChart.Should().BeFalse();
        page.LoadDays.Should().BeEmpty();
    }

    [Fact]
    public async Task TheCardOfTheWeight_SaysOfAPlankThatItHasNone_AndTheBarHasNoSuchCard()
    {
        var page = await Page(SetWorkouts.DumbbellLowerCore);

        page.IsLoadShown.Should().BeTrue();
        page.ShowExerciseCommand.Execute(page.Rows.Single(r => r.ExerciseId == "plank"));
        page.LoadExerciseName.Should().Be("Планка на передпліччях");
        page.LoadNote.Should().Be("Цю вправу роблять без ваги");
        page.HasLoadSummary.Should().BeFalse();

        var bar = await Page();
        bar.IsLoadShown.Should().BeFalse();
        bar.HasLoadNote.Should().BeFalse();
        bar.Rows.Should().OnlyContain(r => !r.HasWeight);
    }

    [Fact]
    public void TheBeginner_GetsTheEasierForms_AndTheOthersTheMovementItself()
    {
        Basics.ExercisesAt(WorkoutLevel.Beginner).Select(e => e.ExerciseId)
            .Should().Equal("inverted-row", "floor-dips", "hanging-knee-raise", "dead-hang");
        Basics.ExercisesAt(WorkoutLevel.Intermediate).Select(e => e.ExerciseId)
            .Should().Equal("pull-up", "bar-dip", "hanging-knee-raise", "dead-hang");
        Basics.ExercisesAt(WorkoutLevel.Advanced).Select(e => e.ExerciseId)
            .Should().Equal("pull-up", "bar-dip", "hanging-knee-raise", "dead-hang");

        var pull = SetWorkouts.Find(SetWorkouts.BarPullCore)!;
        pull.ExercisesAt(WorkoutLevel.Beginner).Select(e => e.ExerciseId)
            .Should().Equal("inverted-row", "hanging-knee-raise", "dead-hang");
        pull.ExercisesAt(WorkoutLevel.Intermediate).Select(e => e.ExerciseId)
            .Should().Equal("pull-up", "inverted-row", "hanging-knee-raise", "dead-hang");

        var push = SetWorkouts.Find(SetWorkouts.BarPushCore)!;
        push.ExercisesAt(WorkoutLevel.Beginner).Select(e => e.ExerciseId)
            .Should().Equal("floor-dips", "knee-push-up", "hanging-knee-raise", "plank");
        push.ExercisesAt(WorkoutLevel.Advanced).Select(e => e.ExerciseId)
            .Should().Equal("bar-dip", "push-up", "hanging-knee-raise", "plank");
    }

    [Fact]
    public void APlan_IsThreeSetsOfEveryExercise_WithTheLongerRestBeforeAnotherExercise()
    {
        var plan = SetWorkoutPlanner.Plan(Basics, WorkoutLevel.Intermediate);

        plan.WorkoutId.Should().Be(SetWorkouts.BarBasics);
        plan.ExerciseCount.Should().Be(4);
        plan.Sets.Should().HaveCount(12);
        plan.Sets.Select(s => s.ExerciseId).Distinct().Should().Equal("pull-up", "bar-dip", "hanging-knee-raise", "dead-hang");
        plan.Sets.Take(3).Select(s => s.Planned).Should().Equal(5, 5, 5);
        plan.Sets.Take(3).Select(s => s.Number).Should().Equal(1, 2, 3);
        plan.Sets.Select(s => s.Of).Should().OnlyContain(of => of == 3);
        plan.Sets.Select(s => s.ExerciseNumber).Should().Equal(1, 1, 1, 2, 2, 2, 3, 3, 3, 4, 4, 4);
        plan.Sets.Select(s => s.RestSeconds).Should().Equal(60, 60, 90, 60, 60, 90, 60, 60, 90, 60, 60, 0);
        plan.Sets[^1].Unit.Should().Be(ProgressionUnit.Seconds);
        plan.Sets[^1].Planned.Should().Be(30);

        // 3 x (5 + 6 + 10) repetitions of three seconds, 3 x (5 + 30) seconds of holds, and the rests.
        plan.EstimatedSeconds.Should().Be(3 * 21 * 3 + 3 * 35 + 8 * 60 + 3 * 90);
    }

    [Theory]
    [InlineData("uk")]
    [InlineData("en")]
    public void EveryWorkout_HasItsNameAndItsLine_InBothLanguages(string language)
    {
        AppResources.Culture = new CultureInfo(language);

        foreach (var workout in SetWorkouts.All)
        {
            WorkoutText.WorkoutName(workout.Id).Should().NotBe(workout.Id, $"{workout.Id} has no name in '{language}'");
            WorkoutText.WorkoutAbout(workout.Id).Should().NotBeEmpty($"{workout.Id} has no line in '{language}'");
        }
    }

    [Fact]
    public void TheWords_SayTheSetsTheStageAndTheLength()
    {
        SetWorkoutText.Sets(ProgressionUnit.Reps, 3, 8).Should().Be("3 × 8");
        SetWorkoutText.Sets(ProgressionUnit.Seconds, 3, 30).Should().Be("3 × 0:30");
        SetWorkoutText.Length(1008).Should().Be("≈ 17 хв");
        SetWorkoutText.Length(10).Should().Be("≈ 1 хв", "never none");
        SetWorkoutText.Rest().Should().Be("Відпочинок: 60 с між підходами, 90 с між вправами");

        var plan = SetWorkoutPlanner.Plan(Basics, WorkoutLevel.Beginner);
        SetWorkoutText.Stage(plan.Sets[4], plan.ExerciseCount).Should().Be("Вправа 2 із 4 · підхід 2 із 3");
    }

    [Fact]
    public void ARow_OfTheDiary_CountsBySets_AndIsWrittenAtTheGentlestPace()
    {
        var plan = SetWorkoutPlanner.Plan(Basics, WorkoutLevel.Advanced);
        var start = _clock.GetUtcNow();

        var whole = SetWorkoutSessions.RecordOf(plan, 12, start, start.AddMinutes(18));
        whole.WorkoutId.Should().Be(SetWorkouts.BarBasics);
        whole.Outcome.Should().Be(WorkoutOutcome.Completed);
        whole.Counts.Should().BeTrue();
        whole.ActiveSeconds.Should().Be(18 * 60);
        whole.Level.Should().Be(WorkoutLevel.Beginner, "the time is mostly rest: the energy told to Health is worked out from the pace");
        whole.Source.Should().Be(WorkoutSource.Phone);
        WorkoutText.SessionName(whole).Should().Be("Турнік і бруси: основа");
        SetWorkoutSessions.IsOne(whole).Should().BeTrue();

        var half = SetWorkoutSessions.RecordOf(plan, 6, start, start.AddMinutes(9));
        half.Outcome.Should().Be(WorkoutOutcome.EndedEarly);
        half.Counts.Should().BeTrue("half of the sets is a workout done");

        SetWorkoutSessions.RecordOf(plan, 5, start, start.AddMinutes(8)).Counts.Should().BeFalse();
        SetWorkoutSessions.IsOne(new WorkoutSessionRecord { WorkoutId = "classic-circuit" }).Should().BeFalse();
    }

    [Fact]
    public async Task HowAWorkoutBySetsFelt_SaysNothingAboutThePaceOfTheCircuits()
    {
        await Change(profile => profile.WorkoutLevel = WorkoutLevel.Intermediate);
        var plan = SetWorkoutPlanner.Plan(Basics, WorkoutLevel.Beginner);
        foreach (var offset in new[] { 0, 2 })
        {
            var start = _clock.GetUtcNow().AddDays(offset);
            var session = SetWorkoutSessions.RecordOf(plan, 12, start, start.AddMinutes(17));
            session.Level = WorkoutLevel.Intermediate;
            session.Rating = WorkoutRating.Hard;
            await _workouts.SaveSessionAsync(session);
        }

        (await _workouts.GetOverviewAsync(_clock.GetLocalNow().Date.AddDays(2))).LevelAdvice.Should().Be(WorkoutLevelAdvice.None);
    }

    // ---- The screen before the start ---------------------------------------------

    [Fact]
    public async Task TheScreen_ListsTheExercisesOfThePersonsLevel_WithTheirSets()
    {
        var page = await Page();

        page.Title.Should().Be("Турнік і бруси: основа");
        page.About.Should().Be("Тяга, жим, прес і хват: усього потроху");
        page.Rows.Select(r => r.ExerciseId).Should().Equal("inverted-row", "floor-dips", "hanging-knee-raise", "dead-hang");
        page.Rows.Select(r => r.SetsText).Should().Equal("3 × 8", "3 × 8", "3 × 6", "3 × 0:15");
        page.Rows.Select(r => r.Number).Should().Equal(1, 2, 3, 4);
        page.Rows[0].Name.Should().Be(WorkoutText.ExerciseName("inverted-row"));
        page.ExerciseId.Should().Be("inverted-row", "the figure shows the first exercise");
        page.Rows.Single(r => r.IsShown).ExerciseId.Should().Be("inverted-row");
        page.Levels.Single(l => l.IsSelected).Level.Should().Be(WorkoutLevel.Beginner);
        page.LengthText.Should().Be("4 вправи · ≈ 17 хв");
        page.RestText.Should().Be("Відпочинок: 60 с між підходами, 90 с між вправами");
        page.HowText.Should().Be("Кожна вправа у 3 підходи. Після підходу «Готово» і відлік відпочинку");
        page.IsWarmupOffered.Should().BeTrue();
        page.IsWarmupOn.Should().BeFalse();
        page.WarmupText.Should().Be("4 вправи · 1:20");
        page.IsStretchOffered.Should().BeTrue();
        page.StretchText.Should().Be("4 вправи · 2:00");
        page.StartText.Should().Be("Почати");
        page.IsLocked.Should().BeFalse();
    }

    [Fact]
    public async Task TheLevelOfTheBar_IsChosenOnTheScreen_AndLeavesThePaceOfTheCircuitsAlone()
    {
        await Change(profile => profile.WorkoutLevel = WorkoutLevel.Advanced);
        var page = await Page();

        await page.SelectLevelCommand.ExecuteAsync(page.Levels.Single(l => l.Level == WorkoutLevel.Intermediate));

        var profile = await _profiles.GetUserProfileAsync();
        profile.WorkoutBarLevel.Should().Be(WorkoutLevel.Intermediate);
        profile.WorkoutLevel.Should().Be(WorkoutLevel.Advanced, "the pace of the circuits is another answer");
        page.Levels.Single(l => l.IsSelected).Level.Should().Be(WorkoutLevel.Intermediate);
        page.Rows.Select(r => r.ExerciseId).Should().Equal("pull-up", "bar-dip", "hanging-knee-raise", "dead-hang");
        page.Rows.Select(r => r.SetsText).Should().Equal("3 × 5", "3 × 6", "3 × 10", "3 × 0:30");
        page.ExerciseId.Should().Be("pull-up", "the exercise the figure showed is not of this level");
    }

    [Fact]
    public async Task APressedRow_PutsItsExerciseOnTheFigure_AndALevelThatStillDoesItKeepsItThere()
    {
        var page = await Page();

        page.ShowExerciseCommand.Execute(page.Rows[3]);

        page.ExerciseId.Should().Be("dead-hang");
        page.Rows.Single(r => r.IsShown).ExerciseId.Should().Be("dead-hang");

        await page.SelectLevelCommand.ExecuteAsync(page.Levels.Single(l => l.Level == WorkoutLevel.Advanced));

        page.ExerciseId.Should().Be("dead-hang");
        page.Rows.Single(r => r.IsShown).ExerciseId.Should().Be("dead-hang");
    }

    [Fact]
    public async Task TheWarmupAndTheStretch_AreTheAnswersOfTheWholeModule_AndTheLengthFollowsThem()
    {
        var page = await Page();

        await page.ToggleWarmupCommand.ExecuteAsync(null);

        page.IsWarmupOn.Should().BeTrue();
        (await _profiles.GetUserProfileAsync()).IsWorkoutWarmupEnabled.Should().BeTrue();
        page.LengthText.Should().Be("4 вправи · ≈ 18 хв", "1008 seconds and 80 of the warm-up");

        await page.ToggleStretchCommand.ExecuteAsync(null);

        page.IsStretchOn.Should().BeTrue();
        (await _profiles.GetUserProfileAsync()).IsWorkoutStretchEnabled.Should().BeTrue();
        page.LengthText.Should().Be("4 вправи · ≈ 20 хв", "and 120 of the stretch");
    }

    [Fact]
    public async Task Start_LeadsIntoTheSession_AfterTheHealthNoticeOfTheFirstTime()
    {
        var page = await Page();

        await page.StartCommand.ExecuteAsync(null);

        _dialogs.Verify(d => d.ShowConfirmationAsync(
            AppResources.WorkoutDisclaimerTitle, AppResources.WorkoutDisclaimerText,
            AppResources.WorkoutDisclaimerAccept, AppResources.WorkoutDisclaimerCancel), Times.Once);
        (await _profiles.GetUserProfileAsync()).WorkoutDisclaimerAcceptedAt.Should().NotBeNull();
        _navigation.Verify(n => n.NavigateToAsync(
            WorkoutRoutes.SetWorkoutSession,
            It.Is<IDictionary<string, object>>(p => (string)p[WorkoutRoutes.SetWorkoutParameter] == SetWorkouts.BarBasics)), Times.Once);

        // The second time nobody is asked.
        await page.StartCommand.ExecuteAsync(null);
        _dialogs.Verify(d => d.ShowConfirmationAsync(
            AppResources.WorkoutDisclaimerTitle, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Once);
    }

    [Fact]
    public async Task TheHealthNoticeDeclined_LeavesThePersonOnTheScreen()
    {
        _dialogs.Setup(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(false);
        var page = await Page();

        await page.StartCommand.ExecuteAsync(null);

        (await _profiles.GetUserProfileAsync()).WorkoutDisclaimerAcceptedAt.Should().BeNull();
        _navigation.Verify(n => n.NavigateToAsync(It.IsAny<string>(), It.IsAny<IDictionary<string, object>>()), Times.Never);
    }

    [Fact]
    public async Task WithoutPlus_TheScreenShowsTheWorkout_AndTheWayInLeadsToThePlusScreen()
    {
        _gate.SetupGet(g => g.IsPlusNeeded).Returns(true);
        var page = await Page();

        page.Rows.Should().HaveCount(4, "the showcase: what the workout holds is seen by everyone");
        page.IsLocked.Should().BeTrue();
        page.StartText.Should().Be("Відкрити з Plus");

        await page.StartCommand.ExecuteAsync(null);

        _paywalls.Should().Equal(PaywallReason.PlusNeeded);
        _navigation.Verify(n => n.NavigateToAsync(It.IsAny<string>(), It.IsAny<IDictionary<string, object>>()), Times.Never);
    }

    [Fact]
    public async Task AReadOnlyDiary_StartsNothing_AndIsShownWhy()
    {
        _access.SetupGet(a => a.CanWrite).Returns(false);
        var page = await Page();

        await page.StartCommand.ExecuteAsync(null);

        _paywalls.Should().Equal(PaywallReason.WriteBlocked);
        _navigation.Verify(n => n.NavigateToAsync(It.IsAny<string>(), It.IsAny<IDictionary<string, object>>()), Times.Never);
    }

    // ---- The session ----------------------------------------------------------------

    [Fact]
    public async Task ASession_GoesSetBySet_WithARestAfterEach()
    {
        var session = await Session();

        session.Title.Should().Be("Турнік і бруси: основа");
        session.Phase.Should().Be(SetSessionPhase.Set);
        session.StageText.Should().Be("Вправа 1 із 4 · підхід 1 із 3");
        session.ExerciseId.Should().Be("inverted-row");
        session.AmountText.Should().Be("8");
        session.HintText.Should().BeEmpty("no set of a workout by sets is open");
        session.ButtonText.Should().Be("Готово");
        session.IsFigurePlaying.Should().BeTrue();
        _timer.Interval.Should().Be(SetSessionViewModel.TickInterval);

        await session.PrimaryCommand.ExecuteAsync(null);

        session.Phase.Should().Be(SetSessionPhase.Rest);
        session.StageText.Should().Be("Відпочинок");
        session.ClockText.Should().Be("60");
        session.NextText.Should().Be("Далі: 8");
        session.ExerciseId.Should().Be("inverted-row");
        session.IsFigurePlaying.Should().BeFalse("the same exercise follows: the figure rests too");

        Pass(60);

        session.Phase.Should().Be(SetSessionPhase.Set);
        session.StageText.Should().Be("Вправа 1 із 4 · підхід 2 із 3");
    }

    [Fact]
    public async Task TheRestBeforeAnotherExercise_IsLonger_AndAlreadyShowsIt()
    {
        var session = await Session();
        await Do(session, 2);

        await session.PrimaryCommand.ExecuteAsync(null);

        session.Phase.Should().Be(SetSessionPhase.Rest);
        session.ClockText.Should().Be("90");
        session.ExerciseId.Should().Be("floor-dips");
        session.ExerciseName.Should().Be(WorkoutText.ExerciseName("floor-dips"));
        session.NextText.Should().Be("Далі: " + WorkoutText.ExerciseName("floor-dips") + " · 8");
        session.IsFigurePlaying.Should().BeTrue("the person sees what they are about to do");

        session.SkipRestCommand.Execute(null);

        session.Phase.Should().Be(SetSessionPhase.Set);
        session.StageText.Should().Be("Вправа 2 із 4 · підхід 1 із 3");
        session.ExerciseId.Should().Be("floor-dips");
    }

    [Fact]
    public async Task AHold_IsKeptByTheClock_AndEndsByItself()
    {
        var session = await Session();
        await Do(session, 9);

        session.ExerciseId.Should().Be("dead-hang");
        session.StageText.Should().Be("Вправа 4 із 4 · підхід 1 із 3");
        session.AmountText.Should().Be("0:15");
        session.ButtonText.Should().Be("Почати");

        await session.PrimaryCommand.ExecuteAsync(null);

        session.Phase.Should().Be(SetSessionPhase.GetReady);
        session.ButtonText.Should().Be("Стоп");

        Pass(5);

        session.Phase.Should().Be(SetSessionPhase.Hold);
        session.StageText.Should().Be("Вправа 4 із 4 · підхід 1 із 3");
        session.IsWorking.Should().BeTrue();

        Pass(15);

        session.Phase.Should().Be(SetSessionPhase.Rest, "fifteen seconds held in full close the set");
        session.ClockText.Should().Be("60");
    }

    [Fact]
    public async Task TheLastSet_EndsTheSession_AndTheWorkoutIsWrittenIntoTheDiary()
    {
        var session = await Session();
        await Do(session, 9);

        // Three holds of fifteen seconds, each after its "get ready".
        for (var hold = 0; hold < 3; hold++)
        {
            await session.PrimaryCommand.ExecuteAsync(null);
            Pass(5);
            Pass(15);
            session.SkipRestCommand.Execute(null);
        }

        await session.Closed;

        var kept = (await _workouts.GetSessionsAsync()).Single();
        kept.WorkoutId.Should().Be(SetWorkouts.BarBasics);
        kept.ExercisesPlanned.Should().Be(12);
        kept.ExercisesDone.Should().Be(12);
        kept.Outcome.Should().Be(WorkoutOutcome.Completed);
        kept.Counts.Should().BeTrue();
        _habit.Verify(h => h.MarkAsync(It.Is<WorkoutSessionRecord>(s => s.Id == kept.Id)), Times.Once);

        var given = SummaryParameters();
        given.Should().NotBeNull("a workout that was done ends with its summary");
        ((WorkoutSessionRecord)given![WorkoutRoutes.SessionParameter]).Id.Should().Be(kept.Id);
        given.Should().NotContainKey(WorkoutRoutes.ProgressionParameter);
        _cues.Played.Should().Contain(WorkoutSignal.Finish);
        _cues.Released.Should().Be(1);
        _screen.Verify(s => s.KeepAwake(false), Times.Once);
    }

    [Fact]
    public async Task LeftAfterAFewSets_TheSessionAsks_AndKeepsWhatWasDone()
    {
        var session = await Session();
        await Do(session, 3);

        await session.CloseCommand.ExecuteAsync(null);
        await session.Closed;

        _dialogs.Verify(d => d.ShowConfirmationAsync(
            "Турнік і бруси: основа", AppResources.WorkoutProgressionEndQuestion,
            AppResources.WorkoutProgressionEndYes, AppResources.WorkoutProgressionEndNo), Times.Once);
        var kept = (await _workouts.GetSessionsAsync()).Single();
        kept.ExercisesDone.Should().Be(3);
        kept.Outcome.Should().Be(WorkoutOutcome.EndedEarly);
        kept.Counts.Should().BeFalse("three sets of twelve are no workout done");
        SummaryParameters().Should().NotBeNull();
    }

    [Fact]
    public async Task LeftBeforeTheFirstSet_NothingIsWritten()
    {
        var session = await Session();

        await session.CloseCommand.ExecuteAsync(null);
        await session.Closed;

        (await _workouts.GetSessionsAsync()).Should().BeEmpty();
        _dialogs.Verify(d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        _navigation.Verify(n => n.NavigateBackAsync(), Times.Once);
        SummaryParameters().Should().BeNull();
    }

    [Fact]
    public async Task WithTheWarmupOn_TheSessionBeginsWithTheWorkoutsOwn()
    {
        await Change(profile => profile.IsWorkoutWarmupEnabled = true);
        var session = await Session();

        session.Phase.Should().Be(SetSessionPhase.Warmup);
        session.ExerciseId.Should().Be(Basics.Warmup[0]);
        session.StageText.Should().Be(AppResources.WorkoutSessionGetReady);

        Pass(5);

        session.StageText.Should().Be("Розминка · 1 із 4");
        session.IsWorking.Should().BeTrue();

        for (var move = 1; move < 4; move++)
        {
            Pass(20);
            session.ExerciseId.Should().Be(Basics.Warmup[move]);
        }

        session.NextText.Should().Be("Далі: " + WorkoutText.ExerciseName("inverted-row"));

        Pass(20);

        session.Phase.Should().Be(SetSessionPhase.Set);
        session.ExerciseId.Should().Be("inverted-row");
    }

    [Fact]
    public async Task WithTheStretchOn_TheSessionEndsWithIt_AndThenTheWorkoutIsWritten()
    {
        await Change(profile =>
        {
            profile.IsWorkoutStretchEnabled = true;
            profile.WorkoutBarLevel = WorkoutLevel.Intermediate;
        });
        var session = await Session(SetWorkouts.BarPullCore);
        var stretch = SetWorkoutText.Stretch(_catalog);
        stretch.Should().HaveCount(4);

        await Do(session, 9);
        for (var hold = 0; hold < 3; hold++)
        {
            await session.PrimaryCommand.ExecuteAsync(null);
            Pass(5);
            Pass(30);
            session.SkipRestCommand.Execute(null);
        }

        session.Phase.Should().Be(SetSessionPhase.Stretch);
        session.IsStretch.Should().BeTrue();
        session.ExerciseId.Should().Be(stretch[0]);
        session.StageText.Should().Be(AppResources.WorkoutSessionGetReady);
        (await _workouts.GetSessionsAsync()).Should().BeEmpty("the workout is written when the screen is left");

        Pass(5);

        session.StageText.Should().Be("Розтяжка · 1 із 4");
        session.NextText.Should().Be("Далі: " + WorkoutText.ExerciseName(stretch[1]));

        Pass(30);
        Pass(30);
        Pass(30);

        session.StageText.Should().Be("Розтяжка · 4 із 4");
        session.NextText.Should().BeEmpty("nothing follows the last move");

        Pass(30);
        await session.Closed;

        var kept = (await _workouts.GetSessionsAsync()).Single();
        kept.ExercisesDone.Should().Be(12);
        kept.Outcome.Should().Be(WorkoutOutcome.Completed);
        SummaryParameters().Should().NotBeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheStretch_CanBePassedBy_AndTheCrossAsksNothingThroughIt(bool byTheCross)
    {
        await Change(profile => profile.IsWorkoutStretchEnabled = true);

        var session = await Session();
        await Do(session, 9);
        for (var hold = 0; hold < 3; hold++)
        {
            await session.PrimaryCommand.ExecuteAsync(null);
            Pass(5);
            Pass(15);
            session.SkipRestCommand.Execute(null);
        }

        session.Phase.Should().Be(SetSessionPhase.Stretch);
        if (byTheCross) await session.CloseCommand.ExecuteAsync(null);
        else await session.SkipStretchCommand.ExecuteAsync(null);
        await session.Closed;

        (await _workouts.GetSessionsAsync()).Single().ExercisesDone.Should().Be(12);
        _dialogs.Verify(
            d => d.ShowConfirmationAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()),
            Times.Never,
            "every set is done: there is nothing left to lose");
        SummaryParameters().Should().NotBeNull();
    }

    [Fact]
    public async Task AWorkoutTheAppDoesNotHave_IsLeftAtOnce()
    {
        var session = await Session("no-such-workout");

        await session.Closed;
        session.Phase.Should().Be(SetSessionPhase.Loading);
        _navigation.Verify(n => n.NavigateBackAsync(), Times.Once);
    }

    // ---- The cards on the leaf of programs -----------------------------------------

    [Theory]
    [InlineData(WorkoutLevel.Beginner)]
    [InlineData(WorkoutLevel.Intermediate)]
    [InlineData(WorkoutLevel.Advanced)]
    public async Task NoTwoCardsOfAKind_ShareAPicture_AndEachShowsWhatTheLevelDoes(WorkoutLevel level)
    {
        await Change(profile => profile.WorkoutBarLevel = level);
        var leaf = Leaf();
        leaf.Show(await _profiles.GetUserProfileAsync(), id => id + ".png");

        foreach (var section in leaf.Sections)
        {
            section.Cards.Select(c => c.ExerciseId).Should().OnlyHaveUniqueItems(
                "two cards under one picture read as one workout listed twice");
            section.Cards.Should().OnlyContain(
                c => c.Workout.ExercisesAt(level).Any(e => e.ExerciseId == c.ExerciseId),
                "a card pictures an exercise the person will do");
        }
    }

    [Fact]
    public async Task TheLeaf_HasTheWorkoutsOfTheBarAndOfTheWeights_EachKindUnderItsName()
    {
        var leaf = Leaf();

        leaf.HasSections.Should().BeTrue();
        leaf.Sections.Select(s => s.Equipment).Should().Equal(WorkoutEquipment.BarAndDips, WorkoutEquipment.Weights);
        var section = leaf.Sections[0];
        section.Title.Should().Be("Турнік і бруси");
        section.Cards.Select(c => c.Name).Should().Equal("Турнік і бруси: основа", "Турнік: тяга і кор", "Бруси: жим і кор");
        leaf.Has(WorkoutEquipment.BarAndDips).Should().BeTrue();
        leaf.Has(WorkoutEquipment.Weights).Should().BeTrue();

        // The owner, 2026-12-20: one section "Dumbbells and barbell", open with three workouts with dumbbells.
        var weights = leaf.Sections[1];
        weights.Title.Should().Be("Гантелі та штанга");
        weights.Cards.Select(c => c.Name).Should().Equal(
            "Гантелі: усе тіло", "Гантелі: верх", "Гантелі: низ і кор",
            "Штанга: усе тіло", "Штанга: верх", "Штанга: низ і кор");

        leaf.Show(await _profiles.GetUserProfileAsync(), id => id + ".png");

        weights.Cards.Select(c => c.ExerciseId).Should().Equal(
            "goblet-squat", "dumbbell-floor-press", "dumbbell-lunge",
            "barbell-squat", "barbell-floor-press", "barbell-lunge");
        weights.Cards.Should().OnlyContain(c => c.ExercisesText == "5 вправ");
        weights.Cards.Select(c => c.LengthText).Should().OnlyContain(text => text.StartsWith("≈ "));

        var basics = section.Cards[0];
        basics.ExerciseId.Should().Be("inverted-row");
        basics.Picture.Should().Be("inverted-row.png");
        basics.ExercisesText.Should().Be("4 вправи");
        basics.LengthText.Should().Be("≈ 17 хв");
        basics.IsLocked.Should().BeFalse();
        section.Cards[1].ExercisesText.Should().Be("3 вправи", "the beginner does no pull-ups yet");

        await Change(profile => profile.WorkoutBarLevel = WorkoutLevel.Intermediate);
        leaf.Show(await _profiles.GetUserProfileAsync(), id => id + ".png");

        basics.ExerciseId.Should().Be("pull-up");
        basics.Picture.Should().Be("pull-up.png");
        section.Cards[1].ExercisesText.Should().Be("4 вправи");
    }

    [Fact]
    public async Task ACard_LeadsToTheScreenOfItsWorkout_WithPlusOrWithout()
    {
        _gate.SetupGet(g => g.IsPlusNeeded).Returns(true);
        var leaf = Leaf();
        var card = leaf.Sections[0].Cards[2];

        card.IsLocked.Should().BeTrue();
        await leaf.OpenCommand.ExecuteAsync(card);

        _paywalls.Should().BeEmpty("the showcase: the workout is seen first");
        _navigation.Verify(n => n.NavigateToAsync(
            WorkoutRoutes.SetWorkout,
            It.Is<IDictionary<string, object>>(p => (string)p[WorkoutRoutes.SetWorkoutParameter] == SetWorkouts.BarPushCore)), Times.Once);

        _gate.SetupGet(g => g.IsPlusNeeded).Returns(false);
        leaf.ShowLocks();
        card.IsLocked.Should().BeFalse();
    }

    // ---- Doubles -------------------------------------------------------------

    /// <summary>A timer that fires only when the test says so.</summary>
    private sealed class HandTimer : IUiTimer
    {
        private Action? _tick;

        public TimeSpan Interval { get; private set; }

        public IDisposable Start(TimeSpan interval, Action tick)
        {
            Interval = interval;
            _tick = tick;
            return new Handle(this);
        }

        public void Tick() => _tick?.Invoke();

        private sealed class Handle(HandTimer timer) : IDisposable
        {
            public void Dispose() => timer._tick = null;
        }
    }

    /// <summary>A sound that writes down the signals it was asked for.</summary>
    private sealed class PlayedSignals : IWorkoutCuePlayer
    {
        public List<WorkoutSignal> Played { get; } = [];

        public int Released { get; private set; }

        public Task PrepareAsync(IReadOnlyCollection<string> lines) => Task.CompletedTask;

        public void Play(WorkoutSignal signal) => Played.Add(signal);

        public void Say(IReadOnlyList<string> lines)
        {
        }

        public void Interrupt()
        {
        }

        public void Release() => Released++;
    }
}
