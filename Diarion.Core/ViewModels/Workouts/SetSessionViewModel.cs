using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Workouts;

namespace Diarion.ViewModels.Workouts;

/// <summary>Where a session of sets stands on its screen.</summary>
public enum SetSessionPhase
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

    /// <summary>The session is done and being written.</summary>
    Over,

    /// <summary>The stretch after the last set, when the session has one: its moves by the clock.</summary>
    Stretch
}

/// <summary>One set as the screen of sets runs it.</summary>
public sealed record SetSessionStep
{
    public required string ExerciseId { get; init; }

    /// <summary>Repetitions, closed with "Done", or seconds, kept by the clock.</summary>
    public required ProgressionUnit Unit { get; init; }

    /// <summary>Repetitions or seconds; for an open set, the least to do, and 0 when there is nothing to aim at.</summary>
    public required int Planned { get; init; }

    /// <summary>True for "as many as you can": the person says how many it was.</summary>
    public bool Open { get; init; }

    /// <summary>The rest after the set; nothing rests after the last one.</summary>
    public int RestSeconds { get; init; }

    /// <summary>What stands over the name of the exercise while the set is on: "Set 2 of 5", "Test".</summary>
    public required string Stage { get; init; }

    /// <summary>The set is done with a weight in the hands: the screen shows how heavy and lets the person say.</summary>
    public bool Weighted { get; init; }

    /// <summary>The weight is a barbell's: the whole of it, growing by a pair of plates. Otherwise it is one dumbbell's.</summary>
    public bool Barbell { get; init; }

    /// <summary>The weight the exercise was last done with, in kilograms; null when it never was.</summary>
    public double? WeightKg { get; init; }
}

/// <summary>Everything a screen of sets runs: its sets in order, and what is done before and after them.</summary>
public sealed record SetSessionScript
{
    /// <summary>The name the screen goes under.</summary>
    public required string Title { get; init; }

    public required IReadOnlyList<SetSessionStep> Steps { get; init; }

    /// <summary>
    /// The moves of the warm-up, by the catalogue's ids. Done only when the person asked for a
    /// warm-up: the one answer they give for every workout of the module.
    /// </summary>
    public IReadOnlyList<string> Warmup { get; init; } = [];

    /// <summary>How long one move of the warm-up is done.</summary>
    public int WarmupMoveSeconds { get; init; } = ProgressionProgram.WarmupMoveSeconds;

    /// <summary>The moves of the stretch after the last set; whoever writes the script has already asked the person.</summary>
    public IReadOnlyList<string> Stretch { get; init; } = [];

    /// <summary>How long one move of the stretch is held.</summary>
    public int StretchMoveSeconds { get; init; } = 30;
}

/// <summary>
/// A session of sets (spec 22, R18, R19): sets one after another, each closed by the person with
/// "Done" (the owner's choice, 2026-12-20), and a rest that counts down between them. An open set
/// is "as many as you can", and the person says how many it was. A hold is kept by the clock
/// instead: it counts down a set of so many seconds and counts up an open one until "Stop".
/// <para>
/// When the person asked for a warm-up, the session begins with it: the moves one after another by
/// the clock, with a way past them. A session that has a stretch ends with it the same way. No
/// voice leads either, as none leads the sets.
/// </para>
/// <para>
/// The clock is the wall clock; the timer only asks for a redraw, so a screen that slept through a
/// rest wakes up at the next set.
/// </para>
/// <para>
/// A set done with a weight shows how heavy it is under its number (the owner's "weight with
/// history", 2026-12-20): the weight the exercise was last done with, a step up or down, or a
/// number typed. It is the person's to give or to leave: a set without one is still a set done.
/// </para>
/// <para>
/// What the sets are and where they are written is not here: a day of a program to a result and a
/// workout by sets each give their own (<see cref="ReadAsync"/>, <see cref="RecordAsync"/>).
/// </para>
/// </summary>
public abstract partial class SetSessionViewModel : BaseViewModel
{
    /// <summary>How often the screen is redrawn: often enough for the ring to turn and not tick.</summary>
    public static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(1000.0 / 30);

    /// <summary>The time to get into the position of a hold after "Start", and before the first move of a warm-up or a stretch.</summary>
    public static readonly TimeSpan GetReadyTime = TimeSpan.FromSeconds(5);

