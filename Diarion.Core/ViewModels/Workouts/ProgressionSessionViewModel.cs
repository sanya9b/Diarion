using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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

/// <summary>Where a day of a program stands on its screen.</summary>
public enum ProgressionSessionPhase
{
    /// <summary>Nothing is read yet.</summary>
    Loading,

    /// <summary>The warm-up before the first set, when the person asked for one: its moves by the clock.</summary>
    Warmup,

    /// <summary>A set waits to be done: repetitions until "Done", a hold until "Start".</summary>
    Set,

    /// <summary>A few seconds to get into the position of a hold.</summary>
    GetReady,

    /// <summary>A hold is being held, by the clock.</summary>
    Hold,

    /// <summary>The person says how many the open set was.</summary>
    Enter,

    /// <summary>The rest between two sets counts down.</summary>
    Rest,

    /// <summary>The day is done and being written.</summary>
    Over
}

/// <summary>
/// A day of a program to a result (spec 22, R18): its sets one after another, each closed by the
/// person with "Done" (the owner's choice, 2026-12-20), a rest that counts down between them, and
/// the number of the last, open set given by the person. A hold is kept by the clock instead: it
/// counts down a set of so many seconds and counts up an open one until "Stop".
/// <para>
/// When the person asked for a warm-up (the one answer they give for every workout of the module;
/// the owner, 2026-12-20), the day begins with it: the program's own moves, one after another by
/// the clock, with a way past them. No voice leads it here, as none leads the day.
/// </para>
/// <para>
/// The clock is the wall clock; the timer only asks for a redraw, so a screen that slept through a
/// rest wakes up at the next set.
/// </para>
/// </summary>
[QueryProperty(nameof(ProgramId), WorkoutRoutes.ProgramParameter)]
public partial class ProgressionSessionViewModel : BaseViewModel
{
    /// <summary>How often the screen is redrawn: often enough for the ring to turn and not tick.</summary>
    public static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(1000.0 / 30);

    /// <summary>The time to get into the position of a hold after "Start".</summary>
    public static readonly TimeSpan GetReadyTime = TimeSpan.FromSeconds(5);

    /// <summary>A signal says that so much is left of a rest, a "get ready" or a counted hold.</summary>
    private static readonly TimeSpan EndingSoon = TimeSpan.FromSeconds(3);

    /// <summary>How long the end of a day waits for Health to take the workout.</summary>
    public TimeSpan HealthPatience { get; init; } = TimeSpan.FromSeconds(3);

    private readonly IProgressionService _progressions;
    private readonly IWorkoutService _workouts;
    private readonly IProfileService _profiles;
    private readonly IWorkoutCuePlayer _cues;
    private readonly IUiTimer _timer;
    private readonly IScreenAwakeService _screen;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly TimeProvider _time;
    private readonly ICrashReporter? _crashReporter;
    private readonly IWorkoutHabitMarker? _habitMarker;
    private readonly IWorkoutHealthWriter? _health;
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<int> _done = [];

    /// <summary>The moves of the warm-up; empty when the person asked for none.</summary>
    private IReadOnlyList<string> _warmup = [];

    /// <summary>Which move of the warm-up is on; -1 while the person gets ready for the first.</summary>
    private int _warmupMove = -1;

    private ProgressionStatus? _status;
    private ProgressionDayPlan? _plan;
    private IDisposable? _ticking;
    private DateTimeOffset _startedAt;
    private DateTimeOffset _phaseStartedAt;
    private DateTimeOffset _phaseEndsAt;
    private int _set;
    private bool _sounds = true;
    private bool _warned;
    private bool _asking;
    private bool _over;

    public ProgressionSessionViewModel(
        IProgressionService progressions,
        IWorkoutService workouts,
        IProfileService profiles,
        IWorkoutCuePlayer cues,
        IUiTimer timer,
        IScreenAwakeService screen,
        INavigationService navigation,
        IDialogService dialogs,
        TimeProvider time,
        ICrashReporter? crashReporter = null,
        IWorkoutHabitMarker? habitMarker = null,
        IWorkoutHealthWriter? health = null)
    {
        _progressions = progressions;
        _workouts = workouts;
        _profiles = profiles;
        _cues = cues;
        _timer = timer;
        _screen = screen;
        _navigation = navigation;
        _dialogs = dialogs;
        _time = time;
        _crashReporter = crashReporter;
        _habitMarker = habitMarker;
        _health = health;
    }

