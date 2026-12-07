using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// What the voice says and which signal sounds during a session (spec 22, D4). The cues come from the
/// real engine over timelines of the real catalogue: the table is only right if it fits them.
/// </summary>
public class WorkoutCueScriptTests : IDisposable
{
    private static readonly WorkoutCatalog Catalog = WorkoutCatalog.LoadEmbedded();
    private static readonly WorkoutTimelineBuilder Builder = new(Catalog);

    private readonly CultureInfo? _previous = AppResources.Culture;

    public WorkoutCueScriptTests() => AppResources.Culture = new CultureInfo("uk");

    public void Dispose() => AppResources.Culture = _previous;

    /// <summary>The classic circuit, every exercise once: get ready, then work and rest in turn.</summary>
    private static WorkoutTimeline Classic(
        WorkoutLevel level = WorkoutLevel.Intermediate, bool warmup = false, bool stretch = false) =>
        Builder.Build(Catalog.FindWorkout("classic-circuit")!, level,
            new WorkoutOptions { FullCircle = true, Warmup = warmup, Stretch = stretch });

    private static IReadOnlyList<WorkoutCue> Cues(WorkoutTimeline timeline) => new WorkoutSessionEngine(timeline).Cues;

    private static WorkoutCue Cue(WorkoutTimeline timeline, WorkoutCueKind kind, int segmentIndex, int? count = null) =>
        Cues(timeline).Single(c => c.Kind == kind && c.SegmentIndex == segmentIndex && c.Count == count);

    private static WorkoutSegment SegmentOf(WorkoutTimeline timeline, string exerciseId, WorkoutSegmentKind kind) =>
        timeline.Segments.First(s => s.ExerciseId == exerciseId && s.Kind == kind);

    [Fact]
    public void TheSessionOpens_WithGetReadyAndTheFirstExercise_AndNoSignal()
    {
        var timeline = Classic();
        var opening = Cues(timeline).Where(c => c.AtSeconds == 0).ToList();

        opening.Select(c => WorkoutCueScript.Phrase(c, timeline)).Where(p => p != null)
            .Should().Equal("Приготуйтесь. Джампінг-джек");
        opening.Select(c => WorkoutCueScript.Signal(c, timeline))
            .Should().OnlyContain(s => s == WorkoutSignal.None);
    }

    [Fact]
    public void ARest_IsSignalled_AndNamesTheExerciseThatFollows()
    {
        var timeline = Classic();
        var rest = SegmentOf(timeline, "glute-bridge", WorkoutSegmentKind.Rest);

        WorkoutCueScript.Signal(Cue(timeline, WorkoutCueKind.SegmentStarted, rest.Index), timeline)
            .Should().Be(WorkoutSignal.Rest);
        WorkoutCueScript.Phrase(Cue(timeline, WorkoutCueKind.SegmentStarted, rest.Index), timeline)
            .Should().BeNull();
        WorkoutCueScript.Phrase(Cue(timeline, WorkoutCueKind.NextExercise, rest.Index), timeline)
            .Should().Be("Відпочинок. Далі: Сідничний місток");
    }

    [Fact]
    public void AnExerciseAlreadyNamed_StartsWithTheSignalAndNoWords()
    {
        var timeline = Classic();
        var afterGetReady = SegmentOf(timeline, "jumping-jacks", WorkoutSegmentKind.Work);
        var afterRest = SegmentOf(timeline, "glute-bridge", WorkoutSegmentKind.Work);

        foreach (var work in new[] { afterGetReady, afterRest })
        {
            var started = Cue(timeline, WorkoutCueKind.SegmentStarted, work.Index);
            WorkoutCueScript.Signal(started, timeline).Should().Be(WorkoutSignal.ExerciseStart);
            WorkoutCueScript.Phrase(started, timeline).Should().BeNull();
        }
    }

