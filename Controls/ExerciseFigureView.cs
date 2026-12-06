using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Diarion.Models.Workouts;
using Diarion.Resources.Styles;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Graphics;

namespace Diarion.Controls;

/// <summary>
/// The figure that shows how an exercise is done (spec 22, D6 and R7): a three.js page from the app
/// package, <c>Resources/Raw/figure</c>, hosted in a <see cref="HybridWebView"/>.
/// <para>
/// The page is driven by state, not by calls: this control remembers which exercise, figure and
/// colours are wanted and pushes all of them once the page says it is ready, then again whenever one
/// changes. Setting a property before the page has loaded is therefore never lost.
/// </para>
/// <para>
/// The web view stays invisible until the page reports its first frame in the app's colours. A web
/// view paints white before its page has loaded, and on the dark theme that is a flash.
/// </para>
/// <para>
/// Nothing here touches the network. The page's content policy allows its own files only, and the
/// calls below are plain text built from identifiers this control has already checked.
/// </para>
/// </summary>
public sealed partial class ExerciseFigureView : ContentView
{
    /// <summary>How long the page gets to draw its first frame before the fallback takes its place.</summary>
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(3);

    private readonly HybridWebView _web;
    // the fallback, when there is one, lies under the web view, so a page that is merely late can
    // still take its place: taking the web view out of the tree would throw the page away
    private readonly Grid _layers = new();
    private IDispatcherTimer? _loadTimer;
    private bool _listening;
    private bool _broken;

    public static readonly BindableProperty ExerciseProperty = BindableProperty.Create(
        nameof(Exercise), typeof(string), typeof(ExerciseFigureView), null,
        propertyChanged: (b, _, _) => ((ExerciseFigureView)b).Push(v => v.ExerciseCall()));

    public static readonly BindableProperty FigureProperty = BindableProperty.Create(
        nameof(Figure), typeof(ExerciseFigure?), typeof(ExerciseFigureView), null,
        propertyChanged: (b, _, _) => ((ExerciseFigureView)b).Push(v => v.FigureCall()));

    public static readonly BindableProperty IsPlayingProperty = BindableProperty.Create(
        nameof(IsPlaying), typeof(bool), typeof(ExerciseFigureView), true,
        propertyChanged: (b, _, _) => ((ExerciseFigureView)b).Push(v => v.PlayingCall()));

    public static readonly BindableProperty SurfaceColorProperty = BindableProperty.Create(
        nameof(SurfaceColor), typeof(Color), typeof(ExerciseFigureView), Colors.White,
        propertyChanged: (b, _, _) => ((ExerciseFigureView)b).Push(v => v.ColorsCall()));

    public static readonly BindableProperty SkinColorProperty = BindableProperty.Create(
        nameof(SkinColor), typeof(Color), typeof(ExerciseFigureView), null,
        propertyChanged: (b, _, _) => ((ExerciseFigureView)b).Push(v => v.ColorsCall()));

    public static readonly BindableProperty HairColorProperty = BindableProperty.Create(
        nameof(HairColor), typeof(Color), typeof(ExerciseFigureView), null,
        propertyChanged: (b, _, _) => ((ExerciseFigureView)b).Push(v => v.ColorsCall()));

    public static readonly BindableProperty ShirtColorProperty = BindableProperty.Create(
        nameof(ShirtColor), typeof(Color), typeof(ExerciseFigureView), null,
        propertyChanged: (b, _, _) => ((ExerciseFigureView)b).Push(v => v.ColorsCall()));

    public static readonly BindableProperty ShortsColorProperty = BindableProperty.Create(
        nameof(ShortsColor), typeof(Color), typeof(ExerciseFigureView), null,
        propertyChanged: (b, _, _) => ((ExerciseFigureView)b).Push(v => v.ColorsCall()));

    public static readonly BindableProperty AccentColorProperty = BindableProperty.Create(
        nameof(AccentColor), typeof(Color), typeof(ExerciseFigureView), null,
        propertyChanged: (b, _, _) => ((ExerciseFigureView)b).Push(v => v.ColorsCall()));

    public static readonly BindableProperty ShowReadoutProperty = BindableProperty.Create(
        nameof(ShowReadout), typeof(bool), typeof(ExerciseFigureView), false,
        propertyChanged: (b, _, _) => ((ExerciseFigureView)b).Push(v => v.ReadoutCall()));

