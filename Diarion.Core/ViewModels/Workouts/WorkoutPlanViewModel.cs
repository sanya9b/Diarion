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
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Store;
using Diarion.Services.Workouts;

namespace Diarion.ViewModels.Workouts;

/// <summary>One of the things a plan may be for: the general plan, or one that holds more of one kind of program.</summary>
public partial class WorkoutPlanGoalChoice : ObservableObject
{
    public WorkoutPlanGoalChoice(WorkoutPlanGoal goal)
    {
        Goal = goal;
        Name = WorkoutText.PlanGoalName(goal);
    }

    public WorkoutPlanGoal Goal { get; }

    public string Name { get; }

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>One of the lengths the goal in hand comes in: a month, two or three.</summary>
public partial class WorkoutPlanChoice : ObservableObject
{
    public WorkoutPlanChoice(WorkoutPlanDefinition plan)
    {
        Plan = plan;
        Name = WorkoutText.PlanLengthName(plan.Weeks.Count);
    }

    public WorkoutPlanDefinition Plan { get; }

    public string Name { get; }

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>A day of the week the person may train on.</summary>
public partial class WorkoutPlanWeekday : ObservableObject
{
    public WorkoutPlanWeekday(DayOfWeek day, string name, string fullName)
    {
        Day = day;
        Name = name;
        FullName = fullName;
    }

    public DayOfWeek Day { get; }

    /// <summary>The short name: "Пн", "Mo".</summary>
    public string Name { get; }

    /// <summary>The whole name, for a screen reader.</summary>
    public string FullName { get; }

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>One training day of a week of the plan, as a line of the list.</summary>
public sealed record WorkoutPlanDayRow(string Name, bool IsDone, bool IsNext)
{
    /// <summary>Neither done nor next: a day still ahead.</summary>
    public bool IsAhead => !IsDone && !IsNext;
}

/// <summary>One week of the plan: its number and the programs of its training days, in order.</summary>
public sealed record WorkoutPlanWeekRow(string Title, IReadOnlyList<WorkoutPlanDayRow> Days);

/// <summary>
/// The page of the training plan (spec 22, phase D; the scheme the owner approved on 2026-12-09).
/// <para>
/// With no plan being followed it is where one is chosen: what it is for (the general plan, or one
/// that holds more cardio, more for the abs or more for the glutes; the owner's word of 2026-12-09),
/// then how long, of the lengths that goal comes in; the days of the week, three by default and
/// from two to five; and, under them, what each week will hold for that many days. A plan is a
/// schedule of the shipped programs and nothing else: no minutes and no repeats, and the pace stays
/// with the person's level. The line under the goals says what the plans of a goal hold, and
/// promises nothing.
/// </para>
/// <para>
/// With a plan being followed it is where the plan is looked at: the days done, the day that comes
/// next, and the way to leave it. A workout of the plan is started from the module's screen, where
/// every workout is started; this page only shows where the plan stands.
/// </para>
/// </summary>
public partial class WorkoutPlanViewModel : BaseViewModel
{
    private readonly IWorkoutCatalog _catalog;
    private readonly IWorkoutService _workouts;
    private readonly IAccessGuard _access;
    private readonly IWorkoutAccess _gate;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly TimeProvider _time;
    private readonly IWorkoutReminderService? _reminders;
    private WorkoutPlanStatus? _following;

