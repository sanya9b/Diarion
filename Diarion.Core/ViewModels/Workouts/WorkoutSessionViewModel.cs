using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Diarion.Diagnostics;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Store;
using Diarion.Services.Workouts;

namespace Diarion.ViewModels.Workouts;

/// <summary>
/// The session screen (spec 22, R11): one workout from "get ready" to its end. The clock is the
/// engine's, which counts by the wall clock; the timer here only asks for a redraw, so a screen
/// that slept for forty seconds wakes up at the right exercise (AC2). Cues go to the voice and
/// the signals as the engine hands them out, each once.
/// </summary>
[QueryProperty(nameof(Launch), WorkoutRoutes.LaunchParameter)]
public partial class WorkoutSessionViewModel : BaseViewModel
{
    /// <summary>
    /// How often the screen is redrawn: thirty times a second, so that the ring of the countdown
    /// turns and does not tick (at ten it moved in visible steps). A cue is at most this late.
    /// </summary>
    public static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(1000.0 / 30);

    /// <summary>
    /// How far the end of the session may move before the card outside the app is written again.
    /// The end of a running session is worked out from two readings of the clock and trembles by
    /// far less than this; a skip or a pause moves it by more.
    /// </summary>
    private static readonly TimeSpan CardTolerance = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long the end of a session waits for Health to take the workout. Health answers in a
    /// moment; one that does not must not keep the person on a finished session, and the workout
    /// is written all the same, a little after the summary has opened.
    /// </summary>
    public TimeSpan HealthPatience { get; init; } = TimeSpan.FromSeconds(3);

    private readonly WorkoutTimelineBuilder _builder;
    private readonly IWorkoutService _workouts;
    private readonly IProfileService _profiles;
    private readonly IWorkoutCuePlayer _cues;
    private readonly IUiTimer _timer;
    private readonly IScreenAwakeService _screen;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly TimeProvider _time;
    private readonly ICrashReporter? _crashReporter;
    private readonly IWorkoutLiveActivity? _liveActivity;
    private readonly IWorkoutReminderService? _reminders;
    private readonly IWorkoutHabitMarker? _habitMarker;
    private readonly IWorkoutHealthWriter? _health;
    private readonly IWorkoutWatchMirror? _watch;
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private WorkoutLaunch? _launch;
    private WorkoutSessionEngine? _engine;
    private IDisposable? _ticking;
    private bool _exerciseBegun;
    private bool _asking;
    private bool _over;

    /// <summary>The watch said it measures this session: read before the watch is told of the end.</summary>
    private bool _watchMeasured;
    private WorkoutLiveActivityCard? _card;
    private DateTimeOffset _cardEndsAt;

    public WorkoutSessionViewModel(
        WorkoutTimelineBuilder builder,
        IWorkoutService workouts,
        IProfileService profiles,
        IWorkoutCuePlayer cues,
        IUiTimer timer,
        IScreenAwakeService screen,
        INavigationService navigation,
        IDialogService dialogs,
        TimeProvider time,
        ICrashReporter? crashReporter = null,
        IWorkoutLiveActivity? liveActivity = null,
        IWorkoutReminderService? reminders = null,
        IWorkoutHabitMarker? habitMarker = null,
        IWorkoutHealthWriter? health = null,
        IWorkoutWatchMirror? watch = null)
    {
        _builder = builder;
        _workouts = workouts;
        _profiles = profiles;
        _cues = cues;
        _timer = timer;
        _screen = screen;
        _navigation = navigation;
        _dialogs = dialogs;
        _time = time;
        _crashReporter = crashReporter;
        _liveActivity = liveActivity;
        _reminders = reminders;
        _habitMarker = habitMarker;
        _health = health;
        _watch = watch;
    }

    /// <summary>Completes once the session is over, its record written and the screen left.</summary>
    public Task Closed => _closed.Task;

