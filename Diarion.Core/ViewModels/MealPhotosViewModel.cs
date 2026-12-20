using System;
using System.Collections.Generic;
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

/// <summary>
/// The photo of one meal in the day's food block: a small camera while there is none, the small
/// picture once there is one. A tap on the camera adds the photo; a tap on the picture opens it.
/// </summary>
public partial class MealPhotoSlot : ObservableObject
{
    private readonly Func<MealPhotoSlot, Task> _tap;

    internal MealPhotoSlot(DayMeal meal, Func<MealPhotoSlot, Task> tap)
    {
        Meal = meal;
        _tap = tap;
    }

    public DayMeal Meal { get; }

    /// <summary>The kept photo's id; empty while the meal has none.</summary>
    internal Guid PhotoId { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPhoto))]
    [NotifyPropertyChangedFor(nameof(ShowsCamera))]
    [NotifyPropertyChangedFor(nameof(Description))]
    private byte[]? _thumbnail;

    /// <summary>True while the camera is open for this meal or its picture is being kept.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsCamera))]
    private bool _isBusy;

    public bool HasPhoto => Thumbnail is not null;

    public bool ShowsCamera => !HasPhoto && !IsBusy;

    /// <summary>What a screen reader says of the button.</summary>
    public string Description => HasPhoto ? AppResources.MealPhotoOpen : AppResources.PhotosAdd;

    [RelayCommand]
    private Task TapAsync() => _tap(this);

    internal void Show(Photo? photo)
    {
        PhotoId = photo?.Id ?? Guid.Empty;
        Thumbnail = photo?.Thumbnail;
    }
}

/// <summary>
/// The photos of a day's meals (spec 24, step F; the owner's word of 2026-12-20: «можливість
/// фотографувати прийом їжі якраз в блоці головного меню де сніданок обід і так далі буде маленька
/// іконка зробити фото»). One photo a meal, taken with the camera or chosen from the gallery (his
/// word of the same day: «крім фото має бути змога вибрати з галереї фото за потреби») and kept at
/// once by the photo module every other photo of the diary lives in: a meal of a day is one more
/// kind of owner. Opened on the whole screen, the photo can be replaced or deleted there.
/// </summary>
public partial class MealPhotosViewModel : ObservableObject
{
    private readonly IPhotoService _photos;
    private readonly IPhotoSource _source;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly IAccessGuard _access;

    private DateTime? _day;
    private int _load;
    private bool _announcing;

    public MealPhotosViewModel(
        IPhotoService photos,
        IPhotoSource source,
        INavigationService navigation,
        IDialogService dialogs,
        IAccessGuard? access = null)
    {
        _photos = photos;
        _source = source;
        _navigation = navigation;
        _dialogs = dialogs;
        _access = access ?? AccessGuard.Unrestricted;

        Breakfast = new MealPhotoSlot(DayMeal.Breakfast, TapAsync);
        SecondBreakfast = new MealPhotoSlot(DayMeal.SecondBreakfast, TapAsync);
        Lunch = new MealPhotoSlot(DayMeal.Lunch, TapAsync);
        Snack = new MealPhotoSlot(DayMeal.Snack, TapAsync);
        Dinner = new MealPhotoSlot(DayMeal.Dinner, TapAsync);
        Slots = [Breakfast, SecondBreakfast, Lunch, Snack, Dinner];

        // A photo deleted or replaced on the full screen changes in its meal's row.
        WeakReferenceMessenger.Default.Register<PhotosChangedMessage>(this, static (recipient, message) =>
            _ = ((MealPhotosViewModel)recipient).OnPhotosChangedAsync(message));
    }

    public MealPhotoSlot Breakfast { get; }

    public MealPhotoSlot SecondBreakfast { get; }

    public MealPhotoSlot Lunch { get; }

    public MealPhotoSlot Snack { get; }

    public MealPhotoSlot Dinner { get; }

    /// <summary>The five meals in the order of the block.</summary>
    public IReadOnlyList<MealPhotoSlot> Slots { get; }

    /// <summary>What went wrong with the last photo added; empty when nothing did.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string _message = string.Empty;

    public bool HasMessage => Message.Length > 0;

    /// <summary>
    /// What the screen of the day does once a meal's photo is kept: a photographed meal is a meal
    /// that happened, so the day ticks it (the owner's «так» of 2026-12-20). Awaited, so that the
    /// tick is there when the camera's button comes back to rest.
    /// </summary>
    public Func<DateTime, DayMeal, Task>? WhenPhotographed { get; set; }