    [Fact]
    public void WarmupAndStretch_NameEachExerciseAsItStarts_BecauseNoRestComesBeforeIt()
    {
        var timeline = Classic(warmup: true, stretch: true);

        string? AtStartOf(string exerciseId) => WorkoutCueScript.Phrase(
            Cue(timeline, WorkoutCueKind.SegmentStarted, SegmentOf(timeline, exerciseId, WorkoutSegmentKind.Work).Index),
            timeline);

        // The first of each block was named by the "get ready" or the rest that leads into it.
        AtStartOf("march-arm-swings").Should().BeNull();
        AtStartOf("arm-circles").Should().Be("Кругові рухи руками");
        AtStartOf("torso-twists").Should().Be("Повороти тулуба");
        AtStartOf("hip-circles").Should().Be("Кругові рухи тазом");

        AtStartOf("cat-cow").Should().BeNull();
        AtStartOf("cobra").Should().Be("Кобра");
        AtStartOf("downward-dog").Should().Be("Собака мордою вниз");
        AtStartOf("childs-pose").Should().Be("Поза дитини");

        WorkoutCueScript.Phrase(Cue(timeline, WorkoutCueKind.NextExercise, 0), timeline)
            .Should().Be("Приготуйтесь. Ходьба на місці з махами руками");
        WorkoutCueScript.Phrase(
                Cue(timeline, WorkoutCueKind.NextExercise, SegmentOf(timeline, "cat-cow", WorkoutSegmentKind.Rest).Index),
                timeline)
            .Should().Be("Відпочинок. Далі: Кішка-корова");
    }

    [Fact]
    public void ABuiltWorkoutWithoutRests_NamesEachExerciseAsItStarts()
    {
        var built = new CustomWorkout
        {
            Name = "Без пауз",
            Exercises = ["squat", "plank", "crunches"],
            WorkSeconds = 30,
            RestSeconds = 0
        }.ToDefinition();
        var timeline = Builder.Build(built, WorkoutLevel.Intermediate, new WorkoutOptions());

        timeline.Segments.Select(s => s.Kind).Should().Equal(
            WorkoutSegmentKind.Prepare, WorkoutSegmentKind.Work, WorkoutSegmentKind.Work, WorkoutSegmentKind.Work);

        Cues(timeline).Select(c => WorkoutCueScript.Phrase(c, timeline))
            .Where(p => p != null && !IsCount(p))
            .Should().Equal(
                "Приготуйтесь. Присідання", "Половина",
                "Планка на передпліччях", "Половина",
                "Скручування", "Половина",
                "Тренування завершено");
    }

