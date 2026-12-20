using System;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Diarion.Models;
using Diarion.Services;
using Diarion.Services.Store;

namespace Diarion.ViewModels;

public partial class HabitsSectionViewModel : ObservableObject
{
    private readonly IHabitService _habitService;
    private readonly IDialogService _dialogService;
    private readonly CalendarSectionViewModel _calendarSection;
    private readonly INavigationService _navigationService;

    [ObservableProperty]
    private DiaryEntryViewModel? _entry;

    [ObservableProperty]
    private bool _isEditHabitsMode;

    private HabitItemViewModel? _draggedHabit;

    public HabitsSectionViewModel(
        IHabitService habitService,
        IDialogService dialogService,
        CalendarSectionViewModel calendarSection,
        INavigationService navigationService)
    {
        _habitService = habitService;
        _dialogService = dialogService;
        _calendarSection = calendarSection;
        _navigationService = navigationService;
    }

    [RelayCommand]
    public void ToggleEditHabitsMode()
    {
        IsEditHabitsMode = !IsEditHabitsMode;
    }

    [RelayCommand]
    public void DragHabitStarting(HabitItemViewModel item)
    {
        _draggedHabit = item;
    }

    [RelayCommand]
    public void DropHabitCompleted()
    {
        _draggedHabit = null;
    }

    [RelayCommand]
    public async Task ReorderHabitsAsync(HabitItemViewModel targetItem)
    {
        if (_draggedHabit == null || targetItem == null || _draggedHabit == targetItem)
            return;

        if (Entry == null) return;

        int oldIndex = Entry.Habits.IndexOf(_draggedHabit);
        int newIndex = Entry.Habits.IndexOf(targetItem);

        if (oldIndex < 0 || newIndex < 0)
            return;

        Entry.Habits.Move(oldIndex, newIndex);

        var orderedIds = Entry.Habits.Select(h => h.HabitId).ToList();
        if (!await WriteGate.TryAsync(() => _habitService.UpdateHabitDefinitionsOrderAsync(orderedIds))) return;
    }

    [RelayCommand]
    public async Task AddHabitAsync()
    {
        // Opens the editor for a new habit (name + schedule). The daily section refreshes on return
        // because MainPage reloads the day in OnAppearing.
        await _navigationService.NavigateToAsync("HabitEditor");
    }

    [RelayCommand]
    public async Task EditHabitAsync(HabitItemViewModel item)
    {
        if (item == null) return;

        await _navigationService.NavigateToAsync("HabitEditor", new System.Collections.Generic.Dictionary<string, object>
        {
            { "HabitId", item.HabitId.ToString() }
        });
    }

    /// <summary>The field of the amount takes this many characters: room for any day's number.</summary>
    private const int AmountFieldLength = 9;

    /// <summary>
    /// The amount of a counted habit typed by hand (spec 24, step C): the way to put a number the +
    /// button does not make, and the only way to take one back. The row itself saves, as a tick does.
    /// </summary>
    [RelayCommand]
    public async Task EnterHabitAmountAsync(HabitItemViewModel item)
    {
        if (item is not { IsMeasured: true }) return;

        var typed = await _dialogService.ShowNumberPromptAsync(
            item.Name,
            string.Format(Diarion.Resources.Localization.AppResources.HabitAmountPromptFormat, item.GoalText),
            Diarion.Resources.Localization.AppResources.OkButtonLabel,
            Diarion.Resources.Localization.AppResources.CancelButtonLabel,
            item.AmountText,
            AmountFieldLength);

        // Backed out. An empty field accepted means "nothing counted", like a typed zero.
        if (typed is null) return;

        var amount = 0d;
        if (!string.IsNullOrWhiteSpace(typed) && !HabitCounting.TryParse(typed, out amount))
        {
            await _dialogService.ShowAlertAsync(
                item.Name,
                Diarion.Resources.Localization.AppResources.HabitAmountInvalid,
                Diarion.Resources.Localization.AppResources.OkButtonLabel);
            return;
        }

        item.SetAmount(amount);
    }

    [RelayCommand]
    public async Task DeleteHabitAsync(HabitItemViewModel item)
    {
        if (item == null || Entry == null) return;
        
        bool confirm = await _dialogService.ShowConfirmationAsync(
            Diarion.Resources.Localization.AppResources.DeleteHabitConfirmTitle,
            string.Format(Diarion.Resources.Localization.AppResources.DeleteHabitConfirmMessage, item.Name),
            Diarion.Resources.Localization.AppResources.DeleteConfirmYes,
            Diarion.Resources.Localization.AppResources.DeleteConfirmNo);
            
        if (!confirm) return;

        if (!await WriteGate.TryAsync(() => _habitService.DeleteHabitDefinitionAsync(item.HabitId, _calendarSection.GetSelectedDate()))) return;
        Entry.Habits.Remove(item);
    }
}