    /// <summary>
    /// Shows the photos of the day's meals. <paramref name="shown"/> is the switch of the food
    /// block: switched off, nothing is read. Never throws: the day is not to fail over it.
    /// </summary>
    public async Task LoadAsync(DateTime day, bool shown = true)
    {
        // The last day asked for wins: days are tapped faster than they are read.
        var load = Interlocked.Increment(ref _load);

        if (_day != day.Date) Message = string.Empty;

        if (!shown)
        {
            _day = null;
            foreach (var slot in Slots) slot.Show(null);
            return;
        }

        _day = day.Date;
        await ReadAsync(day.Date, load);
    }

    private async Task TapAsync(MealPhotoSlot slot)
    {
        if (_day is not { } day) return;

        if (slot.HasPhoto)
        {
            await _navigation.NavigateToAsync(
                PhotoRoutes.Viewer,
                new Dictionary<string, object> { [PhotoRoutes.PhotoIdParameter] = slot.PhotoId.ToString("N") });
            return;
        }

        // One photo at a time, whichever meal it is for.
        if (Slots.Any(other => other.IsBusy)) return;

        // A read-only diary is told so before the question and the camera, not after the picture.
        if (!_access.CanWrite)
        {
            WeakReferenceMessenger.Default.Send(new PaywallRequestedMessage(PaywallReason.WriteBlocked));
            return;
        }

        var owner = PhotoOwner.Meal(day, slot.Meal);
        slot.IsBusy = true;
        try
        {
            Message = string.Empty;

            // The camera or the gallery, as the person says. Backed out: nothing happened; what
            // went wrong is said.
            var got = await PhotoOrigin.OneAsync(_source, _dialogs, AppResources.PhotosAdd);
            if (got.Picture is not { } picture)
            {
                Message = got.Problem;
                return;
            }

            PhotoAddResult? result = null;
            if (!await WriteGate.TryAsync(async () => result = await _photos.AddAsync(owner, picture))) return;

            switch (result?.Outcome)
            {
                case PhotoAddOutcome.Added:
                    // Kept for the day it was taken for, whatever day the screen shows by now.
                    if (_day == day) slot.Show(result.Photo);
                    Announce(owner);
                    if (WhenPhotographed is { } tell) await tell(day, slot.Meal);
                    break;

                case PhotoAddOutcome.OwnerFull:
                    // The meal got its photo some other way meanwhile: show what is kept.
                    if (_day == day) await ReadAsync(day, Interlocked.Increment(ref _load));
                    break;

                default:
                    Message = AppResources.PhotosAddFailedOne;
                    break;
            }
        }
        finally
        {
            slot.IsBusy = false;
        }
    }

    /// <summary>Tells whoever else shows this meal's photo that it changed; this block shows it already.</summary>
    private void Announce(PhotoOwner owner)
    {
        _announcing = true;
        try
        {
            WeakReferenceMessenger.Default.Send(new PhotosChangedMessage(owner.ToString()));
        }
        finally
        {
            _announcing = false;
        }
    }

    private async Task OnPhotosChangedAsync(PhotosChangedMessage message)
    {
        if (_announcing || _day is not { } day) return;
        if (!Slots.Any(slot => PhotoOwner.Meal(day, slot.Meal).ToString() == message.Owner)) return;

        await ReadAsync(day, Interlocked.Increment(ref _load));
    }

    private async Task ReadAsync(DateTime day, int load)
    {
        try
        {
            var owners = Slots.Select(slot => PhotoOwner.Meal(day, slot.Meal)).ToList();
            var kept = await _photos.GetManyAsync(owners);
            if (load != _load) return;

            foreach (var slot in Slots)
            {
                var photo = kept.TryGetValue(PhotoOwner.Meal(day, slot.Meal).ToString(), out var photos)
                    ? photos.FirstOrDefault()
                    : null;

                // Only what differs is touched: a day read again with the same photos does not
                // blink. The picture is compared too: a replaced photo keeps its id.
                var same = (photo?.Id ?? Guid.Empty) == slot.PhotoId
                    && (photo?.Thumbnail ?? []).AsSpan().SequenceEqual(slot.Thumbnail ?? []);
                if (!same) slot.Show(photo);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"The photos of the meals of {day:yyyy-MM-dd} were not read: {ex}");
            if (load != _load) return;

            foreach (var slot in Slots) slot.Show(null);
        }
    }
}
