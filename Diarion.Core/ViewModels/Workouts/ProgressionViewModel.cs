using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Store;
using Diarion.Services.Workouts;

namespace Diarion.ViewModels.Workouts;

/// <summary>A step of a program on its ladder.</summary>
public sealed record ProgressionStepRow(string Text, bool IsReached, bool IsCurrent);

/// <summary>A day that was done, as the program's screen lists it.</summary>
public sealed record ProgressionDayRow(string DateText, string Text, bool IsTest, bool IsStepReached);

/// <summary>
/// The screen of one program to a result (spec 22, R18): its ladder of steps, where the person
/// stands, what the next day asks for and the way into it, and the days done.
/// </summary>
[QueryProperty(nameof(ProgramId), WorkoutRoutes.ProgramParameter)]
public partial class ProgressionViewModel : BaseViewModel
{
    private readonly IProgressionService _progressions;
    private readonly IProfileService _profiles;
    private readonly IWorkoutAccess _gate;
    private readonly IAccessGuard _access;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly TimeProvider _time;

    private ProgressionStatus? _status;

    public ProgressionViewModel(
        IProgressionService progressions,
        IProfileService profiles,
        IWorkoutAccess gate,
        IAccessGuard access,
        INavigationService navigation,
        IDialogService dialogs,
        TimeProvider time)
    {
        _progressions = progressions;
        _profiles = profiles;
        _gate = gate;
        _access = access;
        _navigation = navigation;
        _dialogs = dialogs;
        _time = time;
    }

    /// <summary>Which program; set by the navigation before the screen appears.</summary>
    public string? ProgramId { get; set; }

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

    /// <summary>The exercise the figure shows: the one of the step being climbed.</summary>
    [ObservableProperty]
    private string _exerciseId = string.Empty;

    // ---- Where the person stands ----------------------------------------------

    [ObservableProperty]
    private string _about = string.Empty;

