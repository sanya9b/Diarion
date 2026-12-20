using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Models;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Photos;
using Diarion.Services.Store;

namespace Diarion.ViewModels;

public partial class HappyMomentsViewModel : BaseViewModel
{
    private readonly IAuxiliaryService _auxiliaryService;
    private readonly IPhotoService? _photos;

    private int _loads;
    private bool _savingMoment;

    public ObservableCollection<HappyMomentSlotItemViewModel> MomentSlots { get; } = new();

    /// <summary>
    /// The photo of the moment in the open form (spec 24, step E): one at most. For a moment that
    /// exists it is kept and deleted at once; for one being written it waits until the moment is saved.
    /// Null only where the screen is built without photos.
    /// </summary>
    public PhotoStripViewModel? Photo { get; }

    [ObservableProperty]
    private string _newMomentTitle = string.Empty;

    [ObservableProperty]
    private DateTime _newMomentDate = DateTime.Today;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAddMomentFormVisible))]
    [NotifyPropertyChangedFor(nameof(IsViewMomentFormVisible))]
    private HappyMomentSlotItemViewModel? _selectedEmptySlot;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationMessage))]
    private string _validationMessage = string.Empty;

    public HappyMomentsViewModel(IAuxiliaryService auxiliaryService, PhotoStripViewModel? photo = null, IPhotoService? photos = null)
    {
        _auxiliaryService = auxiliaryService;
        _photos = photos;
        Photo = photo;
        Title = AppResources.HappyMomentsTitle;

        // A photo added or deleted in the form shows on the moment's card in the list behind it.
        WeakReferenceMessenger.Default.Register<PhotosChangedMessage>(this, static (recipient, message) =>
        {
            // A moment being saved reads the list itself when it is done: the word that its
            // picture was kept starts no second reading beside that one.
            var viewModel = (HappyMomentsViewModel)recipient;
            if (!viewModel._savingMoment && message.Owner.StartsWith(MomentOwnerPrefix, StringComparison.Ordinal))
            {
                _ = viewModel.ReloadQuietlyAsync();
            }
        });
    }

    /// <summary>The list read again because a photo changed: nobody waits for it, so it fails nothing.</summary>
    private async Task ReloadQuietlyAsync()
    {
        try
        {
            await LoadAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"The happy moments were not read again: {ex}");
        }
    }

    private static readonly string MomentOwnerPrefix = PhotoOwner.HappyMoment(Guid.Empty).ToString().Split(':')[0] + ":";

    public bool IsAddMomentFormVisible => SelectedEmptySlot != null;
    public bool IsViewMomentFormVisible => SelectedEmptySlot?.IsFilled == true;
    public bool HasValidationMessage => !string.IsNullOrWhiteSpace(ValidationMessage);
    public DateTime MaxMomentDate => DateTime.Today;

    public async Task LoadAsync()
    {
        // The last reading asked for wins: an older one that comes back later shows nothing, so
        // two readings never build the list at the same time and a stale one never stays on screen.
        var load = Interlocked.Increment(ref _loads);
        IsBusy = true;

        try
        {
            var moments = await _auxiliaryService.GetHappyMomentsAsync();
            var photos = await PhotosOfAsync(moments);
            if (load != Volatile.Read(ref _loads)) return;

            // The slot the form is open for, as it is now and not as it was before the reading: a
            // form closed meanwhile (a moment just saved) is not opened again by a list read twice.
            var selectedSlotNumber = SelectedEmptySlot?.SlotNumber;

            MomentSlots.Clear();
            
            // Завжди порожній слот зверху
            int nextSlotNumber = moments.Any() ? moments.Max(x => x.SlotNumber) + 1 : 1;
            MomentSlots.Add(new HappyMomentSlotItemViewModel(nextSlotNumber, null));

            // Відмічені події спускаються вниз, сортовані за датою
            var orderedMoments = moments.OrderByDescending(x => x.Date).ThenByDescending(x => x.CreatedAt);
            foreach (var moment in orderedMoments)
            {
                var thumbnail = photos.TryGetValue(PhotoOwner.HappyMoment(moment.Id).ToString(), out var kept) && kept.Count > 0
                    ? kept[0].Thumbnail
                    : null;
                MomentSlots.Add(new HappyMomentSlotItemViewModel(moment.SlotNumber, moment, thumbnail));
            }

            SelectedEmptySlot = selectedSlotNumber.HasValue
                ? MomentSlots.FirstOrDefault(x => x.SlotNumber == selectedSlotNumber)
                : null;

            UpdateSelectedStates();
        }
        finally
        {
            if (load == Volatile.Read(ref _loads)) IsBusy = false;
        }
    }

    [RelayCommand]
    private void SelectSlot(HappyMomentSlotItemViewModel? slot)
    {
        if (slot == null)
        {
            return;
        }

        ValidationMessage = string.Empty;
        SelectedEmptySlot = ReferenceEquals(SelectedEmptySlot, slot) ? null : slot;
        NewMomentTitle = slot.MomentTitle;
        NewMomentDate = slot.Date ?? DateTime.Today;
        UpdateSelectedStates();
        ShowPhotoOf(SelectedEmptySlot);
    }

    /// <summary>The form's photo row follows the slot the form is open for.</summary>
    private void ShowPhotoOf(HappyMomentSlotItemViewModel? slot)
    {
        if (Photo is null) return;

        if (slot is null) Photo.Clear();
        else if (slot.MomentId is { } momentId) _ = Photo.LoadAsync(PhotoOwner.HappyMoment(momentId));
        else Photo.BeginWaiting(PhotoOwnerKind.HappyMoment);
    }

    /// <summary>The small pictures for the cards. A list of moments is not to fail over its pictures.</summary>
    private async Task<IReadOnlyDictionary<string, IReadOnlyList<Photo>>> PhotosOfAsync(IReadOnlyCollection<HappyMoment> moments)
    {
        if (_photos is not null && moments.Count > 0)
        {
            try
            {
                return await _photos.GetManyAsync(moments.Select(moment => PhotoOwner.HappyMoment(moment.Id)).ToList());
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"The photos of the happy moments were not read: {ex}");
            }
        }

        return new Dictionary<string, IReadOnlyList<Photo>>();
    }

    [RelayCommand]
    private async Task SaveSelectedMomentAsync()
    {
        if (SelectedEmptySlot == null)
        {
            return;
        }

        var normalizedTitle = (NewMomentTitle ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedTitle))
        {
            ValidationMessage = AppResources.HappyMomentsTitleRequiredMessage;
            return;
        }

        ValidationMessage = string.Empty;
        var moment = new HappyMoment
        {
            SlotNumber = SelectedEmptySlot.SlotNumber,
            Title = normalizedTitle,
            Date = NewMomentDate.Date
        };
        if (SelectedEmptySlot.MomentId is { } momentId) moment.Id = momentId;

        if (!await WriteGate.TryAsync(() => _auxiliaryService.SaveHappyMomentAsync(moment))) return;

        // The moment exists now, under the id the service gave or kept: the picture that waited
        // for it is kept with it.
        _savingMoment = true;
        try
        {
            if (Photo is not null) await Photo.KeepWaitingAsync(PhotoOwner.HappyMoment(moment.Id));
        }
        finally
        {
            _savingMoment = false;
        }

        SelectedEmptySlot = null;
        Photo?.Clear();
        NewMomentTitle = string.Empty;
        NewMomentDate = DateTime.Today;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task DeleteSelectedMomentAsync()
    {
        if (SelectedEmptySlot == null || SelectedEmptySlot.IsEmpty)
            return;

        if (!await WriteGate.TryAsync(() => _auxiliaryService.DeleteHappyMomentAsync(SelectedEmptySlot.SlotNumber))) return;
        
        SelectedEmptySlot = null;
        Photo?.Clear();
        await LoadAsync();
    }

    private void UpdateSelectedStates()
    {
        foreach (var slot in MomentSlots)
        {
            slot.IsSelected = slot.IsEmpty && SelectedEmptySlot?.SlotNumber == slot.SlotNumber;
        }
    }
}