    public static readonly BindableProperty FallbackProperty = BindableProperty.Create(
        nameof(Fallback), typeof(View), typeof(ExerciseFigureView),
        propertyChanged: (b, old, now) => ((ExerciseFigureView)b).PlaceFallback((View?)old, (View?)now));

    private static readonly BindablePropertyKey StatusPropertyKey = BindableProperty.CreateReadOnly(
        nameof(Status), typeof(ExerciseFigureStatus), typeof(ExerciseFigureView), ExerciseFigureStatus.Loading);

    public static readonly BindableProperty StatusProperty = StatusPropertyKey.BindableProperty;

    /// <summary>The exercise to show: the clip name in the model, which is the exercise id in the catalogue.</summary>
    public string? Exercise
    {
        get => (string?)GetValue(ExerciseProperty);
        set => SetValue(ExerciseProperty, value);
    }

    /// <summary>
    /// Which figure shows it. The page loads nothing until this is set: which figure a person sees
    /// is theirs to choose (spec 22, D17), and a guess would be loaded only to be thrown away.
    /// </summary>
    public ExerciseFigure? Figure
    {
        get => (ExerciseFigure?)GetValue(FigureProperty);
        set => SetValue(FigureProperty, value);
    }

    /// <summary>False freezes the movement where it is (a paused session); the figure stays on screen.</summary>
    public bool IsPlaying
    {
        get => (bool)GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
    }

    /// <summary>The colour of whatever the figure stands on; the page paints its whole background with it.</summary>
    public Color SurfaceColor
    {
        get => (Color)GetValue(SurfaceColorProperty);
        set => SetValue(SurfaceColorProperty, value);
    }

    /// <summary>
    /// The figure's skin. Like every colour below, null leaves the colour the figure's model came
    /// with; the eyes are always the model's. None of them follows the theme: the figure looks the
    /// same on all of them, and only <see cref="SurfaceColor"/> is the theme's.
    /// </summary>
    public Color? SkinColor
    {
        get => (Color?)GetValue(SkinColorProperty);
        set => SetValue(SkinColorProperty, value);
    }

    /// <summary>The figure's hair and eyebrows.</summary>
    public Color? HairColor
    {
        get => (Color?)GetValue(HairColorProperty);
        set => SetValue(HairColorProperty, value);
    }

    /// <summary>The T-shirt.</summary>
    public Color? ShirtColor
    {
        get => (Color?)GetValue(ShirtColorProperty);
        set => SetValue(ShirtColorProperty, value);
    }

    /// <summary>The shorts.</summary>
    public Color? ShortsColor
    {
        get => (Color?)GetValue(ShortsColorProperty);
        set => SetValue(ShortsColorProperty, value);
    }

    /// <summary>The ribs of the T-shirt's collar and cuffs: the one accent on the figure.</summary>
    public Color? AccentColor
    {
        get => (Color?)GetValue(AccentColorProperty);
        set => SetValue(AccentColorProperty, value);
    }

    /// <summary>Shows the page's own frame-rate readout. For measuring, not for users.</summary>
    public bool ShowReadout
    {
        get => (bool)GetValue(ShowReadoutProperty);
        set => SetValue(ShowReadoutProperty, value);
    }

    /// <summary>
    /// What to show instead when the page cannot draw (no WebGL) or has not drawn in time. A page
    /// that was only slow replaces it again when its first frame arrives.
    /// </summary>
    public View? Fallback
    {
        get => (View?)GetValue(FallbackProperty);
        set => SetValue(FallbackProperty, value);
    }

    public ExerciseFigureStatus Status => (ExerciseFigureStatus)GetValue(StatusProperty);

