using System.ComponentModel;
using Diarion.Controls;
using Diarion.Converters;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Resources.Styles;
using Diarion.Services.Workouts;
using Diarion.ViewModels.Workouts;

namespace Diarion.Views;

/// <summary>
/// The workouts module's own screen (spec 22, R11). The page's own part is what the view model
/// cannot know: how the three leaves and the cards come and go, the sheet (how it rises, how tall
/// its list may be, the fade between the list and the exercise a row was pressed for), and the
/// three figures - the one of the day, which goes through the day's workout while the person looks
/// at it, the one of the sheet, which shows an exercise, and one nobody sees, which draws the small
/// pictures every list and card of the module shows.
/// </summary>
public partial class WorkoutsPage : ContentPage
{
    /// <summary>The share of the page the list of exercises may take; the rest is the sheet's heading, its button and the page behind.</summary>
    private const double ListShare = 0.56;

    /// <summary>What the sheet needs besides the list (its heading, the pace line, the button) and a strip of the page above it.</summary>
    private const double SheetChrome = 300;

    /// <summary>What an offer (of a warm-up, of a stretch) adds to that: its row and the gap under the rows.</summary>
    private const double WarmupRoom = 58;

    /// <summary>What the second offer adds when both are there: one more row.</summary>
    private const double OfferRow = 48;

    /// <summary>What the plan's line under the pace adds, for the plan's workout on the plan's day.</summary>
    private const double PlanNoteRoom = 20;

    /// <summary>What the row of levels adds, for a workout a level shapes: the row and the gap under it.</summary>
    private const double LevelRoom = 50;

    /// <summary>What the line on what the workout is adds: up to two lines of small text.</summary>
    private const double AboutRoom = 36;

    /// <summary>The least room the exercise on show asks for: its figure, its name and the way back.</summary>
    private const double ExerciseRoom = 320;

    /// <summary>The room an exercise of the library is shown in, where there is no list to keep the height of.</summary>
    private const double ViewerRoom = 400;

    /// <summary>What the sheet of one exercise needs besides it, and a strip of the page above.</summary>
    private const double ViewerChrome = 220;

    /// <summary>How far the knob of a switch goes: the track without the knob and the padding.</summary>
    private const double KnobTravel = 18;

    /// <summary>The gap between the thumb of the levels and the edge of its track, as the markup has it.</summary>
    private const double LevelThumbInset = 3;

    /// <summary>How far a leaf rises as it comes, and the workouts as they are looked through another way: a hint of movement, done many times.</summary>
    private const double LeafRise = 8;
    private const double GridRise = 6;

    /// <summary>The scale the blocks of the first leaf come from, the first time the screen is seen.</summary>
    private const double EntranceScale = 0.97;

    /// <summary>The scale today's disc and the streak come from after a workout that counts.</summary>
    private const double DoneScale = 0.95;

    /// <summary>The gap between two blocks coming in, within the 30-80 ms the motion rules give a stagger.</summary>
    private const int EntranceStepMs = 40;

    /// <summary>How many pictures are asked of the figure at once: each request has ten seconds, and a large picture takes its time on a slow phone.</summary>
    private const int PicturesAtOnce = 6;

    /// <summary>How many films for the watch are asked of the figure at once: a film is a dozen pictures and more.</summary>
    private const int FilmsAtOnce = 3;

    /// <summary>How long the figure of the day has to itself before the films are begun: one 3D page loading at a time.</summary>
    private static readonly TimeSpan FilmsWait = TimeSpan.FromSeconds(2);

    /// <summary>The margin of the page, as the markup has it.</summary>
    private const double PageMargin = 24;

    /// <summary>The gap between the two tiles of a row, of the workouts and of the library alike.</summary>
    private const double TileGap = 12;

    /// <summary>What the figure on show stands on: the sheet.</summary>
    private const string SheetSurface = "Theme_Snow_Black";

    private readonly WorkoutsViewModel _viewModel;
    private ExerciseFigureView? _figure;
    private ExerciseFigureView? _hero;
    private IDispatcherTimer? _tour;
    private bool _shown;
    private bool _entered;
    private bool _drawing;

    /// <summary>True while the films for the watch are being drawn.</summary>
    private bool _filming;
    private double _room;
    private double _viewerRoom;

