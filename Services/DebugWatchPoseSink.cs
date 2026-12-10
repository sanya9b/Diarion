#if DEBUG
using System;
using System.IO;
using Diarion.Services.Workouts;

namespace Diarion.Services;

/// <summary>
/// A made-up Apple Watch for a sandbox run (<see cref="DebugSandbox.FakesWatch"/>): it says it is
/// paired and holds nothing, so the workouts screen draws what a real watch would be sent, and it
/// "takes" the pack by copying it into the sandbox folder as <c>watch-poses.bin</c>. That file is
/// the only way to look at the films without a phone and a watch. Debug builds only.
/// </summary>
internal sealed class DebugWatchPoseSink : IWatchPoseSink
{
    public const string FileName = "watch-poses.bin";

    public bool IsWatchThere => true;

    public string? PackOnWatch => null;

    public bool Send(string file, string pack)
    {
        if (DebugSandbox.DataDirectory is not { } folder) return false;

        try
        {
            File.Copy(file, Path.Combine(folder, FileName), overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
#endif
