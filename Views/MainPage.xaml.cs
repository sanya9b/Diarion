using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Diagnostics;
using Diarion.Models;
using Diarion.ViewModels;
using Diarion.Resources.Styles;

namespace Diarion.Views;

public partial class MainPage : ContentPage
{
    private static readonly TimeSpan InitialLoadDelay = TimeSpan.FromMilliseconds(450);

    private readonly MainViewModel _viewModel;
    private readonly CycleRecordViewModel _cycleRecord;
    private bool _hasRenderedOnce;

    public MainPage(MainViewModel viewModel, CycleRecordViewModel cycleRecord)
    {
        using var _ = StartupTrace.Measure("MainPage..ctor");
        InitializeComponent();
        StartupTrace.Mark("MainPage.InitializeComponent complete");
        _viewModel = viewModel;
        BindingContext = _viewModel;

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;

        TourOverlay.AnchorResolver = AnchorFor;
        TourOverlay.PrepareStepAsync = PrepareTourStepAsync;
        TourOverlay.Tour = _viewModel.Tour;

        // The mood row's bubbles ask where their control is each time they are placed, so a card that
        // moved since — the strip under the date appearing, a banner, the calendar — cannot leave them
        // pointing at the wrong block.
        RefinePopover.AnchorResolver = MoodBlock.GetRefineAnchor;
        RefinePopover.PassThroughResolver = MoodBlock.GetFacesRowBounds;
        HourPopover.AnchorResolver = MoodBlock.GetHourChipAnchor;

        // Period recording lives on the home screen, in the health block (spec 18). Its panel has its
        // own view model, like the settings cards do; the block's chip opens it, and a scroll folds it
        // back, because a panel that stays while its chip scrolls away is wrong twice over.
        _cycleRecord = cycleRecord;
        CyclePopover.BindingContext = cycleRecord;
        CyclePopover.AnchorResolver = HealthBlock.GetCycleChipAnchor;
        // The panel's symptoms belong to the day this screen shows, not always to today.
        HealthBlock.RecordCycleCommand = new Command(() => cycleRecord.OpenCommand.Execute(viewModel.CurrentEntry?.Date));
        DiaryContainer.Scrolled += (_, _) =>
        {
            if (_cycleRecord.IsOpen) _cycleRecord.CloseCommand.Execute(null);
        };
    }