    public WorkoutsPage(WorkoutsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
        _viewModel.PropertyChanged += OnViewModelChanged;
        foreach (var level in _viewModel.Levels)
        {
            level.PropertyChanged += OnLevelChanged;
        }

        // The thumb is a third of its track, and the track has no width until the sheet is laid out.
        LevelRow.SizeChanged += (_, _) => PlaceLevelThumb(animated: false);

        // The blocks of the first leaf come in once what they say has been read (see EnterAsync).
        foreach (var block in EntranceBlocks())
        {
            block.Opacity = 0;
        }
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _shown = true;

        // Back from a session: the sheet made way for it while this page was already covered.
        if (!_viewModel.IsPreviewOpen)
        {
            PreviewOverlay.IsVisible = false;
            ShowList();
        }

        // Before the load: which pictures are kept depends on what they are drawn on and how large.
        _viewModel.PictureStyle = WorkoutPictures.Style();

        // Every time: a session that has just ended, or a workout just built, changes what is shown.
        var done = _viewModel.SessionsDone;
        await Diarion.Services.PageLoadGuard.RunAsync(this, () => _viewModel.LoadAsync());

        PlaceKnob(animated: false);
        PlaceLevelThumb(animated: false);

        if (!_entered)
        {
            _entered = true;
            await EnterAsync();
        }
        else if (_viewModel.SessionsDone > done)
        {
            // Back from a workout that counts; the view model has turned to the leaf of the day.
            await ShowDayDoneAsync();
        }

        // The pictures first, then the figure of the day: one 3D page loading at a time. Until the
        // figure is there the day's workout is gone through in pictures.
        StartTour();
        await DrawMissingPicturesAsync();
        EnsureHero();

        // Last, and only while this screen is in front: the films for the watch take the longest,
        // and nothing here waits for them.
        await DrawWatchFilmsAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _shown = false;

        // A session is on its way, or another page of the module: the figure of the day gives its
        // page back, and the session's own figure has the phone to itself.
        StopTour();
        DropHero();
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width > 0) Resources["TileWidth"] = Math.Floor((width - 2 * PageMargin - TileGap) / 2);
        if (height > 0) GiveRoom(height);
    }

    /// <summary>
    /// How tall the list of the sheet may be on a page this tall. A list in a sheet that sizes to
    /// its content asks for its whole length; without a limit a long session pushes the button
    /// under it past the bottom edge. On a short screen the share alone would still be too much:
    /// the button comes first. Asked again each time the sheet opens: the plan's line, the levels
    /// and the line on what the workout is are there for one workout and not for the next.
    /// </summary>
    private void GiveRoom(double height)
    {
        var offers = (_viewModel.IsWarmupOffered ? 1 : 0) + (_viewModel.IsStretchOffered ? 1 : 0);
        var chrome = SheetChrome + (offers > 0 ? WarmupRoom + (offers - 1) * OfferRow : 0)
            + (_viewModel.HasPlanNote ? PlanNoteRoom : 0)
            + (_viewModel.IsLevelChoiceShown ? LevelRoom : 0)
            + (_viewModel.HasWorkoutAbout ? AboutRoom : 0);
        _room = Math.Max(0, Math.Min(height * ListShare, height - chrome));
        _viewerRoom = Math.Max(0, Math.Min(ViewerRoom, height - ViewerChrome));
        PreviewList.MaximumHeightRequest = _room;
        if (!_viewModel.IsExerciseShown) ExercisePanel.HeightRequest = Math.Min(ExerciseRoom, _room);
    }

    /// <summary>The system "back" goes from the exercise to the list, from the list to the page, and only then away.</summary>
    protected override bool OnBackButtonPressed()
    {
        if (!_viewModel.IsPreviewOpen) return base.OnBackButtonPressed();

        if (_viewModel.IsExerciseShown) _viewModel.HideExerciseCommand.Execute(null);
        else _viewModel.ClosePreviewCommand.Execute(null);
        return true;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(WorkoutsViewModel.Tab):
                _ = ShowLeafAsync();
                ShowDay();
                break;

            case nameof(WorkoutsViewModel.Filter):
                _ = ShowGridAsync();
                break;

            case nameof(WorkoutsViewModel.LibraryFilter):
                _ = ShowLibraryAsync();
                break;

            case nameof(WorkoutsViewModel.PlanProgress):
                // The first time it is the entrance that draws the ring (see EnterAsync). After
                // that it goes on from where it stood: a day of the plan has just been done.
                if (_entered) _ = SweepRingAsync(PlanRing.Progress);
                break;

            case nameof(WorkoutsViewModel.IsWarmupOn):
            case nameof(WorkoutsViewModel.IsStretchOn):
                var open = _viewModel.IsPreviewOpen && _viewModel.IsSessionPreview;
                PlaceKnob(animated: open);
                if (open) _ = ShowListAnewAsync();
                break;

            case nameof(WorkoutsViewModel.IsPreviewOpen):
                _ = _viewModel.IsPreviewOpen ? ShowPreviewAsync() : HidePreviewAsync();
                ShowDay();
                break;

            case nameof(WorkoutsViewModel.IsExerciseShown):
                _ = ShowBodyAsync(_viewModel.IsExerciseShown);
                break;
        }
    }

    /// <summary>
    /// Another level in hand: the thumb goes to its name, sliding when the person has just pressed
    /// it, and the list, which the level may have changed, fades in anew.
    /// </summary>
    private void OnLevelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(WorkoutLevelChoice.IsSelected) || sender is not WorkoutLevelChoice { IsSelected: true }) return;

        var open = _viewModel.IsPreviewOpen && _viewModel.IsSessionPreview;
        PlaceLevelThumb(animated: open);
        if (open) _ = ShowListAnewAsync();
    }

    // ---- The page: its leaves and its cards ---------------------------------------

    private VisualElement[] EntranceBlocks() => [HeroCard, WeekCard, PlanCard, HistoryCard];

    /// <summary>
    /// The first time the screen is seen its blocks come in one after another, from a little
    /// smaller and from nothing; the discs of the week follow one by one, and the ring of the plan
    /// fills to where the plan has got. A screen opened a few times a week, so it may. Never again
    /// while the page lives: coming back from a session finds everything where it was. Whatever
    /// happens on the way, everything ends up fully there.
    /// </summary>
    private async Task EnterAsync()
    {
        var blocks = EntranceBlocks();
        var days = WeekDays.Children.OfType<VisualElement>().ToList();
        try
        {
            var steps = new List<Task>();
            for (var i = 0; i < blocks.Length; i++)
            {
                blocks[i].Scale = Motion.Scale(EntranceScale);
                steps.Add(EnterAsync(blocks[i], i * EntranceStepMs));
            }

            // Opacity alone: with motion reduced the discs still come one by one, and nothing moves.
            for (var i = 0; i < days.Count; i++)
            {
                days[i].Opacity = 0;
                steps.Add(FadeInAsync(days[i], (i + 1) * EntranceStepMs));
            }

            steps.Add(SweepRingAsync(0));
            await Task.WhenAll(steps);
        }
        finally
        {
            foreach (var block in blocks)
            {
                block.Opacity = 1;
                block.Scale = 1;
            }

            foreach (var day in days)
            {
                day.Opacity = 1;
            }

            PlanRing.Progress = _viewModel.PlanProgress;
        }
    }

    private static async Task EnterAsync(VisualElement block, int delayMs)
    {
        if (delayMs > 0) await Task.Delay(delayMs);

        await Task.WhenAll(
            block.FadeToAsync(1, Motion.StandardMs, Motion.EaseOut),
            block.ScaleToAsync(1, Motion.StandardMs, Motion.EaseOut));
    }

    private static async Task FadeInAsync(VisualElement element, int delayMs)
    {
        await Task.Delay(delayMs);
        await element.FadeToAsync(1, Motion.FastMs, Motion.EaseOut);
    }

    /// <summary>
    /// The ring of the plan fills from <paramref name="from"/> to where the plan has got: from
    /// nothing the first time the screen is seen, from where it stood when a day of the plan has
    /// just been done. With motion reduced, with no plan, or when the plan has gone back (it was
    /// left, another was begun), it is simply where it belongs.
    /// </summary>
    private Task SweepRingAsync(double from)
    {
        var target = _viewModel.PlanProgress;
        PlanRing.AbortAnimation(nameof(SweepRingAsync));
        if (Motion.ReduceMotion || target <= from)
        {
            PlanRing.Progress = target;
            return Task.CompletedTask;
        }

        var done = new TaskCompletionSource();
        PlanRing.Progress = from;
        new Animation(value => PlanRing.Progress = value, from, target).Commit(
            PlanRing, nameof(SweepRingAsync), length: Motion.OverlayMs, easing: Motion.EaseOut,
            finished: (_, _) => done.TrySetResult());
        return done.Task;
    }

    /// <summary>
    /// Back from a workout that counts: the disc of today, now ticked, and the streak come in
    /// anew, from a little smaller and from nothing, once the page is back in front. The one
    /// moment of the screen that is earned, so it takes the longest of the durations. With motion
    /// reduced they only fade in. Whatever happens on the way, both end up fully there.
    /// </summary>
    private async Task ShowDayDoneAsync()
    {
        var parts = new List<VisualElement> { StreakCount };
        if (WeekDays.Children.OfType<VisualElement>()
                .FirstOrDefault(day => day.BindingContext is WorkoutWeekDay { IsToday: true, IsDone: true }) is { } today)
        {
            parts.Add(today);
        }

        try
        {
            foreach (var part in parts)
            {
                part.CancelAnimations();
                part.Opacity = 0;
                part.Scale = Motion.Scale(DoneScale);
            }

            // The page is still coming back from under the summary of the session.
            await Task.Delay(Motion.StandardMs);

            await Task.WhenAll(parts.SelectMany(part => new[]
            {
                part.FadeToAsync(1, Motion.OverlayMs, Motion.EaseOut),
                part.ScaleToAsync(1, Motion.OverlayMs, Motion.EaseOut)
            }));
        }
        finally
        {
            foreach (var part in parts)
            {
                part.Opacity = 1;
                part.Scale = 1;
            }
        }
    }

    /// <summary>
    /// The leaf just chosen fades in and rises a little, quickly: a switch made many times in a
    /// row. The view model says which leaf before the markup shows it, so it is never seen whole
    /// and then faded. With motion reduced it does not rise.
    /// </summary>
    private async Task ShowLeafAsync()
    {
        VisualElement leaf = _viewModel.Tab switch
        {
            WorkoutsTab.Programs => ProgramsLeaf,
            WorkoutsTab.Exercises => ExercisesLeaf,
            WorkoutsTab.Progressions => ProgressionsLeaf,
            _ => TodayLeaf
        };

        leaf.CancelAnimations();
        leaf.Opacity = 0;
        leaf.TranslationY = Motion.Offset(LeafRise);
        await Task.WhenAll(
            leaf.FadeToAsync(1, Motion.FastMs, Motion.EaseOut),
            leaf.TranslateToAsync(0, 0, Motion.FastMs, Motion.EaseOut));
    }

    /// <summary>
    /// The workouts looked through another way: the cards change all at once, and a quick fade
    /// from half there says that they did.
    /// </summary>
    private async Task ShowGridAsync()
    {
        ProgramsGrid.CancelAnimations();
        ProgramsGrid.Opacity = 0.4;
        ProgramsGrid.TranslationY = Motion.Offset(GridRise);
        await Task.WhenAll(
            ProgramsGrid.FadeToAsync(1, Motion.FastMs, Motion.EaseOut),
            ProgramsGrid.TranslateToAsync(0, 0, Motion.FastMs, Motion.EaseOut));
    }

    /// <summary>
    /// The library looked through another way: its categories change all at once, with the same
    /// quick fade from half there as the cards of the workouts.
    /// </summary>
    private async Task ShowLibraryAsync()
    {
        LibrarySections.CancelAnimations();
        LibrarySections.Opacity = 0.4;
        LibrarySections.TranslationY = Motion.Offset(GridRise);
        await Task.WhenAll(
            LibrarySections.FadeToAsync(1, Motion.FastMs, Motion.EaseOut),
            LibrarySections.TranslateToAsync(0, 0, Motion.FastMs, Motion.EaseOut));
    }

    // ---- The day's workout: the figure goes through it once -------------------------

    /// <summary>The leaf of the day is what the person is looking at: the page is in front, the leaf is the one shown, no sheet lies over it.</summary>
    private bool IsDayInFront => _shown && _viewModel.IsTodayTab && !_viewModel.IsPreviewOpen;

    /// <summary>The leaf of the day came into view or went out of it: its figure starts over, or stops.</summary>
    private void ShowDay()
    {
        if (!IsDayInFront)
        {
            StopTour();
            return;
        }

        StartTour();
        EnsureHero();
    }

    /// <summary>
    /// The figure goes through the exercises of the day's workout, each for a few seconds, from
    /// the first: what one is about to do, shown before it is said. Once through, and then it
    /// rests (see <see cref="RestAsync"/>): a figure that never stops is a thing to look away
    /// from. With motion reduced nothing goes anywhere: the picture of the first exercise stands.
    /// </summary>
    private void StartTour()
    {
        StopTour();
        if (!IsDayInFront || Motion.ReduceMotion) return;

        _viewModel.RestartTour();
        HeroFigureHost.CancelAnimations();
        HeroFigureHost.Opacity = 1;
        if (_hero is not null) _hero.IsPlaying = true;

        _tour = Dispatcher.CreateTimer();
        _tour.Interval = TimeSpan.FromMilliseconds(Motion.FigureTourStepMs);
        _tour.Tick += OnTourStep;
        _tour.Start();
    }

    private void StopTour()
    {
        DropTimer();
        if (_hero is not null) _hero.IsPlaying = false;
    }

    private void DropTimer()
    {
        if (_tour is null) return;

        _tour.Stop();
        _tour.Tick -= OnTourStep;
        _tour = null;
    }

    private void OnTourStep(object? sender, EventArgs e)
    {
        var more = _viewModel.AdvanceTour();
        _ = ShowTourCaptionAsync();
        if (!more) _ = RestAsync();
    }

    /// <summary>The name under the figure changed with the exercise: a quick fade from half there says so.</summary>
    private async Task ShowTourCaptionAsync()
    {
        HeroCaption.CancelAnimations();
        HeroCaption.Opacity = 0.4;
        await HeroCaption.FadeToAsync(1, Motion.FastMs, Motion.EaseOut);
    }

    /// <summary>
    /// The last exercise has been shown. The figure makes way for the picture of the first one,
    /// which lies under it: a figure stopped in the middle of whatever it was doing looks broken,
    /// and the picture is the moment of the exercise that was chosen to stand for it. The figure
    /// keeps moving until it is out of sight: its page cannot finish going from one exercise to
    /// another while it stands still.
    /// </summary>
    private async Task RestAsync()
    {
        DropTimer();
        await HeroFigureHost.FadeToAsync(0, Motion.StandardMs, Motion.EaseOut);

        // Started over meanwhile: the later word stands.
        if (_tour is null && _hero is not null) _hero.IsPlaying = false;
    }

    /// <summary>
    /// The figure of the day, made once the screen is up and its pictures are drawn, and only
    /// while it has a tour to go through: a web view with a 3D scene is not what the opening of
    /// the screen should wait for, nor a thing to load beside the one that draws the pictures. It
    /// shows whatever exercise the tour is at. It has no fallback of its own: where it cannot
    /// draw, the picture under it is what is seen.
    /// </summary>
    private void EnsureHero()
    {
        if (_hero is not null || _tour is null || _drawing || _viewModel.Figure is null) return;

        var hero = MakeFigure(WorkoutPictures.Surface);
        hero.SetBinding(ExerciseFigureView.ExerciseProperty, static (WorkoutsViewModel vm) => vm.TourExerciseId);
        hero.IsPlaying = true;

        HeroFigureHost.Content = hero;
        _hero = hero;
    }

    private void DropHero()
    {
        if (_hero is not { } hero) return;

        _hero = null;
        HeroFigureHost.Content = null;
        hero.Handler?.DisconnectHandler();
    }

    // ---- The sheet ------------------------------------------------------------------

    /// <summary>
    /// The scrim fades in and the sheet comes up from the bottom edge. With motion reduced the
    /// sheet does not travel and fades in where it stands. It comes as what it was opened for: the
    /// list of a session with the level, the offers and the way in, or one exercise of the library.
    /// </summary>
    private async Task ShowPreviewAsync()
    {
        var session = _viewModel.IsSessionPreview;
        LevelRow.IsVisible = session && _viewModel.IsLevelChoiceShown;
        WarmupOffer.IsVisible = session && _viewModel.IsWarmupOffered;
        StretchOffer.IsVisible = session && _viewModel.IsStretchOffered;
        BeginButton.IsVisible = session;
        PlaceKnob(animated: false);
        PlaceLevelThumb(animated: false);
        if (Height > 0) GiveRoom(Height);

        if (session) ShowList();
        else ShowExerciseAlone();

        PreviewScrim.Opacity = 0;
        PreviewSheet.Opacity = Motion.ReduceMotion ? 0 : 1;
        PreviewSheet.TranslationY = Motion.Offset(SheetTravel());
        PreviewOverlay.IsVisible = true;

        // From its beginning each time: where the list was left the last time is no place to start reading.
        _ = PreviewList.ScrollToAsync(0, 0, false);

        await Task.WhenAll(
            PreviewScrim.FadeToAsync(1, Motion.OverlayMs, Motion.EaseOut),
            PreviewSheet.FadeToAsync(1, Motion.OverlayMs, Motion.EaseOut),
            PreviewSheet.TranslateToAsync(0, 0, Motion.OverlayMs, Motion.Sheet));
    }

    /// <summary>The way it came, and quicker. Opened again before it is gone, it stays.</summary>
    private async Task HidePreviewAsync()
    {
        await Task.WhenAll(
            PreviewScrim.FadeToAsync(0, Motion.StandardMs, Motion.EaseOut),
            PreviewSheet.FadeToAsync(Motion.ReduceMotion ? 0 : 1, Motion.StandardMs, Motion.EaseOut),
            PreviewSheet.TranslateToAsync(0, Motion.Offset(SheetTravel()), Motion.StandardMs, Motion.EaseOut));

        if (_viewModel.IsPreviewOpen) return;

        PreviewOverlay.IsVisible = false;
        ShowList();
    }

    /// <summary>
    /// How far the sheet travels: its own height. The height it had the last time says nothing
    /// when it now comes as something else, so what it would take on this page is asked of it too.
    /// </summary>
    private double SheetTravel()
    {
        var asked = Width > 0 && Height > 0 ? PreviewSheet.Measure(Width, Height).Height : 0;
        return Math.Max(PreviewSheet.Height, asked);
    }

    /// <summary>
    /// The list gives way to the exercise a row was pressed for, or comes back: a quick fade
    /// between the two, a thing done many times in a row. The list lies over the exercise and
    /// takes the presses while it is there, so it is hidden once it has faded, and the exercise
    /// keeps the room the list had: the sheet does not change its height on the way. A sheet on
    /// its way out, or one that only ever shows an exercise, is left alone.
    /// </summary>
    private async Task ShowBodyAsync(bool exercise)
    {
        if (!_viewModel.IsPreviewOpen || !_viewModel.IsSessionPreview) return;

        if (exercise)
        {
            EnsureFigure();
            ExercisePanel.HeightRequest = Math.Max(Math.Min(ExerciseRoom, _room), PreviewList.Height);
        }
        else
        {
            PreviewList.IsVisible = true;
        }

        await Task.WhenAll(
            PreviewList.FadeToAsync(exercise ? 0 : 1, Motion.FastMs, Motion.EaseOut),
            ExercisePanel.FadeToAsync(exercise ? 1 : 0, Motion.FastMs, Motion.EaseOut));

        // Pressed again meanwhile: the later press has the last word.
        if (exercise && _viewModel.IsExerciseShown && _viewModel.IsPreviewOpen) PreviewList.IsVisible = false;
    }

    /// <summary>The sheet of a session as it opens: the list, with no fade.</summary>
    private void ShowList()
    {
        PreviewList.CancelAnimations();
        ExercisePanel.CancelAnimations();
        PreviewList.IsVisible = true;
        PreviewList.Opacity = 1;
        ExercisePanel.Opacity = 0;

        // A height, not a least height: the figure is a web view, and a web view asked how tall
        // it wants to be answers with the height it last had. Left to ask, a figure once shown
        // beside a long list kept the sheet that tall for a workout of two exercises.
        ExercisePanel.HeightRequest = Math.Min(ExerciseRoom, _room);
    }

    /// <summary>The sheet of one exercise of the library as it opens: the figure, and no list under or over it.</summary>
    private void ShowExerciseAlone()
    {
        PreviewList.CancelAnimations();
        ExercisePanel.CancelAnimations();
        EnsureFigure();
        PreviewList.IsVisible = false;
        PreviewList.Opacity = 0;
        ExercisePanel.HeightRequest = _viewerRoom;
        ExercisePanel.Opacity = 1;
    }

    /// <summary>
    /// The answer to the offer of a warm-up changes the list: its moves come first, or go. Another
    /// level changes it too, where an easier or a harder form of an exercise takes its place. The
    /// list is made anew at that moment, and fades in from its beginning, where the change is.
    /// </summary>
    private async Task ShowListAnewAsync()
    {
        PreviewList.CancelAnimations();
        PreviewList.Opacity = 0;
        _ = PreviewList.ScrollToAsync(0, 0, false);
        await PreviewList.FadeToAsync(1, Motion.FastMs, Motion.EaseOut);
    }

    /// <summary>
    /// The knobs of the two switches, where the answers put them. A knob slides when the person
    /// has just pressed a row; it is simply there otherwise, and with motion reduced. The knob of
    /// the row that was not pressed is already where it is sent, so it does not move.
    /// </summary>
    private void PlaceKnob(bool animated)
    {
        PlaceKnob(WarmupKnob, _viewModel.IsWarmupOn, animated);
        PlaceKnob(StretchKnob, _viewModel.IsStretchOn, animated);
    }

    private static void PlaceKnob(View knob, bool on, bool animated)
    {
        var x = on ? KnobTravel : 0;
        knob.CancelAnimations();
        if (!animated || Motion.ReduceMotion || knob.TranslationX == x)
        {
            knob.TranslationX = x;
            return;
        }

        _ = knob.TranslateToAsync(x, 0, Motion.FastMs, Motion.EaseOut);
    }

    /// <summary>
    /// The thumb of the levels: as wide as a third of its track, under the name of the level in
    /// hand. It slides when the person has just pressed a name; it is simply there otherwise, and
    /// with motion reduced.
    /// </summary>
    private void PlaceLevelThumb(bool animated)
    {
        var levels = _viewModel.Levels;
        if (LevelRow.Width <= 0 || levels.Count == 0) return;

        var index = 0;
        while (index < levels.Count && !levels[index].IsSelected) index++;
        if (index == levels.Count) index = 0;

        var cell = (LevelRow.Width - 2 * LevelThumbInset) / levels.Count;
        var x = index * cell;
        LevelThumb.WidthRequest = cell;
        LevelThumb.CancelAnimations();
        if (!animated || Motion.ReduceMotion || LevelThumb.TranslationX == x)
        {
            LevelThumb.TranslationX = x;
            return;
        }

        _ = LevelThumb.TranslateToAsync(x, 0, Motion.FastMs, Motion.EaseOut);
    }

    // ---- The figures ------------------------------------------------------------------

    /// <summary>
    /// The pictures of the exercises that have none yet: asked of a figure made for this alone,
    /// which draws the person's own figure in the person's own colours, and handed to the view
    /// model to be kept. That figure stands where nobody sees it and is gone when it is done; with
    /// every picture already kept it is not even made. A few pictures at a time, each lot shown as
    /// it comes: a first visit fills the tiles row by row.
    /// </summary>
    private async Task DrawMissingPicturesAsync()
    {
        if (_drawing || _viewModel.Figure is null || _viewModel.MissingPictures.Count == 0) return;

        _drawing = true;
        var painter = MakeFigure(WorkoutPictures.Surface);
        painter.IsPlaying = false;
        PainterHost.Content = painter;
        try
        {
            await DrawAsync(
                () => _viewModel.MissingPictures, PicturesAtOnce,
                lot => painter.ShootAsync(lot, WorkoutPictures.Pixels(), WorkoutPictures.Background()),
                _viewModel.KeepPicturesAsync);
        }
        finally
        {
            PainterHost.Content = null;
            painter.Handler?.DisconnectHandler();
            _drawing = false;
        }
    }

    /// <summary>
    /// The films the watch shows between the countdowns of an exercise (spec 22, D12): the same
    /// figure in the same colours going through each movement once, on black and at the watch's
    /// size. They go to the watch as one pack. Nothing is drawn for a watch that is not there.
    /// <para>
    /// Drawn by a figure of their own, after the figure of the day has had its time to load, and
    /// only while this screen is in front: a session that begins meanwhile has the phone to
    /// itself, and the films go on from where they stopped the next time the screen is open.
    /// </para>
    /// </summary>
    private async Task DrawWatchFilmsAsync()
    {
        if (_filming || _viewModel.Figure is null) return;

        if (_viewModel.MissingWatchPoses.Count == 0)
        {
            // Nothing to draw. Films drawn on an earlier visit may still be owed to the watch.
            await _viewModel.SendWatchPosesAsync();
            return;
        }

        _filming = true;
        ExerciseFigureView? painter = null;
        try
        {
            await Task.Delay(FilmsWait);
            if (!_shown) return;

            painter = MakeFigure(WorkoutPictures.Surface);
            painter.IsPlaying = false;
            FilmHost.Content = painter;
            var filmed = painter;
            await DrawAsync(
                () => _viewModel.MissingWatchPoses, FilmsAtOnce,
                lot => filmed.FilmAsync(lot, WatchPoses.Pixels, Color.FromArgb(WatchPoses.Background)),
                _viewModel.KeepWatchPosesAsync,
                goOn: () => _shown);

            // Broken off by the person leaving: a pack of half the films is not worth the watch's
            // while. The next visit draws the rest and sends them all.
            if (_shown) await _viewModel.SendWatchPosesAsync();
        }
        finally
        {
            if (painter is not null)
            {
                FilmHost.Content = null;
                painter.Handler?.DisconnectHandler();
            }

            _filming = false;
        }
    }

    /// <summary>
    /// Asks a figure for what is missing, a few pictures at a time, and has each lot kept as it
    /// comes. With <paramref name="goOn"/>, stops between two lots once it says no.
    /// </summary>
    private async Task DrawAsync(
        Func<IReadOnlyList<string>> missing, int atOnce,
        Func<IReadOnlyList<string>, Task<IReadOnlyDictionary<string, byte[]>>> draw,
        Func<IReadOnlyDictionary<string, byte[]>, Task> keep,
        Func<bool>? goOn = null)
    {
        var asked = new HashSet<string>(StringComparer.Ordinal);
        while (goOn is null || goOn())
        {
            var lot = new List<string>();
            foreach (var id in missing())
            {
                if (lot.Count == atOnce) break;
                if (asked.Add(id)) lot.Add(id);
            }

            if (lot.Count == 0) break;

            var look = Look();
            var pictures = await draw(lot);

            // A figure changed meanwhile (the person came back from the settings): what was
            // drawn is of the old one. Everything is asked again, of the new.
            if (look != Look())
            {
                asked.Clear();
                continue;
            }

            // The page cannot draw, or is too slow for this phone: the rest would fare no better.
            if (pictures.Count == 0) break;

            await keep(pictures);
        }
    }

    /// <summary>What the figure looks like right now, to tell whether it changed while a lot of pictures was being drawn.</summary>
    private (ExerciseFigure?, string?, string?, string?, string?) Look() =>
        (_viewModel.Figure, _viewModel.SkinColor, _viewModel.HairColor, _viewModel.ShirtColor, _viewModel.ShortsColor);

    /// <summary>
    /// The figure of the sheet, made the first time it is needed: a web view with a 3D scene is
    /// not what a person who only came to look at the streak should pay for.
    /// </summary>
    private ExerciseFigureView EnsureFigure()
    {
        if (_figure is not null) return _figure;

        var unavailable = new Label
        {
            Text = AppResources.WorkoutPreviewFigureUnavailable,
            FontSize = 12,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            HorizontalTextAlignment = TextAlignment.Center
        };
        unavailable.SetDynamicResource(Label.TextColorProperty, "Theme_Ocean_Dust");

        var figure = MakeFigure(SheetSurface);
        figure.Fallback = unavailable;
        figure.SetBinding(ExerciseFigureView.ExerciseProperty, static (WorkoutsViewModel vm) => vm.ShownExerciseId);
        figure.SetBinding(ExerciseFigureView.IsPlayingProperty, static (WorkoutsViewModel vm) => vm.IsExerciseShown);

        FigureHost.Content = figure;
        _figure = figure;
        return figure;
    }

    /// <summary>A figure of the person's choosing in the person's colours, standing on <paramref name="surface"/>.</summary>
    private static ExerciseFigureView MakeFigure(string surface)
    {
        var color = new HexColorConverter();
        var figure = new ExerciseFigureView();
        figure.SetDynamicResource(ExerciseFigureView.SurfaceColorProperty, surface);
        figure.SetBinding(ExerciseFigureView.FigureProperty, static (WorkoutsViewModel vm) => vm.Figure);
        figure.SetBinding(ExerciseFigureView.SkinColorProperty, static (WorkoutsViewModel vm) => vm.SkinColor, converter: color);
        figure.SetBinding(ExerciseFigureView.HairColorProperty, static (WorkoutsViewModel vm) => vm.HairColor, converter: color);
        figure.SetBinding(ExerciseFigureView.ShirtColorProperty, static (WorkoutsViewModel vm) => vm.ShirtColor, converter: color);
        figure.SetBinding(ExerciseFigureView.ShortsColorProperty, static (WorkoutsViewModel vm) => vm.ShortsColor, converter: color);
        return figure;
    }

    private void OnPreviewCloseTapped(object? sender, TappedEventArgs e) => _viewModel.ClosePreviewCommand.Execute(null);

    private async void OnCloseTapped(object? sender, TappedEventArgs e)
    {
        if (Shell.Current != null)
        {
            await Shell.Current.GoToAsync("..");
        }
    }
}
