using System;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;

namespace Diarion.Services;

/// <summary>The UI thread's own timer behind <see cref="IUiTimer"/>: its ticks arrive where bindings may be touched.</summary>
public sealed class MauiUiTimer : IUiTimer
{
    public IDisposable Start(TimeSpan interval, Action tick)
    {
        ArgumentNullException.ThrowIfNull(tick);

        var dispatcher = Application.Current?.Dispatcher
            ?? Dispatcher.GetForCurrentThread()
            ?? throw new InvalidOperationException("A UI timer can only be started once the app has a UI thread.");

        var timer = dispatcher.CreateTimer();
        timer.Interval = interval;
        timer.IsRepeating = true;
        timer.Tick += (_, _) => tick();
        timer.Start();
        return new Handle(timer);
    }

    private sealed class Handle(IDispatcherTimer timer) : IDisposable
    {
        public void Dispose() => timer.Stop();
    }
}