    /// <summary>A signal says that so much is left of a rest, a "get ready" or a counted hold.</summary>
    private static readonly TimeSpan EndingSoon = TimeSpan.FromSeconds(3);

    private readonly IProfileService _profiles;
    private readonly IWorkoutCuePlayer _cues;
    private readonly IUiTimer _timer;
    private readonly IScreenAwakeService _screen;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly TimeProvider _time;
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<int> _done = [];

    /// <summary>The weight of every set that was closed, in step with <see cref="_done"/>; null where none was given.</summary>
    private readonly List<double?> _doneWeights = [];

    /// <summary>The weight the person has for each exercise in this session, once the screen showed it.</summary>
    private readonly Dictionary<string, double?> _weightOf = new(StringComparer.Ordinal);

    /// <summary>The moves of the warm-up; empty when the person asked for none.</summary>
    private IReadOnlyList<string> _warmup = [];

    /// <summary>The moves of the block that is on: the warm-up or the stretch.</summary>
    private IReadOnlyList<string> _block = [];

    /// <summary>Which move of that block is on; -1 while the person gets ready for the first.</summary>
    private int _blockMove = -1;

    private SetSessionScript? _script;
    private IDisposable? _ticking;
    private DateTimeOffset _startedAt;
    private DateTimeOffset _phaseStartedAt;
    private DateTimeOffset _phaseEndsAt;
    private int _set;
    private bool _sounds = true;
    private bool _warned;
    private bool _asking;
    private bool _over;

    /// <summary>The rest in hand leads into another exercise: the screen already shows it.</summary>
    private bool _showsWhatFollows;

    protected SetSessionViewModel(
        IProfileService profiles,
        IWorkoutCuePlayer cues,
        IUiTimer timer,
        IScreenAwakeService screen,
        INavigationService navigation,
        IDialogService dialogs,
        TimeProvider time)
    {
        _profiles = profiles;
        _cues = cues;
        _timer = timer;
        _screen = screen;
        _navigation = navigation;
        _dialogs = dialogs;
        _time = time;
    }

    /// <summary>The clock the session lives by.</summary>
    protected TimeProvider Time => _time;

