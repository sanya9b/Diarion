using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Diarion.Models.Workouts;
using Diarion.Resources.Styles;
using Diarion.Services.Workouts;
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
/// Nothing here touches the network. The page's content policy allows its own files only.
/// </para>
/// <para>
/// The calls go to the page as one raw message, a JSON list of <c>[name, arguments…]</c>, and never
/// as script to evaluate. On iOS and Windows a HybridWebView runs evaluated script through
/// <c>eval()</c>, which that content policy forbids: on an iPhone every call vanished without a
/// trace, the page never heard which figure to show, and the fallback came up (build 31).
/// </para>
/// <para>
/// The same page draws the small pictures a list of exercises shows (<see cref="ShootAsync"/>):
/// stills of the figure and the colours this control holds, so a picture is always of the figure
/// the person chose and nothing of the kind is shipped ready-made.
/// </para>
/// </summary>
public sealed partial class ExerciseFigureView : ContentView
{
    /// <summary>How long the page gets to draw its first frame before the fallback takes its place.</summary>
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(3);

    /// <summary>How long the page gets to draw the pictures of a list before the list goes without them.</summary>
    private static readonly TimeSpan PicturesTimeout = TimeSpan.FromSeconds(10);

    private readonly HybridWebView _web;
    // the fallback, when there is one, lies under the web view, so a page that is merely late can
    // still take its place: taking the web view out of the tree would throw the page away
    private readonly Grid _layers = new();
    private IDispatcherTimer? _loadTimer;
    private bool _listening;
    private bool _broken;
    private PictureRequest? _pictures;

    public static readonly BindableProperty ExerciseProperty = BindableProperty.Create(
        nameof(Exercise), typeof(string), typeof(ExerciseFigureView), null,
        propertyChanged: (b, _, _) => ((ExerciseFigureView)b).Push(v => v.ExerciseCall()));

    public static readonly BindableProperty FigureProperty = BindableProperty.Create(
        nameof(Figure), typeof(ExerciseFigure?), typeof(ExerciseFigureView), null,
        propertyChanged: (b, _, _) => ((ExerciseFigureView)b).Push(v => v.FigureCall()));

    public static readonly BindableProperty IsMirroredProperty = BindableProperty.Create(
        nameof(IsMirrored), typeof(bool), typeof(ExerciseFigureView), false,
        propertyChanged: (b, _, _) => ((ExerciseFigureView)b).Push(v => v.MirroredCall()));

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