    public WorkoutPlanViewModel(
        IWorkoutCatalog catalog,
        IWorkoutService workouts,
        IAccessGuard access,
        IWorkoutAccess gate,
        INavigationService navigation,
        IDialogService dialogs,
        TimeProvider time,
        IWorkoutReminderService? reminders = null)
    {
        _catalog = catalog;
        _workouts = workouts;
        _access = access;
        _gate = gate;
        _navigation = navigation;
        _dialogs = dialogs;
        _time = time;
        _reminders = reminders;

        Title = AppResources.WorkoutPlanTitle;

        foreach (var goal in catalog.Plans.Select(p => p.Goal).Distinct().Order())
        {
            Goals.Add(new WorkoutPlanGoalChoice(goal));
        }

        var culture = AppResources.Culture ?? CultureInfo.CurrentCulture;
        var first = (int)culture.DateTimeFormat.FirstDayOfWeek;
        var offered = WorkoutPlanProgress.DefaultTrainingDays(WorkoutPlanDefinition.DefaultDaysPerWeek);
        for (var i = 0; i < 7; i++)
        {
            var day = (DayOfWeek)((first + i) % 7);
            Weekdays.Add(new WorkoutPlanWeekday(
                day,
                culture.DateTimeFormat.GetShortestDayName(day),
                culture.DateTimeFormat.GetDayName(day))
            {
                IsSelected = offered.Contains(day)
            });
        }

        if (Goals.Count > 0)
        {
            Goals[0].IsSelected = true;
        }

        ShowLengths();
        ShowChoice();
        ShowLock();

        // The paywall gone, with Plus or without it: the words on the button are read again.
        WeakReferenceMessenger.Default.Register<WorkoutPlanViewModel, PaywallClosedMessage>(
            this, static (page, _) => page.ShowLock());
    }

    /// <summary>What a plan may be for, the general plan first.</summary>
    public ObservableCollection<WorkoutPlanGoalChoice> Goals { get; } = new();

    /// <summary>The plans of the goal in hand, shortest first: the lengths it comes in.</summary>
    public ObservableCollection<WorkoutPlanChoice> Plans { get; } = new();

    /// <summary>The seven days of the week, in the order of the person's calendar.</summary>
    public ObservableCollection<WorkoutPlanWeekday> Weekdays { get; } = new();

    /// <summary>The weeks of the plan in hand, or of the plan being followed.</summary>
    public ObservableCollection<WorkoutPlanWeekRow> Weeks { get; } = new();

    /// <summary>True while a plan is being followed: the page shows it instead of the choice.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChoosing))]
    private bool _isFollowing;

    public bool IsChoosing => !IsFollowing;

    /// <summary>One line on what the plans of the goal in hand hold more of.</summary>
    [ObservableProperty]
    private string _goalAbout = string.Empty;

    /// <summary>
    /// The plan in hand or being followed, by its id; empty with none. It changes exactly when
    /// every week under the choice becomes another week, which is what the page wants to know.
    /// </summary>
    [ObservableProperty]
    private string _planId = string.Empty;

    /// <summary>The name of the plan in hand or being followed.</summary>
    [ObservableProperty]
    private string _planName = string.Empty;

    /// <summary>"Weeks: 4 · workouts: 12", for the plan and the days in hand.</summary>
    [ObservableProperty]
    private string _summaryText = string.Empty;

    /// <summary>"5 of 12 done", while a plan is being followed.</summary>
    [ObservableProperty]
    private string _progressText = string.Empty;

    /// <summary>The person's training days in words: "Пн, Ср, Пт".</summary>
    [ObservableProperty]
    private string _daysText = string.Empty;

    /// <summary>True when the days in hand are a number a plan can be followed with.</summary>
    [ObservableProperty]
    private bool _canStart;

    /// <summary>
    /// The words on the way into the plan: "Start the plan", or, for someone without Plus, what
    /// opens it. The plans are looked at by anyone; following one is Plus's (spec 22, D14).
    /// </summary>
    [ObservableProperty]
    private string _startText = AppResources.WorkoutPlanStartButton;

    /// <summary>Reads the plan being followed, if there is one. Called each time the page appears.</summary>
    public async Task LoadAsync()
    {
        ShowLock();
        _following = await _workouts.GetActivePlanAsync();
        IsFollowing = _following is not null;
        if (_following is null)
        {
            ShowChoice();
        }
        else
        {
            ShowFollowing(_following);
        }
    }

    /// <summary>
    /// Another goal: its own lengths, and its own weeks under them. The length that was in hand
    /// stays in hand where the goal comes in it.
    /// </summary>
    [RelayCommand]
    private void SelectGoal(WorkoutPlanGoalChoice? choice)
    {
        if (choice is null || choice.IsSelected || IsFollowing) return;

        foreach (var goal in Goals)
        {
            goal.IsSelected = ReferenceEquals(goal, choice);
        }

        ShowLengths();
        ShowChoice();
    }