    /// <summary>Completes once the session is over, written and the screen left.</summary>
    public Task Closed => _closed.Task;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWarmup), nameof(IsStretch), nameof(IsSet), nameof(IsGetReady), nameof(IsHold), nameof(IsEnter), nameof(IsRest), nameof(IsClockShown), nameof(IsWorking), nameof(IsNextShown), nameof(IsButtonShown), nameof(IsFigurePlaying), nameof(IsWeightShown))]
    private SetSessionPhase _phase = SetSessionPhase.Loading;

    public bool IsSet => Phase == SetSessionPhase.Set;

    public bool IsGetReady => Phase == SetSessionPhase.GetReady;

    public bool IsHold => Phase == SetSessionPhase.Hold;

    public bool IsEnter => Phase == SetSessionPhase.Enter;

    public bool IsRest => Phase == SetSessionPhase.Rest;

    /// <summary>The warm-up is on: its "get ready" or one of its moves.</summary>
    public bool IsWarmup => Phase == SetSessionPhase.Warmup;

    /// <summary>The stretch is on: its "get ready" or one of its moves.</summary>
    public bool IsStretch => Phase == SetSessionPhase.Stretch;

    /// <summary>A clock runs on the screen: the warm-up, the stretch, a rest, a "get ready" or a hold.</summary>
    public bool IsClockShown => IsWarmup || IsStretch || IsRest || IsGetReady || IsHold;

    /// <summary>The clock counts work, not waiting: a hold being held, a move of the warm-up or the stretch being done.</summary>
    public bool IsWorking => IsHold || ((IsWarmup || IsStretch) && _blockMove >= 0);

    /// <summary>The line at the foot says what follows: through a rest, the warm-up and the stretch.</summary>
    public bool IsNextShown => IsRest || IsWarmup || IsStretch;

    /// <summary>The one button of a set is up: "Done", "Start" or "Stop".</summary>
    public bool IsButtonShown => IsSet || IsGetReady || IsHold;

    /// <summary>
    /// The figure moves while the person works, and stands still through a rest and while the
    /// number of a set that is over is given. Through a rest that leads into another exercise it
    /// shows that exercise, moving: what the person is about to do and has not seen yet.
    /// </summary>
    public bool IsFigurePlaying => (!IsRest || _showsWhatFollows) && !IsEnter;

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

    /// <summary>During a rest: "Next: 7"; during the warm-up and the stretch, the move that follows.</summary>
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

    // ---- The weight of the set in hand ------------------------------------------

    /// <summary>The set that waits is done with a weight: the row under its number is up.</summary>
    public bool IsWeightShown => IsSet && _script is not null && Current.Weighted;

    /// <summary>The weight of the set in hand, in kilograms; null while the person has given none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWeight), nameof(WeightText))]
    private double? _weight;

    /// <summary>A weight is given: plus and minus stand beside it. Without one the row only asks for it.</summary>
    public bool HasWeight => Weight is not null;

    /// <summary>"8 kg", or the words that ask for the weight while none is given.</summary>
    public string WeightText => Weight is { } kg ? WorkoutLoadText.Weight(kg) : AppResources.WorkoutLoadAsk;

    /// <summary>Whose weight the number is: "weight of one dumbbell", or the barbell's with its bar.</summary>
    public string WeightCaption => WorkoutLoadText.Caption(IsBarbell);

    /// <summary>The set in hand is done with a barbell.</summary>
    private bool IsBarbell => IsWeightShown && Current.Barbell;

    /// <summary>
    /// The weight of every set that was closed, in step with what <see cref="RecordAsync"/> is
    /// given; null where the person gave none or the set has none.
    /// </summary>
    protected IReadOnlyList<double?> DoneWeights => _doneWeights;

    private IReadOnlyList<SetSessionStep> Steps => _script!.Steps;

    private SetSessionStep Current => Steps[_set];

    private bool CountsSeconds => Current.Unit == ProgressionUnit.Seconds;

    // ---- What a session of sets is of -------------------------------------------

    /// <summary>
    /// The sets to run and what is done around them; null when there is nothing to do here, and
    /// the screen is left at once. Called once, as the screen appears.
    /// </summary>
    protected abstract Task<SetSessionScript?> ReadAsync();

    /// <summary>
    /// Writes what was done: <paramref name="done"/> has the number of every set that was closed,
    /// in order. Gives what the screen that asks how it went is opened with, or null when nothing
    /// was done or nothing could be written. Never throws: the end of a session is no place for
    /// an error.
    /// </summary>
    protected abstract Task<IDictionary<string, object>?> RecordAsync(
        IReadOnlyList<int> done, DateTimeOffset startedAt, DateTimeOffset endedAt);

    /// <summary>Reads the session and shows its first set. Called once, as the screen appears.</summary>
    public async Task LoadAsync()
    {
        if (_script is not null || _over) return;

        var script = await ReadAsync();
        if (script is null || script.Steps.Count == 0)
        {
            // Nothing to do here.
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
        // the session's own (his word the same day: not arm circles before squats).
        _warmup = profile.IsWorkoutWarmupEnabled ? script.Warmup : [];

        _script = script;
        Title = script.Title;
        ShowExercise(script.Steps[0].ExerciseId);

        if (_sounds) await _cues.PrepareAsync([]);
        _screen.KeepAwake(true);
        _startedAt = _time.GetUtcNow();
        _ticking = _timer.Start(TickInterval, Tick);
        if (_warmup.Count > 0) ShowBlock(SetSessionPhase.Warmup, _warmup, -1);
        else ShowSet(0);
    }

    private void ShowExercise(string id)
    {
        ExerciseId = id;
        ExerciseName = WorkoutText.ExerciseName(id);
    }

    // ---- The warm-up and the stretch ---------------------------------------------

    /// <summary>
    /// A move of the warm-up or of the stretch, or with -1 the few seconds to get ready before
    /// the first one. The moves go by the clock one after another, and the figure shows each.
    /// </summary>
    private void ShowBlock(SetSessionPhase block, IReadOnlyList<string> moves, int move)
    {
        _block = moves;
        _blockMove = move;
        var warmup = block == SetSessionPhase.Warmup;
        var ready = move < 0;
        var index = Math.Max(move, 0);
        ShowExercise(moves[index]);

        StageText = ready
            ? AppResources.WorkoutSessionGetReady
            : string.Format(
                warmup ? AppResources.WorkoutProgressionWarmupOf : AppResources.WorkoutSetStretchOf,
                index + 1,
                moves.Count);

        // After the last move of the warm-up comes the first set; after the last of the stretch, nothing.
        var follows = index + 1 < moves.Count ? moves[index + 1] : warmup ? Steps[0].ExerciseId : null;
        NextText = ready || follows is null
            ? string.Empty
            : string.Format(AppResources.WorkoutProgressionNextSet, WorkoutText.ExerciseName(follows));

        Begin(
            block,
            ready ? GetReadyTime : TimeSpan.FromSeconds(warmup ? _script!.WarmupMoveSeconds : _script!.StretchMoveSeconds));
        OnPropertyChanged(nameof(IsWorking));
    }

    /// <summary>The warm-up is over, done or passed by: the first set.</summary>
    private void EndWarmup()
    {
        _blockMove = -1;
        NextText = string.Empty;
        ShowSet(0);
    }

    /// <summary>The way past the warm-up: the person is warm already, or changed their mind.</summary>
    [RelayCommand]
    private void SkipWarmup()
    {
        if (Phase == SetSessionPhase.Warmup) EndWarmup();
    }

    /// <summary>The way past the stretch: every set is done, the session ends here.</summary>
    [RelayCommand]
    private Task SkipStretchAsync() =>
        Phase == SetSessionPhase.Stretch ? CompleteAsync() : Task.CompletedTask;

    // ---- The sets ---------------------------------------------------------------

    private void ShowSet(int index)
    {
        _set = index;
        _showsWhatFollows = false;
        var set = Current;
        var amount = ProgressionText.Amount(set.Unit, set.Planned);
        ShowExercise(set.ExerciseId);

        StageText = set.Stage;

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

        // The weight: what the person has for the exercise in this session, and before they
        // touched it, what the exercise was last done with.
        Weight = !set.Weighted ? null
            : _weightOf.TryGetValue(set.ExerciseId, out var kept) ? kept
            : WorkoutLoads.Normalize(set.WeightKg);

        ButtonText = CountsSeconds ? AppResources.WorkoutProgressionHoldStart : AppResources.WorkoutProgressionDone;
        Phase = SetSessionPhase.Set;
        OnPropertyChanged(nameof(IsWeightShown));
        OnPropertyChanged(nameof(WeightCaption));
    }

    private void PutWeight(double? kg)
    {
        if (!IsWeightShown) return;

        Weight = WorkoutLoads.Normalize(kg);
        _weightOf[Current.ExerciseId] = Weight;
    }

    /// <summary>A step heavier.</summary>
    [RelayCommand]
    private void IncreaseWeight() => PutWeight(WorkoutLoads.Stepped(Weight, 1, WorkoutLoads.StepOf(IsBarbell)));

    /// <summary>A step lighter; below the lightest there is no weight.</summary>
    [RelayCommand]
    private void DecreaseWeight() => PutWeight(WorkoutLoads.Stepped(Weight, -1, WorkoutLoads.StepOf(IsBarbell)));

    /// <summary>
    /// The weight as a number typed. An empty field or a zero takes the weight away; what is not a
    /// number, or backing out, changes nothing.
    /// </summary>
    [RelayCommand]
    private async Task EnterWeightAsync()
    {
        if (!IsWeightShown || _asking || _over) return;

        _asking = true;
        try
        {
            var set = _set;
            var typed = await _dialogs.ShowNumberPromptAsync(
                ExerciseName,
                WorkoutLoadText.Prompt(IsBarbell),
                AppResources.WorkoutProgressionSave,
                AppResources.WorkoutProgressionCancel,
                Weight is { } kg ? WorkoutLoadText.Number(kg) : string.Empty,
                maxLength: 6);

            if (typed is null || _over || set != _set || !IsWeightShown) return;
            if (WorkoutLoads.TryParse(typed, out var weight)) PutWeight(weight);
        }
        finally
        {
            _asking = false;
        }
    }

    /// <summary>The one button of a set: "Done" for repetitions, "Start" and then "Stop" for a hold.</summary>
    [RelayCommand]
    private async Task PrimaryAsync()
    {
        if (_over || _script is null) return;

        switch (Phase)
        {
            case SetSessionPhase.Set when CountsSeconds:
                Begin(SetSessionPhase.GetReady, GetReadyTime);
                StageText = AppResources.WorkoutSessionGetReady;
                ButtonText = AppResources.WorkoutProgressionHoldStop;
                break;

            case SetSessionPhase.Set when Current.Open:
                Entered = Current.Planned;
                Phase = SetSessionPhase.Enter;
                break;

            case SetSessionPhase.Set:
                await SetDoneAsync(Current.Planned);
                break;

            case SetSessionPhase.GetReady:
                // "Stop" before the hold began: back to the set, nothing held.
                ShowSet(_set);
                break;

            case SetSessionPhase.Hold:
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
        Phase == SetSessionPhase.Enter ? SetDoneAsync(Math.Max(0, Entered)) : Task.CompletedTask;

    [RelayCommand]
    private void SkipRest()
    {
        if (Phase == SetSessionPhase.Rest) ShowSet(_set + 1);
    }

    private async Task SetDoneAsync(int done)
    {
        _done.Add(done);
        _doneWeights.Add(Current.Weighted ? Weight : null);
        if (_set + 1 >= Steps.Count)
        {
            // The last set. A session that has a stretch goes on into it; any other is over.
            if (_script!.Stretch.Count > 0)
            {
                ShowBlock(SetSessionPhase.Stretch, _script.Stretch, -1);
                Signal(WorkoutSignal.Rest);
                return;
            }

            await CompleteAsync();
            return;
        }

        var rest = Current.RestSeconds;
        var next = Steps[_set + 1];
        var amount = ProgressionText.Amount(next.Unit, next.Planned) + (next.Open ? "+" : string.Empty);

        // A rest before another exercise already shows it, by its name and by the figure.
        var another = next.ExerciseId != Current.ExerciseId;
        NextText = string.Format(
            AppResources.WorkoutProgressionNextSet,
            another ? WorkoutText.ExerciseName(next.ExerciseId) + " · " + amount : amount);
        StageText = AppResources.WorkoutProgressionRest;
        if (another) ShowExercise(next.ExerciseId);
        _showsWhatFollows = another;

        Begin(SetSessionPhase.Rest, TimeSpan.FromSeconds(rest));
        Signal(WorkoutSignal.Rest);
    }

    private void Begin(SetSessionPhase phase, TimeSpan length)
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
                case SetSessionPhase.Warmup:
                    Signal(WorkoutSignal.ExerciseStart);
                    if (_blockMove + 1 < _block.Count) ShowBlock(SetSessionPhase.Warmup, _block, _blockMove + 1);
                    else EndWarmup();
                    return;

                case SetSessionPhase.Stretch:
                    if (_blockMove + 1 < _block.Count)
                    {
                        Signal(WorkoutSignal.ExerciseStart);
                        ShowBlock(SetSessionPhase.Stretch, _block, _blockMove + 1);
                    }
                    else
                    {
                        _ = CompleteAsync();
                    }

                    return;

                case SetSessionPhase.Rest:
                    Signal(WorkoutSignal.ExerciseStart);
                    ShowSet(_set + 1);
                    return;

                case SetSessionPhase.GetReady:
                    Signal(WorkoutSignal.ExerciseStart);
                    StageText = Current.Stage;
                    Begin(SetSessionPhase.Hold, TimeSpan.FromSeconds(Current.Planned));
                    return;

                case SetSessionPhase.Hold:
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
    /// sets that were done are kept, and the session ends where it stands.
    /// </summary>
    [RelayCommand]
    private async Task CloseAsync()
    {
        if (_over || _asking) return;

        // Through the stretch there is nothing left to lose: every set is done.
        if (_done.Count > 0 && !IsStretch)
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

    /// <summary>The screen went away without a word (the system's back): the session ends as it stands.</summary>
    public Task LeftAsync() => _over ? Task.CompletedTask : CompleteAsync(leave: false);

    private async Task CompleteAsync(bool leave = true)
    {
        if (_over) return;
        _over = true;
        Phase = SetSessionPhase.Over;

        _ticking?.Dispose();
        _ticking = null;
        _screen.KeepAwake(false);
        if (_done.Count > 0 && _script is not null && _done.Count >= _script.Steps.Count) Signal(WorkoutSignal.Finish);
        _cues.Release();

        try
        {
            var kept = _script is null || _done.Count == 0
                ? null
                : await RecordAsync(_done, _startedAt, _time.GetUtcNow());
            if (!leave) return;

            if (kept is not null)
            {
                await _navigation.NavigateToAsync("../" + WorkoutRoutes.Summary, kept);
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
}