    /// <summary>
    /// True shows the exercise's other side: the same movement with left and right swapped. The
    /// model holds one side of an exercise done one side at a time, and the session says when the
    /// second one begins.
    /// </summary>
    public bool IsMirrored
    {
        get => (bool)GetValue(IsMirroredProperty);
        set => SetValue(IsMirroredProperty, value);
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

    /// <summary>
    /// Why the figure is not on screen, in the page's own words ("webgl …", "model …") or "no first
    /// frame in 3 s". For a developer looking at a phone that has no console; null while all is well.
    /// </summary>
    public string? Failure { get; private set; }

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
            if (Status == ExerciseFigureStatus.Loading)
            {
                Fail(_listening
                    ? $"no first frame in {LoadTimeout.TotalSeconds:0} s"
                    : $"the page did not start in {LoadTimeout.TotalSeconds:0} s");
            }
        };
        _loadTimer.Start();
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        _loadTimer?.Stop();
        FinishPictures();
    }

    /// <summary>
    /// Small square pictures of exercises, for a list: each one a still of the figure this control
    /// shows, in its colours, at the moment that tells the exercise apart, on
    /// <paramref name="background"/>. The answer is PNG by exercise. An exercise the figure has no
    /// movement for is not in it, and neither is anything when the page cannot draw or takes too
    /// long: a list without pictures is still a list.
    /// <para>
    /// May be asked before the page has loaded; the request waits for it. One request at a time: a
    /// second one ends the first with what it has so far.
    /// </para>
    /// </summary>
    public Task<IReadOnlyDictionary<string, byte[]>> ShootAsync(IEnumerable<string> exercises, int pixels, Color background) =>
        AskAsync(exercises, pixels, background, film: false);

    /// <summary>
    /// Films of exercises, for the watch (spec 22, D12): each movement gone through once by the
    /// figure this control shows, in its colours, its frames side by side in one picture of
    /// <paramref name="pixels"/> a frame. The answer is a film by exercise, as
    /// <see cref="WatchFilm"/> writes one. What is left out of the answer, and when, is as for
    /// <see cref="ShootAsync"/>.
    /// </summary>
    public Task<IReadOnlyDictionary<string, byte[]>> FilmAsync(IEnumerable<string> exercises, int pixels, Color background) =>
        AskAsync(exercises, pixels, background, film: true);

    private Task<IReadOnlyDictionary<string, byte[]>> AskAsync(IEnumerable<string> exercises, int pixels, Color background, bool film)
    {
        FinishPictures();

        var names = exercises.Where(id => Identifier().IsMatch(id)).Distinct().ToList();
        if (names.Count == 0 || _broken || Status == ExerciseFigureStatus.Failed)
        {
            return Task.FromResult<IReadOnlyDictionary<string, byte[]>>(new Dictionary<string, byte[]>());
        }

        var request = new PictureRequest(string.Join(',', names), pixels, Hex(background), film);
        _pictures = request;
        Send([PicturesCall(request)]);
        Dispatcher.DispatchDelayed(PicturesTimeout, () =>
        {
            if (ReferenceEquals(_pictures, request)) FinishPictures();
        });
        return request.Done.Task;
    }

    /// <summary>"picture:{exercise}:{base64 PNG}", as the page writes it.</summary>
    private void TakePicture(string message)
    {
        if (_pictures is not { } request) return;

        var name = message.IndexOf(':') + 1;
        var data = message.IndexOf(':', name);
        if (data < 0) return;

        try
        {
            var picture = Convert.FromBase64String(message[(data + 1)..]);
            if (picture.Length > 0) request.Taken[message[name..data]] = picture;
        }
        catch (FormatException)
        {
            // Not a picture: the exercise goes without one.
        }
    }

    /// <summary>"film:{exercise}:{frames}:{milliseconds}:{poster}:{base64 JPEG}", as the page writes it.</summary>
    private void TakeFilm(string message)
    {
        if (_pictures is not { Film: true } request) return;

        var parts = message.Split(':', 6);
        if (parts.Length != 6
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var frames)
            || !int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out var milliseconds)
            || !int.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out var poster))
        {
            return;
        }

        try
        {
            if (WatchFilm.Wrap(frames, milliseconds, poster, Convert.FromBase64String(parts[5])) is { } film)
            {
                request.Taken[parts[1]] = film;
            }
        }
        catch (FormatException)
        {
            // Not a picture: the exercise goes without a film.
        }
    }

    private void FinishPictures()
    {
        if (_pictures is not { } request) return;

        _pictures = null;
        request.Done.TrySetResult(request.Taken);
    }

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
                Failure = null;
                SetValue(StatusPropertyKey, ExerciseFigureStatus.Ready);
                // One entrance per screen, so it may animate; a fade is what reduce motion keeps.
                _ = RevealAsync();
            }
            else if (message.StartsWith("film:", StringComparison.Ordinal))
            {
                TakeFilm(message);
            }
            else if (message.StartsWith("picture:", StringComparison.Ordinal))
            {
                TakePicture(message);
            }
            else if (message == "pictures")
            {
                FinishPictures();
            }
            else if (message.StartsWith("failed", StringComparison.Ordinal))
            {
                _broken = true;
                _listening = false;
                Fail(message["failed".Length..].TrimStart(':').Trim());
                FinishPictures();
            }
        });
    }

    private async Task RevealAsync()
    {
        await _web.FadeToAsync(1, Motion.StandardMs, Motion.EaseOut);
        if (Fallback is { } fallback && Status == ExerciseFigureStatus.Ready) fallback.IsVisible = false;
    }

    private void Fail(string why)
    {
        _loadTimer?.Stop();
        Failure = why;
        SetValue(StatusPropertyKey, ExerciseFigureStatus.Failed);
        if (Fallback is { } fallback) fallback.IsVisible = true;
    }

    /// <summary>
    /// The whole state as one message, so it arrives in order. The colours go last: the page draws
    /// its first frame when it hears them, and by then it must know what to draw.
    /// </summary>
    private void PushAll()
    {
        var calls = new List<JsonArray> { Call("setReduceMotion", Motion.ReduceMotion), ReadoutCall(), PlayingCall() };
        if (FigureCall() is { } figure) calls.Add(figure);
        if (ExerciseCall() is { } exercise) calls.Add(exercise);
        calls.Add(MirroredCall());
        calls.Add(ColorsCall());
        // pictures asked for before the page was there: they are drawn from the state just sent
        if (_pictures is { } request) calls.Add(PicturesCall(request));
        Send(calls);
    }

    private void Push(Func<ExerciseFigureView, JsonArray?> call)
    {
        if (call(this) is { } one) Send([one]);
    }

    private JsonArray? ExerciseCall() =>
        Exercise is { } id && Identifier().IsMatch(id) ? Call("setExercise", id) : null;

    private JsonArray? FigureCall() =>
        Figure is { } figure ? Call("setFigure", AssetId(figure)) : null;

    /// <summary>The model of a figure is the file <c>figure-{id}.glb</c> beside the page.</summary>
    private static string AssetId(ExerciseFigure figure) => figure == ExerciseFigure.Male ? "a" : "b";

    private JsonArray MirroredCall() => Call("setMirrored", IsMirrored);

    private JsonArray PlayingCall() => Call("setPlaying", IsPlaying);

    private JsonArray ReadoutCall() => Call("setDebug", ShowReadout);

    private JsonArray ColorsCall() => Call(
        "setColors", Hex(SurfaceColor), Hex(SkinColor), Hex(HairColor), Hex(ShirtColor), Hex(ShortsColor), Hex(AccentColor));

    private static JsonArray PicturesCall(PictureRequest request) => request.Film
        ? Call("film", request.Names, request.Pixels, request.Background)
        : Call("shoot", request.Names, request.Pixels, request.Background);

    // #RRGGBB, or empty: the page's word for "the figure's own colour".
    private static string Hex(Color? color) => color?.ToArgbHex() ?? string.Empty;

    /// <summary>One call as the page reads it: its name in <c>window.figure</c>, then the arguments.</summary>
    private static JsonArray Call(string name, params JsonNode?[] arguments)
    {
        var call = new JsonArray(name);
        foreach (var argument in arguments) call.Add(argument);
        return call;
    }

    private void Send(IEnumerable<JsonArray> calls)
    {
        if (!_listening) return;

        var message = new JsonArray();
        // typed as JsonNode on purpose: for a JsonArray the generic Add<T> would win the overload
        foreach (JsonNode call in calls) message.Add(call);

        try
        {
            _web.SendRawMessage(message.ToJsonString());
        }
        catch (Exception)
        {
            // The page went away mid-call (navigation, the app going to the background). The next
            // "ready" pushes the whole state again, so there is nothing to recover here.
        }
    }

    /// <summary>Exercise ids as the catalogue writes them; anything else never reaches the page.</summary>
    [GeneratedRegex("^[a-z0-9_-]{1,40}$")]
    private static partial Regex Identifier();

    /// <summary>Pictures being asked of the page: what was asked, what has come, and who waits.</summary>
    private sealed class PictureRequest(string names, int pixels, string background, bool film)
    {
        /// <summary>True when films are asked for and not still pictures.</summary>
        public bool Film { get; } = film;

        public string Names { get; } = names;

        public int Pixels { get; } = pixels;

        public string Background { get; } = background;

        public Dictionary<string, byte[]> Taken { get; } = new(StringComparer.Ordinal);

        public TaskCompletionSource<IReadOnlyDictionary<string, byte[]>> Done { get; } = new();
    }
}

public enum ExerciseFigureStatus
{
    Loading,
    Ready,
    Failed
}