    [RelayCommand]
    private void SelectPlan(WorkoutPlanChoice? choice)
    {
        if (choice is null || choice.IsSelected || IsFollowing) return;

        foreach (var plan in Plans)
        {
            plan.IsSelected = ReferenceEquals(plan, choice);
        }

        ShowChoice();
    }

    /// <summary>
    /// A press on a day of the week. The last two days cannot be taken away and a sixth cannot be
    /// added: the press does nothing then, and the line under the days says what the limits are.
    /// </summary>
    [RelayCommand]
    private void ToggleWeekday(WorkoutPlanWeekday? day)
    {
        if (day is null || IsFollowing) return;

        var chosen = Weekdays.Count(d => d.IsSelected);
        var plan = Selected;
        if (day.IsSelected && chosen <= WorkoutPlanDefinition.MinDaysPerWeek) return;
        if (!day.IsSelected && plan is not null && chosen >= plan.MaxDaysPerWeek) return;

        day.IsSelected = !day.IsSelected;
        ShowChoice();
    }

    /// <summary>Begins the plan in hand today, on the days in hand, and goes back to the module's screen.</summary>
    [RelayCommand]
    private async Task StartAsync()
    {
        if (IsFollowing || Selected is not { } plan || !CanStart || !CanFollow()) return;

        var days = Weekdays.Where(d => d.IsSelected).Select(d => d.Day).ToList();
        await _workouts.StartPlanAsync(plan.Id, days, _time.GetLocalNow().Date);
        await RemindAsync();
        await _navigation.NavigateBackAsync();
    }

    /// <summary>Leaves the plan being followed, after asking: the sessions done stay in the history.</summary>
    [RelayCommand]
    private async Task LeaveAsync()
    {
        if (!IsFollowing || !CanWrite()) return;

        var agreed = await _dialogs.ShowConfirmationAsync(
            AppResources.WorkoutPlanLeaveTitle,
            AppResources.WorkoutPlanLeaveText,
            AppResources.WorkoutPlanLeaveAccept,
            AppResources.CancelButtonLabel);
        if (!agreed) return;

        await _workouts.StopPlanAsync(_time.GetLocalNow().Date);
        await RemindAsync();
        await LoadAsync();
    }

    /// <summary>A plan begun or left changes which days are reminded of (D8), or whether any are.</summary>
    private Task RemindAsync() => _reminders?.RefreshAsync() ?? Task.CompletedTask;

    /// <summary>Back to the module's screen. Nothing is kept on the way: a plan begins with its button.</summary>
    [RelayCommand]
    private Task CloseAsync() => _navigation.NavigateBackAsync();

    private WorkoutPlanDefinition? Selected => Plans.FirstOrDefault(p => p.IsSelected)?.Plan;

    /// <summary>A read-only diary changes nothing and is shown why (AC7).</summary>
    private bool CanWrite()
    {
        if (_access.CanWrite) return true;

        WeakReferenceMessenger.Default.Send(new PaywallRequestedMessage(PaywallReason.WriteBlocked));
        return false;
    }

    /// <summary>
    /// Following a plan is Plus's (D14): begun without Plus, it leads to the Plus screen. With
    /// Plus, or while nobody is asked about the tier, the diary's own rule holds as everywhere.
    /// Leaving a plan is never locked: what a person began they may always end.
    /// </summary>
    private bool CanFollow()
    {
        if (!_gate.IsPlusNeeded) return CanWrite();

        WeakReferenceMessenger.Default.Send(new PaywallRequestedMessage(PaywallReason.PlusNeeded));
        return false;
    }

    private void ShowLock() =>
        StartText = _gate.IsPlusNeeded ? AppResources.WorkoutOpenWithPlus : AppResources.WorkoutPlanStartButton;