    private async void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsContentReady))
        {
            // The guide points at blocks that are not on screen until the profile has loaded, so it
            // waits for the same flag the content itself waits for.
            await TryStartTourAsync();
            return;
        }

        if (e.PropertyName == nameof(MainViewModel.IsPlannerMode))
        {
            if (_viewModel.IsPlannerMode)
            {
                if (PlannerContainer.Content == null)
                {
                    using var _ = StartupTrace.Measure("MainPage.LoadPlannerView");
                    PlannerContainer.Content = new PlannerView();
                }

                // The planner has its own scroll and sits below the whole header, so the header comes back.
                _ = DayHeader.TranslateToAsync(0, 0, Motion.FastMs, Motion.EaseOut);

                // Анімація: зникає Diary, з'являється Planner
                await DiaryContainer.FadeToAsync(0, Motion.FastMs, Motion.EaseOut);
                DiaryContainer.IsVisible = false;

                PlannerContainer.Opacity = 0;
                PlannerContainer.IsVisible = true;
                await PlannerContainer.FadeToAsync(1, Motion.FastMs, Motion.EaseOut);
            }
            else
            {
                // Анімація: зникає Planner, з'являється Diary
                await PlannerContainer.FadeToAsync(0, Motion.FastMs, Motion.EaseOut);
                PlannerContainer.IsVisible = false;

                DiaryContainer.Opacity = 0;
                DiaryContainer.IsVisible = true;
                // Back to where the diary was left: slide the header to match its scroll.
                _ = DayHeader.TranslateToAsync(0, HeaderOffsetFor(DiaryContainer.ScrollY), Motion.FastMs, Motion.EaseOut);
                await DiaryContainer.FadeToAsync(1, Motion.FastMs, Motion.EaseOut);
            }
        }
    }

    // --- The header over the diary ---------------------------------------------------------------
    // The diary scroll spans the page under the header (MainPage.xaml). Its top padding is the header's
    // height, and the header slides up by however far the diary has scrolled, until only the tabs are
    // left. Pure view geometry, so it lives here and not in the view model.

    private const double GapAboveTabs = 8;

    private void OnDayHeaderSizeChanged(object? sender, EventArgs e)
    {
        // The header grows when the calendar opens or a banner appears; the content has to start below
        // it either way, or the first card would sit under the header.
        if (DayHeader.Height <= 0) return;
        DiaryContainer.Padding = new Thickness(24, DayHeader.Height + 10, 24, 40);
        ApplyHeaderOffset();
    }

    private void OnDiaryScrolled(object? sender, ScrolledEventArgs e) => ApplyHeaderOffset();

    private void ApplyHeaderOffset()
    {
        // In planner mode the header is whole; the planner sits below it in the layout.
        if (_viewModel.IsPlannerMode) return;
        DayHeader.TranslationY = HeaderOffsetFor(DiaryContainer.ScrollY);
    }

    /// <summary>How far up the header sits for a given diary scroll: follows the scroll, stops at the tabs.</summary>
    private double HeaderOffsetFor(double scrollY)
    {
        // Everything above the tabs may slide away; the tabs stay, they are the only way to the planner.
        double collapsible = Math.Max(0, HeaderStack.Y + TabsAnchor.Y - GapAboveTabs);
        return -Math.Clamp(scrollY, 0, collapsible);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _ = _viewModel.FlushAutoSaveAsync();
    }

    protected override async void OnAppearing()
    {
        using var _ = StartupTrace.Measure("MainPage.OnAppearing");
        base.OnAppearing();

#if ANDROID || IOS || MACCATALYST
        if (await Plugin.LocalNotification.LocalNotificationCenter.Current.AreNotificationsEnabled() == false)
        {
            await Plugin.LocalNotification.LocalNotificationCenter.Current.RequestNotificationPermission();
        }
#endif

        StartupTrace.Mark($"MainPage.OnAppearing hasRenderedOnce={_hasRenderedOnce}");

        // Both things the strip depends on are changed elsewhere and land here: the generative model
        // is installed in settings, so this is the moment the chat tile can appear — or disappear, if
        // the model was deleted or AI switched off while we were away — and the tile order is written
        // by the onboarding module picker, which is dismissed onto this screen.
        await Diarion.Services.PageLoadGuard.RunAsync(this, async () =>
        {
            await _viewModel.QuickMenuSection.RefreshAsync();

            if (!_hasRenderedOnce)
            {
                _hasRenderedOnce = true;
                Dispatcher.DispatchDelayed(InitialLoadDelay, () =>
                {
                    StartupTrace.Mark("MainPage delayed LoadEntriesCommand dispatch");
                    _viewModel.LoadEntriesCommand.Execute(null);
                });
                return;
            }

            StartupTrace.Mark("MainPage immediate LoadEntriesCommand dispatch");
            _viewModel.LoadEntriesCommand.Execute(null);

            // Returning from settings after "show the guide again", and the ordinary case of the
            // onboarding modal being dismissed onto this screen.
            await TryStartTourAsync();
        });
    }

    // --- Home-screen guide (onboarding stage 2) ---------------------------------------------------
    // TourOverlayView does the drawing; this page answers the only two questions it cannot: which
    // element an id means, and what has to happen before that element can be measured.

    private async Task TryStartTourAsync()
    {
        if (_viewModel.Tour.IsActive) return;
        if (!_viewModel.IsContentReady) return;

        // Onboarding is a modal over this page, and it finishes by loading the profile — which flips
        // IsContentReady while the modal is still up. Starting there would run the whole guide behind
        // it, unseen and marked as seen. OnAppearing fires again when the modal pops.
        if (Navigation.ModalStack.Count > 0) return;

        await _viewModel.Tour.StartAsync(TourId.Home);
    }

    private async Task PrepareTourStepAsync(TourStep step)
    {
        // The blocks are the one target that lives only in the diary, and the guide runs over whichever
        // tab was left open.
        if (step.Id == TourStepId.DiaryBlocks && _viewModel.IsPlannerMode)
        {
            _viewModel.SwitchToDiaryModeCommand.Execute(null);
        }

        // Every target can be scrolled out of view now: the blocks scroll, and the header slides away
        // with them. Back to the top, header whole, before anything is measured.
        if (!_viewModel.IsPlannerMode)
        {
            await DiaryContainer.ScrollToAsync(0, 0, animated: false);
        }
        DayHeader.TranslationY = 0;
    }

    private VisualElement? AnchorFor(TourStepId id) => id switch
    {
        TourStepId.QuickMenu => QuickMenuAnchor,
        TourStepId.DayStrip => DayStripAnchor,
        TourStepId.Tabs => TabsAnchor,
        // The first block that survived the module picker, not the whole stack: the stack is taller
        // than the screen, and a hole that size highlights nothing.
        // With every block switched off, the quick note: it stood in that stack until the photos
        // came to stand beside it (spec 24, step E), and was what the tour showed then.
        TourStepId.DiaryBlocks => BlocksAnchor.Children.OfType<VisualElement>().FirstOrDefault(child => child.IsVisible) ?? QuickNoteBlock,
        _ => null
    };
}