    [ObservableProperty]
    private string _goalText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLevelText))]
    private string _levelText = string.Empty;

    public bool HasLevelText => LevelText.Length > 0;

    [ObservableProperty]
    private double _share;

    /// <summary>
    /// "The program's goal: 50 in one go", under the step in hand; empty while the line above
    /// names that goal itself.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgramGoalText))]
    private string _programGoalText = string.Empty;

    public bool HasProgramGoalText => ProgramGoalText.Length > 0;

    public ObservableCollection<ProgressionStepRow> Steps { get; } = new();

    /// <summary>The program is being followed: it can be left, and begun anew.</summary>
    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDay))]
    private bool _isCompleted;

    /// <summary>"Completed on 12 January"; empty until the top step is reached.</summary>
    [ObservableProperty]
    private string _completedText = string.Empty;

    // ---- The next day ----------------------------------------------------------

    /// <summary>There is a day to do: always, but for a program climbed to the top.</summary>
    public bool HasDay => !IsCompleted;

    /// <summary>"Test" or "Training".</summary>
    [ObservableProperty]
    private string _dayTitle = string.Empty;

    /// <summary>What the day asks for: "5 sets: 6 · 7 · 6 · 5 · 6+".</summary>
    [ObservableProperty]
    private string _dayText = string.Empty;

    /// <summary>Why the day is what it is, when the person would not expect it: a test that came early.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDayNote))]
    private string _dayNote = string.Empty;

    public bool HasDayNote => DayNote.Length > 0;

    /// <summary>"Rest between sets: 60 s"; empty for a test.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRestText))]
    private string _restText = string.Empty;

    public bool HasRestText => RestText.Length > 0;

    /// <summary>Said when the day falls later than today: a day of rest is advised, and the person decides.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRestAdvice))]
    private string _restAdvice = string.Empty;

    public bool HasRestAdvice => RestAdvice.Length > 0;

    /// <summary>The word on the button: "Take the test", "Start training", or "Start over" at the top.</summary>
    [ObservableProperty]
    private string _startText = string.Empty;

    /// <summary>Only Plus opens the program, and the person has no Plus: the button says so.</summary>
    [ObservableProperty]
    private bool _isLocked;

    // ---- The warm-up -----------------------------------------------------------

    /// <summary>The program has a warm-up of its own to offer before the day.</summary>
    [ObservableProperty]
    private bool _isWarmupOffered;

    /// <summary>
    /// The person's answer to the offer of a warm-up before the day. It is the answer they give
    /// for every workout of the module (the owner, 2026-12-20: "switched on when wanted, as with
    /// the ordinary workouts"), kept with the profile: turned on here, it is on before a circuit too.
    /// </summary>
    [ObservableProperty]
    private bool _isWarmupOn;

    /// <summary>"4 exercises · 1:20": what the program's warm-up is, whether or not it is on.</summary>
    [ObservableProperty]
    private string _warmupText = string.Empty;

    // ---- The days done ---------------------------------------------------------

    public ObservableCollection<ProgressionDayRow> Days { get; } = new();

    [ObservableProperty]
    private bool _hasDays;

    public async Task LoadAsync()
    {
        var status = await _progressions.GetStatusAsync(ProgramId ?? string.Empty);
        if (status is null) return;

        var profile = await _profiles.GetUserProfileAsync();
        Figure = profile.GetWorkoutFigure();
        SkinColor = profile.WorkoutSkinColor;
        HairColor = profile.WorkoutHairColor;
        ShirtColor = profile.WorkoutShirtColor;
        ShortsColor = profile.WorkoutShortsColor;
        IsWarmupOn = profile.IsWorkoutWarmupEnabled;

        Show(status);
    }

    private void Show(ProgressionStatus status)
    {
        _status = status;
        var program = status.Program;
        var today = _time.GetLocalNow().Date;
        var culture = AppResources.Culture ?? CultureInfo.CurrentUICulture;

        // A run that was left is over: the screen shows the program as one not begun.
        var followed = status.IsActive || status.IsCompleted;
        var stepIndex = followed ? status.StepIndex : program.EntryStepIndex;
        var step = stepIndex < program.Steps.Count ? program.Steps[stepIndex] : null;

        Title = ProgressionText.Name(program.Id);
        About = ProgressionText.About(program.Id);
        ExerciseId = step?.ExerciseId ?? program.MainExerciseId;
        IsActive = status.IsActive;
        IsCompleted = status.IsCompleted;
        IsLocked = _gate.IsPlusNeeded;

        // The warm-up is the program's own: its moves, twenty seconds each.
        IsWarmupOffered = program.Warmup.Count > 0;
        WarmupText = WorkoutText.ExerciseCount(program.Warmup.Count) + " · " +
                     WorkoutText.Clock(program.Warmup.Count * ProgressionProgram.WarmupMoveSeconds);
        CompletedText = status.CompletedOn is { } completed
            ? string.Format(AppResources.WorkoutProgressionCompletedOn, completed.ToString("d MMMM", culture))
            : string.Empty;

        // Before a first test nobody knows where the person begins: no step is marked as theirs,
        // and the goal named is the program's own, as on its card.
        var known = followed && status.Days.Count > 0;
        var top = ProgressionText.Goal(program, program.Steps[^1]);
        var inHand = known && step is not null ? ProgressionText.StepInHand(program, step) : top;
        GoalText = string.Format(AppResources.WorkoutProgressionGoalLabel, inHand);
        ProgramGoalText = inHand == top ? string.Empty : string.Format(AppResources.WorkoutProgressionProgramGoal, top);
        LevelText = followed && status.Level is { } level
            ? string.Format(AppResources.WorkoutProgressionLevelNow, ProgressionText.Amount(program.Unit, level))
            : string.Empty;
        Share = status.IsCompleted ? 1 : status.IsActive ? status.ShareOfStep : 0;

        Steps.Clear();
        for (var i = 0; i < program.Steps.Count; i++)
        {
            Steps.Add(new ProgressionStepRow(
                ProgressionText.Step(program, program.Steps[i]),
                IsReached: known && i < stepIndex,
                IsCurrent: known && i == stepIndex));
        }

        ShowDay(status, today);

        Days.Clear();
        if (followed)
        {
            foreach (var day in status.Days.Reverse())
            {
                var done = ProgressionText.Done(program.Unit, day.Sets);
                Days.Add(new ProgressionDayRow(
                    day.Date.ToString("d MMMM", culture),
                    day.Kind == ProgressionDayKind.Test ? string.Format(AppResources.WorkoutProgressionDayTest, done) : done,
                    day.Kind == ProgressionDayKind.Test,
                    day.StepReached));
            }
        }

        HasDays = Days.Count > 0;
    }

    private void ShowDay(ProgressionStatus status, DateTime today)
    {
        var program = status.Program;
        var plan = ProgressionPlanner.Plan(status);
        RestAdvice = string.Empty;
        DayNote = string.Empty;

        if (status.IsCompleted)
        {
            DayTitle = string.Empty;
            DayText = string.Empty;
            RestText = string.Empty;
            StartText = AppResources.WorkoutProgressionRestart;
            return;
        }

        if (plan is null || plan.Kind == ProgressionDayKind.Test)
        {
            // A program not begun starts with a test too.
            DayTitle = AppResources.WorkoutProgressionTestTitle;
            DayText = program.Unit == ProgressionUnit.Seconds
                ? ProgressionText.TestHold(program.Id)
                : AppResources.WorkoutProgressionTestText;

            // A test that came early says why: the person did not ask for it.
            if (plan is { AfterShortfalls: true })
            {
                DayNote = AppResources.WorkoutProgressionTestAfterShortfalls;
            }

            RestText = string.Empty;
            StartText = AppResources.WorkoutProgressionStartTest;
        }
        else
        {
            DayTitle = AppResources.WorkoutProgressionTrainingTitle;
            DayText = string.Format(
                AppResources.WorkoutProgressionSetsText, plan.Sets.Count, ProgressionText.Sets(program.Unit, plan.Sets));
            RestText = string.Format(AppResources.WorkoutProgressionRestText, plan.Sets[0].RestSeconds);
            StartText = AppResources.WorkoutProgressionStartDay;
        }

        if (status.IsActive && status.NextDate(today) is { } next && next > today)
        {
            RestAdvice = string.Format(AppResources.WorkoutProgressionRestAdvice, ProgressionText.Day(next, today));
        }

        if (IsLocked) StartText = AppResources.WorkoutOpenWithPlus;
    }

    /// <summary>
    /// Into the day that is due. A program not begun, or left, is begun here; one climbed to the
    /// top is begun anew, after a question. The diary's rule and the tier are asked first.
    /// </summary>
    [RelayCommand]
    private async Task StartAsync()
    {
        if (_status is not { } status || !MayStart()) return;

        if (status.IsCompleted)
        {
            await RestartAsync();
            return;
        }

        // Before anything is begun: someone who declines the notice has begun no program.
        if (!await AgreedToTheHealthNoticeAsync()) return;

        if (!status.IsActive)
        {
            status = await _progressions.StartAsync(status.Program.Id, _time.GetLocalNow().Date);
            Show(status);
        }

        await _navigation.NavigateToAsync(
            WorkoutRoutes.ProgressionSession,
            new Dictionary<string, object> { [WorkoutRoutes.ProgramParameter] = status.Program.Id });
    }

    /// <summary>
    /// The health notice of the module (D16), read once before the very first session, whichever
    /// kind of workout that is: a day of a program can be the first as well as a circuit.
    /// </summary>
    private async Task<bool> AgreedToTheHealthNoticeAsync()
    {
        var profile = await _profiles.GetUserProfileAsync();
        if (profile.WorkoutDisclaimerAcceptedAt is not null) return true;

        var agreed = await _dialogs.ShowConfirmationAsync(
            AppResources.WorkoutDisclaimerTitle,
            AppResources.WorkoutDisclaimerText,
            AppResources.WorkoutDisclaimerAccept,
            AppResources.WorkoutDisclaimerCancel);
        if (!agreed) return false;

        profile.WorkoutDisclaimerAcceptedAt = _time.GetUtcNow().UtcDateTime;
        await _profiles.SaveUserProfileAsync(profile);
        return true;
    }

    /// <summary>Begins the program anew, from its test, when the person says so.</summary>
    [RelayCommand]
    private async Task RestartAsync()
    {
        if (_status is not { } status || !MayStart()) return;

        var sure = await _dialogs.ShowConfirmationAsync(
            ProgressionText.Name(status.Program.Id),
            AppResources.WorkoutProgressionRestartQuestion,
            AppResources.WorkoutProgressionRestart,
            AppResources.WorkoutProgressionCancel);
        if (!sure) return;

        Show(await _progressions.StartAsync(status.Program.Id, _time.GetLocalNow().Date));
    }

    /// <summary>
    /// The goal is the person's (the owner, 2026-12-20: "there must be a way to change the number
    /// I am going to"): asks for the number and lays the steps anew. What was reached stays
    /// reached; a program not begun yet is begun with the goal. What is not a number within the
    /// program's bounds is said and changes nothing.
    /// </summary>
    [RelayCommand]
    private async Task ChangeGoalAsync()
    {
        if (_status is not { } status || !MayStart()) return;

        var program = status.Program;
        var name = ProgressionText.Name(program.Id);
        var typed = await _dialogs.ShowNumberPromptAsync(
            name,
            string.Format(
                program.Unit == ProgressionUnit.Seconds
                    ? AppResources.WorkoutProgressionGoalQuestionHold
                    : AppResources.WorkoutProgressionGoalQuestionReps,
                program.MinGoal,
                program.MaxGoal),
            AppResources.WorkoutProgressionSave,
            AppResources.WorkoutProgressionCancel,
            program.Goal.ToString(CultureInfo.InvariantCulture),
            maxLength: 4);
        if (typed is null) return;

        if (!int.TryParse(typed.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var goal)
            || goal < program.MinGoal
            || goal > program.MaxGoal)
        {
            await _dialogs.ShowAlertAsync(
                name, string.Format(AppResources.WorkoutProgressionGoalInvalid, program.MinGoal, program.MaxGoal));
            return;
        }

        Show(await _progressions.SetGoalAsync(program.Id, goal, _time.GetLocalNow().Date));
    }

    /// <summary>Leaves the program when the person says so; what was done stays in the diary.</summary>
    [RelayCommand]
    private async Task LeaveAsync()
    {
        if (_status is not { IsActive: true } status || !MayWrite()) return;

        var sure = await _dialogs.ShowConfirmationAsync(
            ProgressionText.Name(status.Program.Id),
            AppResources.WorkoutProgressionLeaveQuestion,
            AppResources.WorkoutProgressionLeave,
            AppResources.WorkoutProgressionCancel);
        if (!sure) return;

        await _progressions.StopAsync(status.Program.Id, _time.GetLocalNow().Date);
        await LoadAsync();
    }

    /// <summary>The answer to the offer of a warm-up before the day, given on the program's screen and kept.</summary>
    [RelayCommand]
    private async Task ToggleWarmupAsync()
    {
        if (!IsWarmupOffered) return;

        var profile = await _profiles.GetUserProfileAsync();
        profile.IsWorkoutWarmupEnabled = !profile.IsWorkoutWarmupEnabled;
        await _profiles.SaveUserProfileAsync(profile);
        IsWarmupOn = profile.IsWorkoutWarmupEnabled;
    }

    [RelayCommand]
    private Task CloseAsync() => _navigation.NavigateBackAsync();

    /// <summary>The programs are Plus's (D14): without Plus the way in leads to the Plus screen.</summary>
    private bool MayStart()
    {
        if (!_gate.IsPlusNeeded) return MayWrite();

        WeakReferenceMessenger.Default.Send(new PaywallRequestedMessage(PaywallReason.PlusNeeded));
        return false;
    }

    /// <summary>A read-only diary changes nothing and is shown why.</summary>
    private bool MayWrite()
    {
        if (_access.CanWrite) return true;

        WeakReferenceMessenger.Default.Send(new PaywallRequestedMessage(PaywallReason.WriteBlocked));
        return false;
    }
}
