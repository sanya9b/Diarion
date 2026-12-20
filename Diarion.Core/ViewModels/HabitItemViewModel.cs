using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Diarion.Models;

namespace Diarion.ViewModels;

public partial class HabitItemViewModel : ObservableObject
{
    public HabitItem Model { get; }

    public HabitItemViewModel(HabitItem model)
    {
        Model = model;
        _habitId = model.HabitId;
        _name = model.Name;
        _isCompleted = model.IsCompleted;
        _amount = model.Amount;
    }

    [ObservableProperty]
    private Guid _habitId;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private bool _isCompleted;

    partial void OnIsCompletedChanged(bool value)
    {
        Model.IsCompleted = value;
    }

    /// <summary>
    /// Counted ("750 / 2000 ml") rather than ticked (spec 24, step C). Fixed for the life of the row:
    /// the measure comes with the day, and the day is read again after the habit is edited.
    /// </summary>
    public bool IsMeasured => Model.Measure != null;

    /// <summary>The plain habit: the box is the whole control.</summary>
    public bool IsYesNo => !IsMeasured;

    /// <summary>What was counted this day. Null: nothing yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressText))]
    private double? _amount;

    partial void OnAmountChanged(double? oldValue, double? newValue)
    {
        Model.Amount = newValue;
        if (Model.Measure is not { } measure) return;

        // The tick follows the count; a tick that did not come from counting is left alone.
        IsCompleted = HabitCounting.Judge(
            IsCompleted,
            hadReached: HabitCounting.Reaches(oldValue, measure),
            reached: HabitCounting.Reaches(newValue, measure));
    }

    /// <summary>"750 / 2000 мл". Empty for a yes/no habit.</summary>
    public string ProgressText => Model.Measure is { } measure ? HabitCounting.Progress(Amount, measure) : string.Empty;

    /// <summary>"2000 мл": the goal as the prompt for the amount names it.</summary>
    public string GoalText => Model.Measure is { } measure ? HabitCounting.Goal(measure) : string.Empty;

    /// <summary>The amount as it stands in the field when the person goes to type it; empty while nothing is counted.</summary>
    public string AmountText => Amount is { } counted ? HabitCounting.Format(counted) : string.Empty;

    /// <summary>"+250": what the button on the row says, and adds.</summary>
    public string StepText => Model.Measure is { } measure ? "+" + HabitCounting.Format(measure.Step) : string.Empty;

    [RelayCommand]
    private void AddStep()
    {
        if (Model.Measure is { } measure) SetAmount((Amount ?? 0) + measure.Step);
    }

    /// <summary>Puts the amount of the day. Zero is "nothing counted", stored as no amount at all.</summary>
    public void SetAmount(double value)
    {
        if (!IsMeasured) return;

        var counted = HabitCounting.Clamp(value);
        Amount = counted > 0 ? counted : null;
    }

    /// <summary>
    /// A workout of that many minutes was done this day (spec 22): a habit counted in minutes
    /// takes them and its tick follows the goal, any other habit is ticked. True when the row
    /// changed.
    /// </summary>
    public bool TakeActivity(double minutes)
    {
        if (minutes > 0 && HabitMinutes.Counts(Model.Measure))
        {
            SetAmount((Amount ?? 0) + minutes);
            return true;
        }

        if (IsCompleted) return false;

        IsCompleted = true;
        return true;
    }

    public void SyncToModel()
    {
        Model.HabitId = HabitId;
        Model.Name = Name;
        Model.IsCompleted = IsCompleted;
        Model.Amount = Amount;
    }
}