public partial class HappyMomentSlotItemViewModel : ObservableObject
{
    public HappyMomentSlotItemViewModel(int slotNumber, HappyMoment? moment, byte[]? thumbnail = null)
    {
        SlotNumber = slotNumber;
        MomentId = moment?.Id;
        MomentTitle = moment?.Title ?? string.Empty;
        Date = moment?.Date.Date;
        Thumbnail = thumbnail;
    }

    public int SlotNumber { get; }

    /// <summary>The moment's own id; null for the empty slot, whose moment does not exist yet.</summary>
    public Guid? MomentId { get; }

    /// <summary>The small picture of the moment's photo; null when it has none.</summary>
    public byte[]? Thumbnail { get; }

    public bool HasPhoto => Thumbnail is { Length: > 0 };

    /// <summary>The sign of a kept moment, where no photo stands in its place.</summary>
    public bool ShowsSign => IsFilled && !HasPhoto;
    public string SlotNumberText => SlotNumber.ToString(CultureInfo.CurrentCulture);
    public string MomentTitle { get; }
    public DateTime? Date { get; }
    public string DateText => Date?.ToString("dd.MM", CultureInfo.CurrentCulture) ?? string.Empty;
    public bool IsFilled => !string.IsNullOrWhiteSpace(MomentTitle);
    public bool IsEmpty => !IsFilled;
    public string SlotCaption => IsEmpty ? AppResources.HappyMomentsFormTitle : string.Format(CultureInfo.CurrentCulture, AppResources.HappyMomentsSlotFormat, SlotNumberText);

    [ObservableProperty]
    private bool _isSelected;
}