    /// <summary>Completes once the day is over, written and the screen left.</summary>
    public Task Closed => _closed.Task;

    /// <summary>Which program; set by the navigation before the screen appears.</summary>
    public string? ProgramId { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWarmup), nameof(IsSet), nameof(IsGetReady), nameof(IsHold), nameof(IsEnter), nameof(IsRest), nameof(IsClockShown), nameof(IsWorking), nameof(IsNextShown), nameof(IsButtonShown), nameof(IsFigurePlaying))]
    private ProgressionSessionPhase _phase = ProgressionSessionPhase.Loading;

    public bool IsSet => Phase == ProgressionSessionPhase.Set;

    public bool IsGetReady => Phase == ProgressionSessionPhase.GetReady;

    public bool IsHold => Phase == ProgressionSessionPhase.Hold;

    public bool IsEnter => Phase == ProgressionSessionPhase.Enter;

    public bool IsRest => Phase == ProgressionSessionPhase.Rest;

    /// <summary>The warm-up is on: its "get ready" or one of its moves.</summary>
    public bool IsWarmup => Phase == ProgressionSessionPhase.Warmup;

    /// <summary>A clock runs on the screen: the warm-up, a rest, a "get ready" or a hold.</summary>
    public bool IsClockShown => IsWarmup || IsRest || IsGetReady || IsHold;

    /// <summary>The clock counts work, not waiting: a hold being held, a move of the warm-up being done.</summary>
    public bool IsWorking => IsHold || (IsWarmup && _warmupMove >= 0);

    /// <summary>The line at the foot says what follows: through a rest and through the warm-up.</summary>
    public bool IsNextShown => IsRest || IsWarmup;

    /// <summary>The one button of a set is up: "Done", "Start" or "Stop".</summary>
    public bool IsButtonShown => IsSet || IsGetReady || IsHold;

    /// <summary>
    /// The figure moves while the person works, and stands still through a rest and while the
    /// number of a set that is over is given.
    /// </summary>
    public bool IsFigurePlaying => !IsRest && !IsEnter;

    // ---- The figure, as the person chose it -----------------------------------

    [ObservableProperty]
    private ExerciseFigure? _figure;

    [ObservableProperty]
    private string? _skinColor;

    [ObservableProperty]
    private string? _hairColor;

    [ObservableProperty]
    private string? _shirtColor;

    [ObservableProperty]
    private string? _shortsColor;

    [ObservableProperty]
    private string _exerciseId = string.Empty;

    [ObservableProperty]
    private string _exerciseName = string.Empty;

    // ---- The set in hand -------------------------------------------------------

    /// <summary>"Set 2 of 5", "Test", "Rest", "Get ready".</summary>
    [ObservableProperty]
    private string _stageText = string.Empty;

    /// <summary>The number of the set: "6", "0:35", "6+" for an open one; empty when a first test has none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAmountText))]
    private string _amountText = string.Empty;

    public bool HasAmountText => AmountText.Length > 0;

    /// <summary>Under the number of an open set: "As many as you can", "at least 6".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHintText))]
    private string _hintText = string.Empty;

    public bool HasHintText => HintText.Length > 0;

    /// <summary>The word on the button: "Done", "Start", "Stop".</summary>
    [ObservableProperty]
    private string _buttonText = string.Empty;

    /// <summary>The clock of a rest, a "get ready" or a hold: seconds left, or the time held.</summary>
    [ObservableProperty]
    private string _clockText = string.Empty;

    /// <summary>How far the clock has come, from 0 to 1; an open hold fills towards its least.</summary>
    [ObservableProperty]
    private double _progress;

    /// <summary>During a rest: "Next: 7"; during the warm-up, the move that follows.</summary>
    [ObservableProperty]
    private string _nextText = string.Empty;

    /// <summary>
    /// What the person gives for the open set, as the field shows it. What is typed stays as it
    /// was typed: a field rewritten under the fingers puts the next digit in the wrong place.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Entered))]
    private string _enteredText = "0";

    /// <summary>
    /// The same as a number: the digits the text begins with, so that "12.5" is twelve and a
    /// field left empty is nothing done.
    /// </summary>
    public int Entered
    {
        get
        {
            var digits = (EnteredText ?? string.Empty).Trim().TakeWhile(char.IsAsciiDigit).Take(4).ToArray();
            return digits.Length > 0 ? int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture) : 0;
        }
        private set => EnteredText = Math.Clamp(value, 0, 9999).ToString(CultureInfo.InvariantCulture);
    }

    private ProgressionProgram Program => _status!.Program;

    private bool CountsSeconds => Program.Unit == ProgressionUnit.Seconds;

    private ProgressionSetPlan Current => _plan!.Sets[_set];

    /// <summary>Reads the day that is due and shows its first set. Called once, as the screen appears.</summary>
    public async Task LoadAsync()
    {
        if (_plan is not null || _over) return;

        var status = await _progressions.GetStatusAsync(ProgramId ?? string.Empty);
        var plan = status is null ? null : ProgressionPlanner.Plan(status);
        if (status is null || plan is null)
        {
            // Nothing to do here: the program is not being followed.
            _over = true;
            await _navigation.NavigateBackAsync();
            _closed.TrySetResult();
            return;
        }

        var profile = await _profiles.GetUserProfileAsync();
        Figure = profile.GetWorkoutFigure();
        SkinColor = profile.WorkoutSkinColor;
        HairColor = profile.WorkoutHairColor;
        ShirtColor = profile.WorkoutShirtColor;
        ShortsColor = profile.WorkoutShortsColor;
        _sounds = profile.IsWorkoutSoundsEnabled;

        // The warm-up is the person's answer for every workout of the module (the owner,
        // 2026-12-20: "switched on when wanted, as with the ordinary workouts"); its moves are
        // the program's own (his word the same day: not arm circles before squats).
        _warmup = profile.IsWorkoutWarmupEnabled ? status.Program.Warmup : [];

        _status = status;
        _plan = plan;
        Title = ProgressionText.Name(status.Program.Id);
        ShowExercise(plan.ExerciseId);

        if (_sounds) await _cues.PrepareAsync([]);
        _screen.KeepAwake(true);
        _startedAt = _time.GetUtcNow();
        _ticking = _timer.Start(TickInterval, Tick);
        if (_warmup.Count > 0) ShowWarmup(-1);
        else ShowSet(0);
    }

    private void ShowExercise(string id)
    {
        ExerciseId = id;
        ExerciseName = WorkoutText.ExerciseName(id);
    }

    // ---- The warm-up -------------------------------------------------------------

    /// <summary>
    /// A move of the warm-up, or with -1 the few seconds to get ready before the first one. The
    /// moves go by the clock one after another, twenty seconds each, and the figure shows each.
    /// </summary>
    private void ShowWarmup(int move)
    {
        _warmupMove = move;
        var ready = move < 0;
        var index = Math.Max(move, 0);
        ShowExercise(_warmup[index]);

        StageText = ready
            ? AppResources.WorkoutSessionGetReady
            : string.Format(AppResources.WorkoutProgressionWarmupOf, index + 1, _warmup.Count);
        NextText = ready
            ? string.Empty
            : string.Format(
                AppResources.WorkoutProgressionNextSet,
                WorkoutText.ExerciseName(index + 1 < _warmup.Count ? _warmup[index + 1] : _plan!.ExerciseId));

        Begin(
            ProgressionSessionPhase.Warmup,
            ready ? GetReadyTime : TimeSpan.FromSeconds(ProgressionProgram.WarmupMoveSeconds));
        OnPropertyChanged(nameof(IsWorking));
    }

    /// <summary>The warm-up is over, done or passed by: the first set of the day.</summary>
    private void EndWarmup()
    {
        _warmupMove = -1;
        NextText = string.Empty;
        ShowExercise(_plan!.ExerciseId);
        ShowSet(0);
    }

    /// <summary>The way past the warm-up: the person is warm already, or changed their mind.</summary>
    [RelayCommand]
    private void SkipWarmup()
    {
        if (Phase == ProgressionSessionPhase.Warmup) EndWarmup();
    }

    // ---- The steps of a day ----------------------------------------------------

    private void ShowSet(int index)
    {
        _set = index;
        var set = Current;
        var amount = ProgressionText.Amount(Program.Unit, set.Planned);

        StageText = _plan!.Kind == ProgressionDayKind.Test
            ? AppResources.WorkoutProgressionTestTitle
            : string.Format(AppResources.WorkoutProgressionSetOf, index + 1, _plan.Sets.Count);

        if (set.Open)
        {
            // A first test has nothing to aim at: the words alone.
            AmountText = set.Planned > 0 ? amount + "+" : string.Empty;
            HintText = set.Planned > 0
                ? AppResources.WorkoutProgressionAsManyAsYouCan + ", " + string.Format(AppResources.WorkoutProgressionAtLeast, amount)
                : AppResources.WorkoutProgressionAsManyAsYouCan;
        }
        else
        {
            AmountText = amount;
            HintText = string.Empty;
        }

        ButtonText = CountsSeconds ? AppResources.WorkoutProgressionHoldStart : AppResources.WorkoutProgressionDone;
        Phase = ProgressionSessionPhase.Set;
    }

    /// <summary>The one button of a set: "Done" for repetitions, "Start" and then "Stop" for a hold.</summary>
    [RelayCommand]
    private async Task PrimaryAsync()
    {
        if (_over || _plan is null) return;

        switch (Phase)
        {
            case ProgressionSessionPhase.Set when CountsSeconds:
                Begin(ProgressionSessionPhase.GetReady, GetReadyTime);
                StageText = AppResources.WorkoutSessionGetReady;
                ButtonText = AppResources.WorkoutProgressionHoldStop;
                break;

            case ProgressionSessionPhase.Set when Current.Open:
                Entered = Current.Planned;
                Phase = ProgressionSessionPhase.Enter;
                break;

            case ProgressionSessionPhase.Set:
                await SetDoneAsync(Current.Planned);
                break;

            case ProgressionSessionPhase.GetReady:
                // "Stop" before the hold began: back to the set, nothing held.
                ShowSet(_set);
                break;

            case ProgressionSessionPhase.Hold:
                await SetDoneAsync(Held());
                break;
        }
    }

    [RelayCommand]
    private void Increase() => Entered = Math.Min(Entered + 1, 9999);

    [RelayCommand]
    private void Decrease() => Entered = Math.Max(Entered - 1, 0);

    /// <summary>The number of the open set, as the person gave it.</summary>
    [RelayCommand]
    private Task SaveEnteredAsync() =>
        Phase == ProgressionSessionPhase.Enter ? SetDoneAsync(Math.Max(0, Entered)) : Task.CompletedTask;

    [RelayCommand]
    private void SkipRest()
    {
        if (Phase == ProgressionSessionPhase.Rest) ShowSet(_set + 1);
    }

    private async Task SetDoneAsync(int done)
    {
        _done.Add(done);
        if (_set + 1 >= _plan!.Sets.Count)
        {
            await CompleteAsync();
            return;
        }

        var next = _plan.Sets[_set + 1];
        NextText = string.Format(
            AppResources.WorkoutProgressionNextSet,
            ProgressionText.Amount(Program.Unit, next.Planned) + (next.Open ? "+" : string.Empty));
        StageText = AppResources.WorkoutProgressionRest;
        Begin(ProgressionSessionPhase.Rest, TimeSpan.FromSeconds(Current.RestSeconds));
        Signal(WorkoutSignal.Rest);
    }

    private void Begin(ProgressionSessionPhase phase, TimeSpan length)
    {
        _phaseStartedAt = _time.GetUtcNow();
        _phaseEndsAt = _phaseStartedAt + length;
        _warned = false;
        Phase = phase;
        Redraw();
    }

    /// <summary>Whole seconds held so far.</summary>
    private int Held() => (int)Math.Max(0, Math.Floor((_time.GetUtcNow() - _phaseStartedAt).TotalSeconds));

    private void Tick()
    {
        if (_over || !IsClockShown) return;

        var now = _time.GetUtcNow();
        var open = IsHold && Current.Open;

        if (!open && !_warned && _phaseEndsAt - now <= EndingSoon && _phaseEndsAt - _phaseStartedAt > EndingSoon)
        {
            _warned = true;
            Signal(WorkoutSignal.EndingSoon);
        }

        if (!open && now >= _phaseEndsAt)
        {
            switch (Phase)
            {
                case ProgressionSessionPhase.Warmup:
                    Signal(WorkoutSignal.ExerciseStart);
                    if (_warmupMove + 1 < _warmup.Count) ShowWarmup(_warmupMove + 1);
                    else EndWarmup();
                    return;

                case ProgressionSessionPhase.Rest:
                    Signal(WorkoutSignal.ExerciseStart);
                    ShowSet(_set + 1);
                    return;

                case ProgressionSessionPhase.GetReady:
                    Signal(WorkoutSignal.ExerciseStart);
                    StageText = _plan!.Kind == ProgressionDayKind.Test
                        ? AppResources.WorkoutProgressionTestTitle
                        : string.Format(AppResources.WorkoutProgressionSetOf, _set + 1, _plan.Sets.Count);
                    Begin(ProgressionSessionPhase.Hold, TimeSpan.FromSeconds(Current.Planned));
                    return;

                case ProgressionSessionPhase.Hold:
                    // A hold of so many seconds ends by itself, held in full.
                    _ = SetDoneAsync(Current.Planned);
                    return;
            }
        }

        Redraw();
    }

    private void Redraw()
    {
        var now = _time.GetUtcNow();
        var length = (_phaseEndsAt - _phaseStartedAt).TotalSeconds;

        if (IsHold && Current.Open)
        {
            // An open hold counts up; the ring fills towards the least asked for.
            var held = (now - _phaseStartedAt).TotalSeconds;
            ClockText = WorkoutText.Clock(Math.Floor(Math.Max(0, held)));
            Progress = length > 0 ? Math.Clamp(held / length, 0, 1) : 0;
            return;
        }

        var left = Math.Max(0, (_phaseEndsAt - now).TotalSeconds);
        ClockText = IsHold
            ? WorkoutText.Clock(left)
            : ((int)Math.Ceiling(left)).ToString(CultureInfo.InvariantCulture);
        Progress = length > 0 ? Math.Clamp(1 - left / length, 0, 1) : 1;
    }

    private void Signal(WorkoutSignal signal)
    {
        if (_sounds) _cues.Play(signal);
    }

    // ---- The end ---------------------------------------------------------------

    /// <summary>
    /// The cross. With no set done the screen is simply left. Otherwise the person is asked: the
    /// sets that were done are kept, and the day ends where it stands.
    /// </summary>
    [RelayCommand]
    private async Task CloseAsync()
    {
        if (_over || _asking) return;

        if (_done.Count > 0)
        {
            _asking = true;
            try
            {
                var sure = await _dialogs.ShowConfirmationAsync(
                    Title,
                    AppResources.WorkoutProgressionEndQuestion,
                    AppResources.WorkoutProgressionEndYes,
                    AppResources.WorkoutProgressionEndNo);
                if (!sure || _over) return;
            }
            finally
            {
                _asking = false;
            }
        }

        await CompleteAsync();
    }

    /// <summary>The screen went away without a word (the system's back): the day ends as it stands.</summary>
    public Task LeftAsync() => _over ? Task.CompletedTask : CompleteAsync(leave: false);

    private async Task CompleteAsync(bool leave = true)
    {
        if (_over) return;
        _over = true;
        Phase = ProgressionSessionPhase.Over;

        _ticking?.Dispose();
        _ticking = null;
        _screen.KeepAwake(false);
        if (_done.Count > 0 && _plan is not null && _done.Count >= _plan.Sets.Count) Signal(WorkoutSignal.Finish);
        _cues.Release();

        try
        {
            var kept = await RecordAsync();
            if (!leave) return;

            if (kept is { } done)
            {
                await _navigation.NavigateToAsync(
                    "../" + WorkoutRoutes.Summary,
                    new Dictionary<string, object>
                    {
                        [WorkoutRoutes.SessionParameter] = done.Session,
                        [WorkoutRoutes.ProgressionParameter] = done.Day
                    });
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

    /// <summary>
    /// Writes the day, and with it the workout of the diary it is: the row the streak, the habit
    /// of the day, the statistics and Health read. Null when nothing was done, or nothing could be
    /// written; the end of a day is no place for an error.
    /// </summary>
    private async Task<(WorkoutSessionRecord Session, ProgressionDayResult Day)?> RecordAsync()
    {
        if (_status?.Run is not { } run || _plan is null || _done.Count == 0) return null;

        try
        {
            var result = await _progressions.RecordDayAsync(run.Id, _plan, _done, _startedAt, _time.GetUtcNow());
            if (result.Day is null) return null;

            var session = ProgressionSessions.RecordOf(Program, _plan, result.Day);
            await _workouts.SaveSessionAsync(session);
            await _progressions.LinkSessionAsync(result.Day.Id, session.Id);

            // A workout that counts is physical activity: the habit of the day is ticked (never throws).
            if (_habitMarker is not null) await _habitMarker.MarkAsync(session);

            // And it goes to Health when the person allowed that (never throws).
            if (_health is not null)
            {
                await Task.WhenAny(_health.WriteAsync(session), Task.Delay(HealthPatience, _time));
            }

            return (session, result);
        }
        catch (ReadOnlyAccessException)
        {
            // The subscription lapsed while the day ran: the screen before the start refuses, not this one.
            return null;
        }
        catch (Exception ex)
        {
            _crashReporter?.Record("ProgressionSession.Record (survived)", ex);
            return null;
        }
    }
}