    /// <summary>
    /// The lengths the goal in hand comes in, shortest first, and the line on what its plans hold.
    /// The plan of the length that was in hand is the one in hand now; the shortest, where the goal
    /// has no plan that long.
    /// </summary>
    private void ShowLengths()
    {
        var goal = Goals.FirstOrDefault(g => g.IsSelected)?.Goal;
        var weeks = Selected?.Weeks.Count;

        Plans.Clear();
        foreach (var plan in _catalog.Plans.Where(p => p.Goal == goal).OrderBy(p => p.Weeks.Count))
        {
            Plans.Add(new WorkoutPlanChoice(plan));
        }

        var kept = Plans.FirstOrDefault(p => p.Plan.Weeks.Count == weeks) ?? Plans.FirstOrDefault();
        if (kept is not null)
        {
            kept.IsSelected = true;
        }

        GoalAbout = goal is { } known ? WorkoutText.PlanGoalAbout(known) : string.Empty;
    }

    /// <summary>The plan in hand for the days in hand: its length and what each week holds.</summary>
    private void ShowChoice()
    {
        var plan = Selected;
        var chosen = Weekdays.Count(d => d.IsSelected);
        CanStart = plan is not null
            && chosen >= WorkoutPlanDefinition.MinDaysPerWeek && chosen <= plan.MaxDaysPerWeek;
        PlanId = plan?.Id ?? string.Empty;
        PlanName = plan is null ? string.Empty : WorkoutText.PlanName(plan.Id);
        DaysText = DaysInWords(Weekdays.Where(d => d.IsSelected).Select(d => d.Day));
        ProgressText = string.Empty;

        Weeks.Clear();
        if (plan is null)
        {
            SummaryText = string.Empty;
            return;
        }

        var perWeek = plan.DaysPerWeek(chosen);
        SummaryText = Summary(plan.Weeks.Count, plan.Weeks.Count * perWeek);
        for (var week = 0; week < plan.Weeks.Count; week++)
        {
            Weeks.Add(new WorkoutPlanWeekRow(
                WeekTitle(week),
                plan.DaysOf(week, perWeek).Select(d => new WorkoutPlanDayRow(WorkoutText.WorkoutName(d.Workout), false, false)).ToList()));
        }
    }

    /// <summary>The plan being followed: which days are done, which comes next.</summary>
    private void ShowFollowing(WorkoutPlanStatus status)
    {
        var plan = status.Plan!;
        PlanId = plan.Id;
        PlanName = WorkoutText.PlanName(plan.Id);
        SummaryText = Summary(plan.Weeks.Count, status.TotalDays);
        ProgressText = string.Format(
            AppResources.Culture ?? CultureInfo.CurrentCulture,
            AppResources.WorkoutPlanDoneFormat, status.DaysDone.Count, status.TotalDays);
        DaysText = DaysInWords(status.Run.Schedule.DaysOfWeek.Select(d => (DayOfWeek)d));
        CanStart = false;

        var next = status.NextDayIndex;
        Weeks.Clear();
        for (var week = 0; week < plan.Weeks.Count; week++)
        {
            var from = week * status.DaysPerWeek;
            Weeks.Add(new WorkoutPlanWeekRow(
                WeekTitle(week),
                plan.DaysOf(week, status.DaysPerWeek)
                    .Select((d, i) => new WorkoutPlanDayRow(
                        WorkoutText.WorkoutName(d.Workout), status.DaysDone.Contains(from + i), next == from + i))
                    .ToList()));
        }
    }

    private static string WeekTitle(int week) => string.Format(
        AppResources.Culture ?? CultureInfo.CurrentCulture, AppResources.WorkoutPlanWeekFormat, week + 1);

    private static string Summary(int weeks, int workouts) => string.Format(
        AppResources.Culture ?? CultureInfo.CurrentCulture, AppResources.WorkoutPlanSummaryFormat, weeks, workouts);

    /// <summary>The days in the order of the person's calendar, by their short names.</summary>
    private string DaysInWords(IEnumerable<DayOfWeek> days)
    {
        var chosen = days.ToHashSet();
        return string.Join(", ", Weekdays.Where(d => chosen.Contains(d.Day)).Select(d => d.Name));
    }
}
