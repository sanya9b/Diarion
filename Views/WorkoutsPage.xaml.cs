using System.ComponentModel;
using Diarion.Controls;
using Diarion.Converters;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Resources.Styles;
using Diarion.ViewModels.Workouts;

namespace Diarion.Views;

/// <summary>
/// The workouts module's own screen (spec 22, R11). The page's own part is what the view model
/// cannot know: how the three leaves and the cards come and go, the sheet (how it rises, how tall
/// its list may be, the fade between the list and the exercise a row was pressed for), and the two
/// figures - the one of the sheet, which shows an exercise, and one nobody sees, which draws the
/// small pictures every list and card of the module shows.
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

    /// <summary>The least room the exercise on show asks for: its figure, its name and the way back.</summary>
    private const double ExerciseRoom = 320;

    /// <summary>The room an exercise of the library is shown in, where there is no list to keep the height of.</summary>
    private const double ViewerRoom = 400;

    /// <summary>What the sheet of one exercise needs besides it, and a strip of the page above.</summary>
    private const double ViewerChrome = 220;

    /// <summary>How far the knob of a switch goes: the track without the knob and the padding.</summary>
    private const double KnobTravel = 18;

    /// <summary>How far a leaf rises as it comes, and the card of a workout as it changes: a hint of movement, done many times.</summary>
    private const double LeafRise = 8;
    private const double CardRise = 6;

    /// <summary>The scale the blocks of the first leaf come from, the first time the screen is seen.</summary>
    private const double EntranceScale = 0.97;

    /// <summary>The gap between two blocks coming in, within the 30-80 ms the motion rules give a stagger.</summary>
    private const int EntranceStepMs = 40;

    /// <summary>How many pictures are asked of the figure at once: each request has ten seconds, and a large picture takes its time on a slow phone.</summary>
    private const int PicturesAtOnce = 6;

    /// <summary>The width of a workout's card, the gap to the next and the margin of the page, as the markup has them.</summary>
    private const double ProgramCard = 148;
    private const double ProgramGap = 12;
    private const double PageMargin = 24;

    /// <summary>The gap between the two tiles of a row of the library.</summary>
    private const double TileGap = 12;

    /// <summary>What the figure on show stands on: the sheet.</summary>
    private const string SheetSurface = "Theme_Snow_Black";

    private readonly WorkoutsViewModel _viewModel;
    private ExerciseFigureView? _figure;
    private bool _entered;
    private bool _drawing;
    private double _room;
    private double _viewerRoom;

    public WorkoutsPage(WorkoutsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
        _viewModel.PropertyChanged += OnViewModelChanged;

        // The blocks of the first leaf come in once what they say has been read (see EnterAsync).
        foreach (var block in EntranceBlocks())
        {
            block.Opacity = 0;
        }
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        // Back from a session: the sheet made way for it while this page was already covered.
        if (!_viewModel.IsPreviewOpen)
        {
            PreviewOverlay.IsVisible = false;
            ShowList();
        }

        // Before the load: which pictures are kept depends on what they are drawn on and how large.
        _viewModel.PictureStyle = WorkoutPictures.Style();

        // Every time: a session that has just ended, or a workout just built, changes what is shown.
        await Diarion.Services.PageLoadGuard.RunAsync(this, () => _viewModel.LoadAsync());

        PlaceKnob(animated: false);

        // Once the row of cards is laid out anew: a workout just built is the last of them.
        Dispatcher.Dispatch(RevealProgram);
        if (!_entered)
        {
            _entered = true;
            await EnterAsync();
        }

        _ = DrawMissingPicturesAsync();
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
    /// the button comes first. Asked again each time the sheet opens: the plan's line is there for
    /// one workout and not for the next.
    /// </summary>
    private void GiveRoom(double height)
    {
        var offers = (_viewModel.IsWarmupOffered ? 1 : 0) + (_viewModel.IsStretchOffered ? 1 : 0);
        var chrome = SheetChrome + (offers > 0 ? WarmupRoom + (offers - 1) * OfferRow : 0)
            + (_viewModel.HasPlanNote ? PlanNoteRoom : 0);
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
                break;

            case nameof(WorkoutsViewModel.WorkoutName):
                if (_entered) _ = ShowCardAsync();
                break;

            case nameof(WorkoutsViewModel.IsWarmupOn):
            case nameof(WorkoutsViewModel.IsStretchOn):
                var open = _viewModel.IsPreviewOpen && _viewModel.IsSessionPreview;
                PlaceKnob(animated: open);
                if (open) _ = ShowListAnewAsync();
                break;

            case nameof(WorkoutsViewModel.IsPreviewOpen):
                _ = _viewModel.IsPreviewOpen ? ShowPreviewAsync() : HidePreviewAsync();
                break;

            case nameof(WorkoutsViewModel.IsExerciseShown):
                _ = ShowBodyAsync(_viewModel.IsExerciseShown);
                break;
        }
    }

    // ---- The page: its leaves and its cards ---------------------------------------

    private VisualElement[] EntranceBlocks() => [HeroCard, PlanCard, ProgramsBlock, WorkoutCard];

    /// <summary>
    /// The first time the screen is seen its blocks come in one after another, from a little
    /// smaller and from nothing: a screen opened a few times a week, so it may. Never again while
    /// the page lives: coming back from a session finds everything where it was. Whatever happens
    /// on the way, the blocks end up fully there.
    /// </summary>
    private async Task EnterAsync()
    {
        var blocks = EntranceBlocks();
        try
        {
            var steps = new List<Task>();
            for (var i = 0; i < blocks.Length; i++)
            {
                blocks[i].Scale = Motion.Scale(EntranceScale);
                steps.Add(EnterAsync(blocks[i], i * EntranceStepMs));
            }

            await Task.WhenAll(steps);
        }
        finally
        {
            foreach (var block in blocks)
            {
                block.Opacity = 1;
                block.Scale = 1;
            }
        }
    }

    private static async Task EnterAsync(VisualElement block, int delayMs)
    {
        if (delayMs > 0) await Task.Delay(delayMs);

        await Task.WhenAll(
            block.FadeToAsync(1, Motion.StandardMs, Motion.EaseOut),
            block.ScaleToAsync(1, Motion.StandardMs, Motion.EaseOut));
    }

    /// <summary>
    /// The card of the workout in hand, in view: the row of cards runs off the edge of the page,
    /// and the one a person chose the last time, or has just built, may stand beyond it.
    /// </summary>
    private void RevealProgram()
    {
        var index = 0;
        while (index < _viewModel.Programs.Count && !_viewModel.Programs[index].IsSelected) index++;
        if (index == _viewModel.Programs.Count || ProgramsScroll.Width <= 0) return;

        var x = PageMargin + index * (ProgramCard + ProgramGap) - (ProgramsScroll.Width - ProgramCard) / 2;
        _ = ProgramsScroll.ScrollToAsync(Math.Max(0, x), 0, false);
    }

    /// <summary>
    /// The plan's start takes in hand a workout the row may not be showing. The row is brought to
    /// it under the sheet, so that a sheet closed again leaves the card in hand in view. A card
    /// that is in view stays where the person pressed it.
    /// </summary>
    private void RevealProgramIfHidden()
    {
        var index = 0;
        while (index < _viewModel.Programs.Count && !_viewModel.Programs[index].IsSelected) index++;
        if (index == _viewModel.Programs.Count || ProgramsScroll.Width <= 0) return;

        var left = PageMargin + index * (ProgramCard + ProgramGap);
        var shown = left >= ProgramsScroll.ScrollX
            && left + ProgramCard <= ProgramsScroll.ScrollX + ProgramsScroll.Width;
        if (!shown) RevealProgram();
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
            WorkoutsTab.Exercises => ExercisesLeaf,
            WorkoutsTab.History => HistoryLeaf,
            _ => ProgramsLeaf
        };

        leaf.CancelAnimations();
        leaf.Opacity = 0;
        leaf.TranslationY = Motion.Offset(LeafRise);
        await Task.WhenAll(
            leaf.FadeToAsync(1, Motion.FastMs, Motion.EaseOut),
            leaf.TranslateToAsync(0, 0, Motion.FastMs, Motion.EaseOut));
    }

    /// <summary>
    /// Another workout in hand: what the card says changes all at once, and a quick fade from half
    /// there says that it did. Not on the first load, when nothing was there to change from.
    /// </summary>
    private async Task ShowCardAsync()
    {
        WorkoutCardBody.CancelAnimations();
        WorkoutCardBody.Opacity = 0.4;
        WorkoutCardBody.TranslationY = Motion.Offset(CardRise);
        await Task.WhenAll(
            WorkoutCardBody.FadeToAsync(1, Motion.FastMs, Motion.EaseOut),
            WorkoutCardBody.TranslateToAsync(0, 0, Motion.FastMs, Motion.EaseOut));
    }

    // ---- The sheet ------------------------------------------------------------------

    /// <summary>
    /// The scrim fades in and the sheet comes up from the bottom edge. With motion reduced the
    /// sheet does not travel and fades in where it stands. It comes as what it was opened for: the
    /// list of a session with the offer of a warm-up and the way in, or one exercise of the library.
    /// </summary>
    private async Task ShowPreviewAsync()
    {
        var session = _viewModel.IsSessionPreview;
        WarmupOffer.IsVisible = session && _viewModel.IsWarmupOffered;
        StretchOffer.IsVisible = session && _viewModel.IsStretchOffered;
        BeginButton.IsVisible = session;
        PlaceKnob(animated: false);
        if (Height > 0) GiveRoom(Height);
        if (session) RevealProgramIfHidden();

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
    /// The answer to the offer of a warm-up changes the list: its moves come first, or go. The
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
            var asked = new HashSet<string>(StringComparer.Ordinal);
            while (true)
            {
                var lot = new List<string>();
                foreach (var id in _viewModel.MissingPictures)
                {
                    if (lot.Count == PicturesAtOnce) break;
                    if (asked.Add(id)) lot.Add(id);
                }

                if (lot.Count == 0) break;

                var look = Look();
                var pictures = await painter.ShootAsync(lot, WorkoutPictures.Pixels(), WorkoutPictures.Background());

                // A figure changed meanwhile (the person came back from the settings): what was
                // drawn is of the old one. Everything is asked again, of the new.
                if (look != Look())
                {
                    asked.Clear();
                    continue;
                }

                // The page cannot draw, or is too slow for this phone: the rest would fare no better.
                if (pictures.Count == 0) break;

                await _viewModel.KeepPicturesAsync(pictures);
            }
        }
        finally
        {
            PainterHost.Content = null;
            painter.Handler?.DisconnectHandler();
            _drawing = false;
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
