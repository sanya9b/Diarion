using System;

namespace Diarion.Services;

/// <summary>
/// A repeating timer whose callback runs on the UI thread, so a ViewModel in Core can redraw a
/// running clock without knowing the platform and a test can tick it by hand.
/// </summary>
public interface IUiTimer
{
    /// <summary>Calls <paramref name="tick"/> every <paramref name="interval"/> until the returned handle is disposed.</summary>
    IDisposable Start(TimeSpan interval, Action tick);
}