    public static TheoryData<string, WorkoutLevel> EveryWorkoutAtEveryLevel()
    {
        var data = new TheoryData<string, WorkoutLevel>();
        foreach (var workout in Catalog.Workouts)
        {
            foreach (var level in Enum.GetValues<WorkoutLevel>())
            {
                data.Add(workout.Id, level);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(EveryWorkoutAtEveryLevel))]
    public void EveryExerciseOfASession_IsNamedExactlyOnce_BeforeOrAsItStarts(string workoutId, WorkoutLevel level)
    {
        var timeline = Builder.Build(Catalog.FindWorkout(workoutId)!, level,
            new WorkoutOptions { DurationMinutes = 15, FullCircle = true, Warmup = true, Stretch = true });

        // Which exercise a spoken cue names: a "get ready" or a rest names the segment after it,
        // a start names its own.
        var named = new List<int>();
        foreach (var cue in Cues(timeline))
        {
            if (cue.Kind is not (WorkoutCueKind.NextExercise or WorkoutCueKind.SegmentStarted)) continue;
            if (WorkoutCueScript.Phrase(cue, timeline) is not { } phrase) continue;

            var target = cue.Kind == WorkoutCueKind.NextExercise ? cue.SegmentIndex + 1 : cue.SegmentIndex;
            var segment = timeline.Segments[target];
            var name = WorkoutText.ExerciseName(segment.ExerciseId);

            segment.Kind.Should().Be(WorkoutSegmentKind.Work);
            segment.ExerciseId.Should().Be(cue.ExerciseId);
            name.Should().NotBe(segment.ExerciseId, "the exercise must have a name, not only an id");
            phrase.Should().EndWith(name);
            named.Add(target);
        }

        named.Should().Equal(
            timeline.Segments.Where(s => s.Kind == WorkoutSegmentKind.Work).Select(s => s.Index),
            "each exercise is announced once: by the rest before it, or at its start when there is none");
    }

    [Fact]
    public void Halfway_IsSaidInTheMiddleOfAnExercise_AndSwitchSidesWhereTheSideChanges()
    {
        var timeline = Classic();
        var pushUps = SegmentOf(timeline, "push-up", WorkoutSegmentKind.Work);
        var sidePlank = SegmentOf(timeline, "side-plank", WorkoutSegmentKind.Work);

        var halfway = Cue(timeline, WorkoutCueKind.Halfway, pushUps.Index);
        WorkoutCueScript.Phrase(halfway, timeline).Should().Be("Половина");
        WorkoutCueScript.Signal(halfway, timeline).Should().Be(WorkoutSignal.None);

        var switchSide = Cue(timeline, WorkoutCueKind.SwitchSide, sidePlank.Index);
        WorkoutCueScript.Phrase(switchSide, timeline).Should().Be("Змініть сторону");
        WorkoutCueScript.Signal(switchSide, timeline).Should().Be(WorkoutSignal.None);
    }

    [Fact]
    public void TheLastThreeSeconds_AreCountedByTheVoice_AndSignalledOnce()
    {
        var timeline = Classic();

        foreach (var segment in new[]
                 {
                     timeline.Segments[0],
                     SegmentOf(timeline, "squat", WorkoutSegmentKind.Rest),
                     SegmentOf(timeline, "squat", WorkoutSegmentKind.Work)
                 })
        {
            var countdown = new[] { 3, 2, 1 }.Select(n => Cue(timeline, WorkoutCueKind.Countdown, segment.Index, n)).ToList();

            countdown.Select(c => WorkoutCueScript.Phrase(c, timeline)).Should().Equal("Три", "Два", "Один");
            countdown.Select(c => WorkoutCueScript.Signal(c, timeline))
                .Should().Equal(WorkoutSignal.EndingSoon, WorkoutSignal.None, WorkoutSignal.None);
        }
    }

    [Fact]
    public void TheEndOfASegment_IsSilent_AndTheEndOfTheSession_IsSaidAndSignalled()
    {
        var timeline = Classic();
        var cues = Cues(timeline);

        foreach (var ended in cues.Where(c => c.Kind == WorkoutCueKind.SegmentEnded))
        {
            WorkoutCueScript.Phrase(ended, timeline).Should().BeNull();
            WorkoutCueScript.Signal(ended, timeline).Should().Be(WorkoutSignal.None);
        }

        var finished = cues.Last();
        finished.Kind.Should().Be(WorkoutCueKind.Finished);
        WorkoutCueScript.Phrase(finished, timeline).Should().Be("Тренування завершено");
        WorkoutCueScript.Signal(finished, timeline).Should().Be(WorkoutSignal.Finish);
    }

    [Fact]
    public void TheLevelsOwnVariant_IsTheOneNamed()
    {
        var beginner = Classic(WorkoutLevel.Beginner);
        var rest = SegmentOf(beginner, "knee-push-up", WorkoutSegmentKind.Rest);

        WorkoutCueScript.Phrase(Cue(beginner, WorkoutCueKind.NextExercise, rest.Index), beginner)
            .Should().Be("Відпочинок. Далі: Відтискання з колін");
    }

    [Fact]
    public void Phrases_FollowTheLanguageOfTheApp()
    {
        AppResources.Culture = new CultureInfo("en");
        var timeline = Classic();
        var sidePlank = SegmentOf(timeline, "side-plank", WorkoutSegmentKind.Work);

        Cues(timeline).Where(c => c.AtSeconds == 0).Select(c => WorkoutCueScript.Phrase(c, timeline)).Where(p => p != null)
            .Should().Equal("Get ready. Jumping jacks");
        WorkoutCueScript.Phrase(
                Cue(timeline, WorkoutCueKind.NextExercise, SegmentOf(timeline, "glute-bridge", WorkoutSegmentKind.Rest).Index),
                timeline)
            .Should().Be("Rest. Next: Glute bridge");
        WorkoutCueScript.Phrase(Cue(timeline, WorkoutCueKind.SwitchSide, sidePlank.Index), timeline).Should().Be("Switch sides");
        WorkoutCueScript.Phrase(Cue(timeline, WorkoutCueKind.Countdown, sidePlank.Index, 3), timeline).Should().Be("Three");
        WorkoutCueScript.Phrase(Cues(timeline).Last(), timeline).Should().Be("Workout complete");
    }

    // ---- The recorded lines ------------------------------------------------------

    [Fact]
    public void ACue_IsSaidInRecordedLines_TheNameOfAnExerciseBeingALineOfItsOwn()
    {
        var timeline = Classic(warmup: true);
        var rest = SegmentOf(timeline, "glute-bridge", WorkoutSegmentKind.Rest);
        var plank = SegmentOf(timeline, "side-plank", WorkoutSegmentKind.Work);
        var named = SegmentOf(timeline, "arm-circles", WorkoutSegmentKind.Work);

        WorkoutCueScript.Lines(Cue(timeline, WorkoutCueKind.NextExercise, 0), timeline)
            .Should().Equal("get-ready", "exercise-march-arm-swings");
        WorkoutCueScript.Lines(Cue(timeline, WorkoutCueKind.NextExercise, rest.Index), timeline)
            .Should().Equal("rest-next", "exercise-glute-bridge");
        WorkoutCueScript.Lines(Cue(timeline, WorkoutCueKind.SegmentStarted, named.Index), timeline)
            .Should().Equal("exercise-arm-circles");
        WorkoutCueScript.Lines(Cue(timeline, WorkoutCueKind.SegmentStarted, rest.Index), timeline).Should().BeEmpty();
        WorkoutCueScript.Lines(
                Cue(timeline, WorkoutCueKind.Halfway, SegmentOf(timeline, "squat", WorkoutSegmentKind.Work).Index), timeline)
            .Should().Equal("halfway");
        WorkoutCueScript.Lines(Cue(timeline, WorkoutCueKind.SwitchSide, plank.Index), timeline).Should().Equal("switch-side");
        new[] { 3, 2, 1 }
            .SelectMany(count => WorkoutCueScript.Lines(Cue(timeline, WorkoutCueKind.Countdown, plank.Index, count), timeline))
            .Should().Equal("three", "two", "one");
        WorkoutCueScript.Lines(Cues(timeline).Last(), timeline).Should().Equal("finished");
    }

    [Fact]
    public void ThePhraseOfACue_IsWhatItsLinesSay_ReadInARow()
    {
        var timeline = Classic(warmup: true, stretch: true);

        foreach (var cue in Cues(timeline))
        {
            var lines = WorkoutCueScript.Lines(cue, timeline);
            var phrase = WorkoutCueScript.Phrase(cue, timeline);

            if (lines.Count == 0) phrase.Should().BeNull();
            else phrase.Should().Be(string.Join(' ', lines.Select(WorkoutCueScript.Words)));
        }

        WorkoutCueScript.Words(WorkoutVoiceLine.GetReady).Should().Be("Приготуйтесь.");
        WorkoutCueScript.Words(WorkoutVoiceLine.RestNext).Should().Be("Відпочинок. Далі:");
        WorkoutCueScript.Words(WorkoutVoiceLine.Exercise("superman")).Should().Be("Човник");
        WorkoutVoiceLine.ExerciseOf("exercise-side-plank").Should().Be("side-plank");
        WorkoutVoiceLine.ExerciseOf(WorkoutVoiceLine.Halfway).Should().BeNull();
    }

    [Theory]
    [InlineData(WorkoutLevel.Beginner)]
    [InlineData(WorkoutLevel.Intermediate)]
    [InlineData(WorkoutLevel.Advanced)]
    public void TheLinesOfATimeline_HoldEveryLineItsCuesCallFor(WorkoutLevel level)
    {
        var timeline = Classic(level, warmup: true, stretch: true);

        var ready = WorkoutCueScript.LinesOf(timeline);

        ready.Should().OnlyHaveUniqueItems();
        ready.Should().Contain(WorkoutVoiceLine.Fixed);
        Cues(timeline).SelectMany(cue => WorkoutCueScript.Lines(cue, timeline)).Distinct()
            .Should().BeSubsetOf(ready, "a line that was not got ready is a line that is not said");
    }

    [Theory]
    [InlineData("uk", "uk")]
    [InlineData("uk-UA", "uk")]
    [InlineData("en", "en")]
    [InlineData("en-GB", "en")]
    [InlineData("de", "en")]
    public void TheVoice_SpeaksTheLanguageOfTheApp_OrEnglishWhereItWasNotRecorded(string culture, string expected)
    {
        AppResources.Culture = new CultureInfo(culture);

        WorkoutCueScript.VoiceLanguage.Should().Be(expected);
    }

    [Fact]
    public void ACueThatPointsOutsideTheTimeline_IsAnsweredWithoutAnError()
    {
        var timeline = Classic();
        var stray = new WorkoutCue { Kind = WorkoutCueKind.SegmentStarted, SegmentIndex = 999, ExerciseId = "squat", AtSeconds = 5 };

        WorkoutCueScript.Phrase(stray, timeline).Should().BeNull();
        WorkoutCueScript.Signal(stray, timeline).Should().Be(WorkoutSignal.None);
        WorkoutCueScript.Phrase(stray with { Kind = WorkoutCueKind.Countdown, Count = 7 }, timeline).Should().BeNull();
        WorkoutCueScript.Lines(stray, timeline).Should().BeEmpty();
        WorkoutCueScript.Lines(stray with { Kind = WorkoutCueKind.NextExercise, ExerciseId = null }, timeline)
            .Should().Equal(new[] { "rest-next" }, "a lead-in with no exercise to name is said alone");
    }

    private static bool IsCount(string phrase) => phrase is "Три" or "Два" or "Один";
}