    public ExerciseFigureView()
    {
        _web = new HybridWebView
        {
            HybridRoot = "figure",
            DefaultFile = "index.html",
            Opacity = 0
        };
        _web.RawMessageReceived += OnRawMessage;
        _layers.Children.Add(_web);
        Content = _layers;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void PlaceFallback(View? old, View? now)
    {
        if (old != null) _layers.Children.Remove(old);
        if (now == null) return;
        now.IsVisible = Status == ExerciseFigureStatus.Failed;
        _layers.Children.Insert(0, now);
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        if (Status != ExerciseFigureStatus.Loading) return;
        _loadTimer = Dispatcher.CreateTimer();
        _loadTimer.Interval = LoadTimeout;
        _loadTimer.IsRepeating = false;
        _loadTimer.Tick += (_, _) =>
        {
            if (Status == ExerciseFigureStatus.Loading) Fail();
        };
        _loadTimer.Start();
    }

    private void OnUnloaded(object? sender, EventArgs e) => _loadTimer?.Stop();

    /// <summary>
    /// What the page says: "ready" when it hears calls, "shown" when its first frame in the colours
    /// it was given is drawn, "failed:…" when it cannot draw at all.
    /// </summary>
    private void OnRawMessage(object? sender, HybridWebViewRawMessageReceivedEventArgs e)
    {
        var message = e.Message ?? string.Empty;
        Dispatcher.Dispatch(() =>
        {
            if (_broken) return;

            if (message == "ready")
            {
                _listening = true;
                PushAll();
            }
            else if (message == "shown")
            {
                _loadTimer?.Stop();
                SetValue(StatusPropertyKey, ExerciseFigureStatus.Ready);
                // One entrance per screen, so it may animate; a fade is what reduce motion keeps.
                _ = RevealAsync();
            }
            else if (message.StartsWith("failed", StringComparison.Ordinal))
            {
                _broken = true;
                _listening = false;
                Fail();
            }
        });
    }

    private async Task RevealAsync()
    {
        await _web.FadeToAsync(1, Motion.StandardMs, Motion.EaseOut);
        if (Fallback is { } fallback && Status == ExerciseFigureStatus.Ready) fallback.IsVisible = false;
    }

    private void Fail()
    {
        _loadTimer?.Stop();
        SetValue(StatusPropertyKey, ExerciseFigureStatus.Failed);
        if (Fallback is { } fallback) fallback.IsVisible = true;
    }

    /// <summary>
    /// The whole state as one script, so it arrives in order. The colours go last: the page draws
    /// its first frame when it hears them, and by then it must know what to draw.
    /// </summary>
    private void PushAll()
    {
        var calls = new List<string> { $"figure.setReduceMotion({Js(Motion.ReduceMotion)})", ReadoutCall(), PlayingCall() };
        if (FigureCall() is { } figure) calls.Add(figure);
        if (ExerciseCall() is { } exercise) calls.Add(exercise);
        calls.Add(ColorsCall());
        Run(string.Join(';', calls));
    }

    private void Push(Func<ExerciseFigureView, string?> call)
    {
        if (call(this) is { } script) Run(script);
    }

    private string? ExerciseCall() =>
        Exercise is { } id && Identifier().IsMatch(id) ? $"figure.setExercise('{id}')" : null;

    private string? FigureCall() =>
        Figure is { } figure ? $"figure.setFigure('{AssetId(figure)}')" : null;

    /// <summary>The model of a figure is the file <c>figure-{id}.glb</c> beside the page.</summary>
    private static string AssetId(ExerciseFigure figure) => figure == ExerciseFigure.Male ? "a" : "b";

    private string PlayingCall() => $"figure.setPlaying({Js(IsPlaying)})";

    private string ReadoutCall() => $"figure.setDebug({Js(ShowReadout)})";

    private string ColorsCall() =>
        $"figure.setColors('{Hex(SurfaceColor)}','{Hex(SkinColor)}','{Hex(HairColor)}','{Hex(ShirtColor)}','{Hex(ShortsColor)}','{Hex(AccentColor)}')";

    // ToArgbHex gives #RRGGBB: nothing in it can end the string it is put into. Empty is the
    // page's word for "the figure's own colour".
    private static string Hex(Color? color) => color?.ToArgbHex() ?? string.Empty;

    private void Run(string script)
    {
        if (!_listening) return;
        _ = RunAsync(script);
    }

    private async Task RunAsync(string script)
    {
        try
        {
            await _web.EvaluateJavaScriptAsync(script);
        }
        catch (Exception)
        {
            // The page went away mid-call (navigation, the app going to the background). The next
            // "ready" pushes the whole state again, so there is nothing to recover here.
        }
    }

    private static string Js(bool value) => value ? "true" : "false";

    /// <summary>Exercise ids as the catalogue writes them; anything else never reaches the page.</summary>
    [GeneratedRegex("^[a-z0-9_]{1,40}$")]
    private static partial Regex Identifier();
}

public enum ExerciseFigureStatus
{
    Loading,
    Ready,
    Failed
}