    /// <summary>What to run; set by the navigation before the screen appears.</summary>
    public WorkoutLaunch? Launch
    {
        get => _launch;
        set
        {
            if (value is null || _engine is not null) return;

            _launch = value;
            Prepare(value);
        }
    }

    [ObservableProperty]
    private WorkoutSessionPhase _phase = WorkoutSessionPhase.NotStarted;

    /// <summary>The session stands still at the person's word; the figure freezes with it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFigurePlaying), nameof(StageText), nameof(HasStageText))]
    private bool _isPaused;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWork), nameof(IsRest), nameof(IsPrepare), nameof(StageText), nameof(HasStageText), nameof(NextText), nameof(HasNextText))]
    private WorkoutSegmentKind _segmentKind = WorkoutSegmentKind.Prepare;

    [ObservableProperty]
    private WorkoutSessionPart _part = WorkoutSessionPart.Circuit;

    public bool IsWork => SegmentKind == WorkoutSegmentKind.Work;

    public bool IsRest => SegmentKind == WorkoutSegmentKind.Rest;

    public bool IsPrepare => SegmentKind == WorkoutSegmentKind.Prepare;

    /// <summary>The word over the exercise's name: "Paused", "Rest", "Get ready"; nothing while an exercise is being done.</summary>
    public string StageText => IsPaused ? AppResources.WorkoutSessionPaused
        : IsRest ? AppResources.WorkoutSessionRest
        : IsPrepare ? AppResources.WorkoutSessionGetReady
        : string.Empty;

    public bool HasStageText => StageText.Length > 0;

    /// <summary>
    /// "Next: …" under the countdown while an exercise is being done. A rest says nothing here: the
    /// exercise that follows is already the one on screen.
    /// </summary>
    public string NextText => IsWork && HasNextExercise
        ? string.Format(CultureInfo.CurrentCulture, AppResources.WorkoutSessionNextFormat, NextExerciseName)
        : string.Empty;

    public bool HasNextText => NextText.Length > 0;

    /// <summary>"3 of 12": which exercise of the session is on screen.</summary>
    public string ProgressText =>
        string.Format(CultureInfo.CurrentCulture, AppResources.WorkoutExercisesDoneFormat, ExerciseNumber, ExerciseCount);

    /// <summary>"Other side" once an exercise held on each side has passed its change; nothing otherwise.</summary>
    public string SideText => IsSecondSide ? AppResources.WorkoutSessionSecondSide : string.Empty;

    public bool HasSideText => SideText.Length > 0;

    /// <summary>The exercise on screen: the one being done, or during a rest the one that follows.</summary>
    [ObservableProperty]
    private string? _exerciseId;

    [ObservableProperty]
    private string _exerciseName = string.Empty;

    /// <summary>The exercise after the one on screen; empty when the one on screen is the last.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNextExercise), nameof(NextText), nameof(HasNextText))]
    private string _nextExerciseName = string.Empty;

    public bool HasNextExercise => NextExerciseName.Length > 0;

    /// <summary>Whole seconds left of the stretch, as a countdown shows them: 30 at its start, 1 in its last second.</summary>
    [ObservableProperty]
    private int _secondsLeft;

    /// <summary>How much of the stretch has passed, 0 to 1.</summary>
    [ObservableProperty]
    private double _segmentProgress;

    /// <summary>How much of the session has passed, 0 to 1.</summary>
    [ObservableProperty]
    private double _sessionProgress;

    /// <summary>Time left of the whole session, as minutes and seconds.</summary>
    [ObservableProperty]
    private string _sessionTimeLeft = string.Empty;

    /// <summary>Which exercise of the session is on screen, counted from one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressText))]
    private int _exerciseNumber;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressText))]
    private int _exerciseCount;

    /// <summary>The exercise on screen is held on each side in turn.</summary>
    [ObservableProperty]
    private bool _hasTwoSides;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SideText), nameof(HasSideText))]
    private bool _isSecondSide;

    /// <summary>The figure moves while the session runs, in a rest too: it shows what comes next.</summary>
    public bool IsFigurePlaying => !IsPaused;

    /// <summary>Which figure shows the exercises; null until the profile is read, and the figure loads nothing before.</summary>
    [ObservableProperty]
    private ExerciseFigure? _figure;

    /// <summary>The figure's colours as "#RRGGBB"; null leaves the colour the model carries (spec 22, D17).</summary>
    [ObservableProperty]
    private string? _skinColor;

    [ObservableProperty]
    private string? _hairColor;

    [ObservableProperty]
    private string? _shirtColor;

    [ObservableProperty]
    private string? _shortsColor;

    [ObservableProperty]
    private bool _isVoiceEnabled = true;

    [ObservableProperty]
    private bool _isSoundsEnabled = true;

    /// <summary>
    /// Starts the session when its screen appears. A second call does nothing: the screen appears
    /// again each time the app comes back to the front.
    /// </summary>
    public async Task StartAsync()
    {
        if (_engine is null || _over || _engine.Phase != WorkoutSessionPhase.NotStarted) return;

        var profile = await _profiles.GetUserProfileAsync();
        IsVoiceEnabled = profile.IsWorkoutVoiceEnabled;
        IsSoundsEnabled = profile.IsWorkoutSoundsEnabled;
        Figure = profile.GetWorkoutFigure();
        SkinColor = profile.WorkoutSkinColor;
        HairColor = profile.WorkoutHairColor;
        ShirtColor = profile.WorkoutShirtColor;
        ShortsColor = profile.WorkoutShortsColor;

        await _cues.PrepareAsync(WorkoutCueScript.LinesOf(_engine.Timeline));

        // The screen may have been closed while the sound was getting ready.
        if (_over)
        {
            _cues.Release();
            return;
        }

        if (_engine.Phase != WorkoutSessionPhase.NotStarted) return;

        _screen.KeepAwake(true);
        _engine.Start();
        _ticking = _timer.Start(TickInterval, Tick);
        Tick();

        // A watch that is there is woken and shown the session, and its taps come back (R17).
        if (_watch is not null && !_over)
        {
            _watch.Command += OnWatchCommand;
            _watch.Begin(_engine.SessionId, Title, _engine.Timeline, _engine.GetState());
        }
    }

    /// <summary>
    /// Reads the clock: performs the cues that fell due, redraws, and closes the session once it
    /// has ended. Called by the timer, and by every command that moves the session.
    /// </summary>
    public void Tick()
    {
        if (_engine is null || _over) return;

        var cues = _engine.Advance();
        Show(_engine.GetState());
        foreach (var cue in cues)
        {
            Perform(cue);
        }

        if (_engine.Result is not null)
        {
            _ = CompleteAsync(leave: true);
        }
    }

    [RelayCommand]
    private void TogglePause()
    {
        if (_engine is null || _over) return;

        if (_engine.Phase == WorkoutSessionPhase.Running)
        {
            _engine.Pause();
            _cues.Interrupt();
        }
        else if (_engine.Phase == WorkoutSessionPhase.Paused)
        {
            _engine.Resume();
        }

        Tick();
        TellWatch();
    }

    /// <summary>Jumps to the next stretch: out of a rest into the exercise, out of an exercise into the rest after it.</summary>
    [RelayCommand]
    private void Skip()
    {
        if (_engine is null || _over) return;

        _engine.SkipSegment();
        _cues.Interrupt();
        Tick();
        TellWatch();
    }

    /// <summary>
    /// The session moved by a hand: the watch that follows it is told where it stands now. Between
    /// two such words the watch runs on by its own clock, as the session does here.
    /// </summary>
    private void TellWatch()
    {
        if (_watch is null || _engine is null || _over) return;

        if (_engine.Phase is WorkoutSessionPhase.Running or WorkoutSessionPhase.Paused)
        {
            _watch.Move(_engine.GetState());
        }
    }

    /// <summary>A tap on the wrist (R17). It does what the same button does here.</summary>
    private void OnWatchCommand(WatchLiveCommandKind command)
    {
        // While the question about ending is on this screen, the answer is given here.
        if (_engine is null || _over || _asking) return;

        switch (command)
        {
            case WatchLiveCommandKind.Pause when _engine.Phase == WorkoutSessionPhase.Running:
            case WatchLiveCommandKind.Resume when _engine.Phase == WorkoutSessionPhase.Paused:
                TogglePause();
                return;

            case WatchLiveCommandKind.Skip:
                Skip();
                return;

            case WatchLiveCommandKind.Finish:
                // The wrist asked its own question before sending this. Before the first exercise
                // there is nothing to keep, as with the cross on this screen.
                if (_exerciseBegun) _engine.Finish();
                else _engine.Abort();

                _cues.Interrupt();
                Tick();
                return;
        }

        // A tap that changes nothing (a pause of a session already paused): the watch is a step
        // behind, and is told where the session stands.
        TellWatch();
    }

    /// <summary>
    /// The way out of the screen. Before the first exercise there is nothing to ask about; after
    /// it the person either goes on or keeps the session as done so far. There is no third choice
    /// (the owner's word, 2026-12-08): whether what was done counts is decided by how much of it
    /// there is, not by which button was pressed.
    /// </summary>
    [RelayCommand]
    private async Task CloseAsync()
    {
        // A second tap, or the system "back", while the question is still on screen.
        if (_over || _asking) return;

        if (_engine is null || _engine.Phase == WorkoutSessionPhase.NotStarted)
        {
            _over = true;
            await _navigation.NavigateBackAsync();
            _closed.TrySetResult();
            return;
        }

        if (!_exerciseBegun)
        {
            _engine.Abort();
            Tick();
            return;
        }

        var wasRunning = _engine.Phase == WorkoutSessionPhase.Running;
        if (wasRunning)
        {
            _engine.Pause();
            _cues.Interrupt();
            Tick();
            TellWatch();
        }

        string? choice;
        _asking = true;
        try
        {
            choice = await _dialogs.ShowActionSheetAsync(
                AppResources.WorkoutSessionEndTitle,
                AppResources.WorkoutSessionEndCancel,
                AppResources.WorkoutSessionEndFinish);
        }
        finally
        {
            _asking = false;
        }

        if (choice == AppResources.WorkoutSessionEndFinish)
        {
            _engine.Finish();
        }
        else if (wasRunning)
        {
            _engine.Resume();
        }

        Tick();
        TellWatch();
    }

    /// <summary>
    /// The screen was taken away without the person choosing so (a link opened another page): the
    /// session is broken off and recorded as such, and nobody is taken anywhere.
    /// </summary>
    public Task AbandonAsync()
    {
        if (_over) return Closed;

        _cues.Interrupt();
        _engine?.Abort();
        return CompleteAsync(leave: false);
    }

    [RelayCommand]
    private async Task ToggleVoiceAsync()
    {
        IsVoiceEnabled = !IsVoiceEnabled;
        if (!IsVoiceEnabled) _cues.Interrupt();

        var profile = await _profiles.GetUserProfileAsync();
        profile.IsWorkoutVoiceEnabled = IsVoiceEnabled;
        await _profiles.SaveUserProfileAsync(profile);
    }

    [RelayCommand]
    private async Task ToggleSoundsAsync()
    {
        IsSoundsEnabled = !IsSoundsEnabled;

        var profile = await _profiles.GetUserProfileAsync();
        profile.IsWorkoutSoundsEnabled = IsSoundsEnabled;
        await _profiles.SaveUserProfileAsync(profile);
    }

    private void Prepare(WorkoutLaunch launch)
    {
        var timeline = _builder.Build(launch.Workout, launch.Level, launch.Options);
        _engine = new WorkoutSessionEngine(timeline, _time);

        Title = launch.Name;
        var exercises = 0;
        foreach (var segment in timeline.Segments)
        {
            if (segment.Kind == WorkoutSegmentKind.Work) exercises++;
        }

        ExerciseCount = exercises;

        // Before the start the screen already shows what the session opens with.
        Show(_engine.GetState());
        var opening = timeline.Segments[0];
        SegmentKind = opening.Kind;
        Part = opening.Part;
        ShowExercise(opening, timeline);
        SecondsLeft = opening.DurationSeconds;
    }

    private void Show(WorkoutSessionState state)
    {
        var timeline = _engine!.Timeline;

        Phase = state.Phase;
        IsPaused = state.Phase == WorkoutSessionPhase.Paused;
        SessionProgress = timeline.TotalSeconds > 0 ? Math.Clamp(state.PositionSeconds / timeline.TotalSeconds, 0, 1) : 0;
        SessionTimeLeft = WorkoutText.Clock(state.RemainingSeconds);

        if (state.Segment is not { } segment) return;

        _exerciseBegun |= segment.Index > 0 || segment.Kind == WorkoutSegmentKind.Work;

        SegmentKind = segment.Kind;
        Part = segment.Part;
        ShowExercise(segment, timeline);
        SecondsLeft = (int)Math.Ceiling(state.SegmentRemainingSeconds);
        SegmentProgress = segment.DurationSeconds > 0 ? Math.Clamp(state.SegmentElapsedSeconds / segment.DurationSeconds, 0, 1) : 1;
        IsSecondSide = state.IsSecondSide;

        ShowOutside(state);
    }

    /// <summary>
    /// Keeps the card outside the app in step with the screen (R14). The system counts the time
    /// down by itself, so the card is written only when it would read differently: another
    /// exercise, a pause or its end, a skip that brought the end nearer. Thirty redraws a second
    /// must not be thirty cards a second.
    /// </summary>
    private void ShowOutside(WorkoutSessionState state)
    {
        if (_liveActivity is null || state.Phase is not (WorkoutSessionPhase.Running or WorkoutSessionPhase.Paused)) return;

        var paused = state.Phase == WorkoutSessionPhase.Paused;
        var card = new WorkoutLiveActivityCard(
            Title,
            ExerciseName,
            paused ? AppResources.WorkoutSessionPaused : ProgressText,
            AppResources.WorkoutCueFinished,
            state.RemainingSeconds,
            paused);
        var endsAt = _time.GetUtcNow() + TimeSpan.FromSeconds(state.RemainingSeconds);

        // Paused, the time left stands still and the end runs away with the clock; running, it is
        // the other way round. So each is compared by what stands still.
        if (_card is { } shown
            && shown with { SecondsLeft = card.SecondsLeft } == card
            && (paused
                ? Math.Abs(shown.SecondsLeft - card.SecondsLeft) < CardTolerance.TotalSeconds
                : (endsAt - _cardEndsAt).Duration() < CardTolerance))
        {
            return;
        }

        _card = card;
        _cardEndsAt = endsAt;
        _liveActivity.Show(card);
    }

    private void ShowExercise(WorkoutSegment segment, WorkoutTimeline timeline)
    {
        // A "get ready" or a rest shows the exercise it leads into, which is the next work segment.
        var workIndex = segment.Kind == WorkoutSegmentKind.Work ? segment.Index : NextWork(timeline, segment.Index);
        var work = workIndex >= 0 ? timeline.Segments[workIndex] : segment;

        ExerciseId = work.ExerciseId;
        ExerciseName = WorkoutText.ExerciseName(work.ExerciseId);
        HasTwoSides = work.SwitchSideAtSeconds is not null;

        var number = 0;
        for (var i = 0; i <= work.Index && i < timeline.Segments.Count; i++)
        {
            if (timeline.Segments[i].Kind == WorkoutSegmentKind.Work) number++;
        }

        ExerciseNumber = number;

        var after = NextWork(timeline, work.Index);
        NextExerciseName = after >= 0 ? WorkoutText.ExerciseName(timeline.Segments[after].ExerciseId) : string.Empty;
    }

    private static int NextWork(WorkoutTimeline timeline, int index)
    {
        for (var i = index + 1; i < timeline.Segments.Count; i++)
        {
            if (timeline.Segments[i].Kind == WorkoutSegmentKind.Work) return i;
        }

        return -1;
    }

    private void Perform(WorkoutCue cue)
    {
        var timeline = _engine!.Timeline;

        if (IsSoundsEnabled && WorkoutCueScript.Signal(cue, timeline) is var signal && signal != WorkoutSignal.None)
        {
            _cues.Play(signal);
        }

        if (IsVoiceEnabled && WorkoutCueScript.Lines(cue, timeline) is { Count: > 0 } lines)
        {
            _cues.Say(lines);
        }
    }

    /// <summary>
    /// The session has ended, by itself or by hand: lets go of the screen and the sound, writes the
    /// record of the day and leaves — to the question "how was it" after a session that was done,
    /// straight back after one that was broken off.
    /// </summary>
    private async Task CompleteAsync(bool leave)
    {
        if (_over) return;
        _over = true;

        _ticking?.Dispose();
        _ticking = null;
        _screen.KeepAwake(false);
        _cues.Release();
        _liveActivity?.End();
        _card = null;

        if (_watch is not null)
        {
            _watch.Command -= OnWatchCommand;
            if (_engine is { Result: { } ended } engine)
            {
                // Asked before the watch hears of the end: what it says afterwards is about nothing.
                _watchMeasured = _watch.WatchMeasures(engine.SessionId);
                _watch.End(ended, keeps: _exerciseBegun && ended.ExercisesDone > 0);
            }
        }

        try
        {
            var record = await RecordAsync();
            if (!leave) return;

            if (record is { Outcome: not WorkoutOutcome.Aborted })
            {
                await _navigation.NavigateToAsync(
                    "../" + WorkoutRoutes.Summary,
                    new Dictionary<string, object> { [WorkoutRoutes.SessionParameter] = record });
            }
            else
            {
                await _navigation.NavigateBackAsync();
            }
        }
        finally
        {
            _closed.TrySetResult();
        }
    }

    private async Task<WorkoutSessionRecord?> RecordAsync()
    {
        // A session closed during the opening "get ready" leaves nothing behind: nothing was begun.
        if (_engine?.Result is not { } result || !_exerciseBegun) return null;

        try
        {
            var record = await _workouts.RecordSessionAsync(result, _launch?.Context);

            // A workout that counts is physical activity: the habit of the day is ticked, before
            // the summary opens that day (it never throws).
            if (_habitMarker is not null) await _habitMarker.MarkAsync(record);

            // The session goes to Health when the person allowed that; one nobody was asked about
            // yet waits with the writer for the answer the summary asks for (R16). It never throws.
            if (_health is not null)
            {
                if (_watchMeasured)
                {
                    // The watch on the wrist measured this session and writes it itself, with the
                    // heart rate: one session has one writer to Health (R17).
                    _health.LeaveToWatch(record);
                }
                else
                {
                    await Task.WhenAny(_health.WriteAsync(record, result.Pauses), Task.Delay(HealthPatience, _time));
                }
            }

            // The plan may have moved on by a day: today's reminder has nothing left to say, and
            // the ones after it name another workout (D8).
            if (_reminders is not null) await _reminders.RefreshAsync();
            return record;
        }
        catch (ReadOnlyAccessException)
        {
            // The subscription lapsed while the session ran. The workout was still done, and its
            // end is no place for an error: the screen before the start is the one that refuses.
            return null;
        }
        catch (Exception ex)
        {
            // A record that could not be written must not keep the person on a finished session.
            _crashReporter?.Record("WorkoutSession.Record (survived)", ex);
            return null;
        }
    }
}
