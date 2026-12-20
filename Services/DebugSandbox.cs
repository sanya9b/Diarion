using System;
using System.IO;

namespace Diarion.Services;

/// <summary>
/// A throwaway home for the app's data, for looking at screens the owner's real diary can never show:
/// onboarding, empty states, the first fortnight. <c>DIARION_SANDBOX_DIR=D:\some\folder</c> points the
/// database and cache there, so the real database is not opened at all, and the debug mock diary is
/// not seeded. <c>DIARION_SANDBOX_ONBOARDING=1</c> on top shows onboarding again without touching the
/// real preference. Debug builds only; in Release both read as "off". Same family as
/// <c>DebugStoreOverrides</c> (compiled out of Release, hence no cref), and described in <c>.claude/skills/run-diarion/SKILL.md</c>.
/// </summary>
internal static class DebugSandbox
{
    public const string DirectoryVariable = "DIARION_SANDBOX_DIR";

    /// <summary>The sandbox folder, created on first read; null when the app runs on its real data.</summary>
    public static string? DataDirectory
    {
        get
        {
#if DEBUG
            var dir = Environment.GetEnvironmentVariable(DirectoryVariable);
            if (string.IsNullOrWhiteSpace(dir))
                return null;
            Directory.CreateDirectory(dir);
            return dir;
#else
            return null;
#endif
        }
    }

    public static string? CacheDirectory
    {
        get
        {
            var data = DataDirectory;
            if (data is null)
                return null;
            var cache = Path.Combine(data, "cache");
            Directory.CreateDirectory(cache);
            return cache;
        }
    }

    /// <summary>
    /// <c>DIARION_SANDBOX_THEME=Light|Dark|Pink</c> forces the theme for a sandbox run, so both themes can
    /// be looked at without the toggle writing the owner's real preference. Null when not sandboxed.
    /// </summary>
    public static string? ForcedTheme
    {
        get
        {
#if DEBUG
            if (DataDirectory is null)
                return null;
            var theme = Environment.GetEnvironmentVariable("DIARION_SANDBOX_THEME");
            return string.IsNullOrWhiteSpace(theme) ? null : theme;
#else
            return null;
#endif
        }
    }

    /// <summary>
    /// <c>DIARION_SANDBOX_LANGUAGE=en|uk</c> shows a sandbox run in that language, so the other
    /// language can be looked at without writing the owner's real preference. Null when not
    /// sandboxed. The language row in Settings still writes the real preference: do not press it
    /// in such a run.
    /// </summary>
    public static string? ForcedLanguage
    {
        get
        {
#if DEBUG
            if (DataDirectory is null)
                return null;
            var language = Environment.GetEnvironmentVariable("DIARION_SANDBOX_LANGUAGE");
            return string.IsNullOrWhiteSpace(language) ? null : language;
#else
            return null;
#endif
        }
    }

    /// <summary>
    /// <c>DIARION_SANDBOX_HEALTH=1</c> gives a sandbox run a made-up Apple Health
    /// (<c>DebugHealthMetricsSource</c>), so the card in Profile and what it feeds can be looked at
    /// where there is no Health. The switches of such a run are kept in memory, not in preferences.
    /// The same run takes the workouts done in it (<c>DebugWorkoutHealthStore</c>), so that the offer
    /// after a session and the third switch can be looked at; <c>DIARION_SANDBOX_HEALTH_WRITE=denied</c>
    /// makes its "sheet" say no.
    /// </summary>
    public static bool FakesHealth =>
#if DEBUG
        DataDirectory is not null && Environment.GetEnvironmentVariable("DIARION_SANDBOX_HEALTH") == "1";
#else
        false;
#endif

    /// <summary>
    /// <c>DIARION_SANDBOX_WATCH=1</c> gives a sandbox run a made-up Apple Watch
    /// (<c>DebugWatchPoseSink</c>): the workouts screen then draws the films a watch would be
    /// sent, and the pack lands in the sandbox folder as <c>watch-poses.bin</c>, to be looked at.
    /// </summary>
    public static bool FakesWatch =>
#if DEBUG
        DataDirectory is not null && Environment.GetEnvironmentVariable("DIARION_SANDBOX_WATCH") == "1";
#else
        false;
#endif

    /// <summary>
    /// <c>DIARION_SANDBOX_LOADS=1</c> gives a sandbox run three weeks of made-up weights of the
    /// exercises with dumbbells (<c>DebugWorkoutLoads</c>), so that the card of the weight can be
    /// looked at with its line. Written once, and only into a sandbox diary that has none.
    /// </summary>
    public static bool FakesLoads =>
#if DEBUG
        DataDirectory is not null && Environment.GetEnvironmentVariable("DIARION_SANDBOX_LOADS") == "1";
#else
        false;
#endif

    public static bool ShowsOnboarding =>
#if DEBUG
        DataDirectory is not null && Environment.GetEnvironmentVariable("DIARION_SANDBOX_ONBOARDING") == "1";
#else
        false;
#endif

    /// <summary>
    /// <c>DIARION_SANDBOX_WHATSNEW=1</c> shows a sandbox run the card with the news of the release
    /// (<c>DebugPendingWhatsNew</c>), as someone who has just updated sees it once. Nothing is
    /// written to the preferences: the next such run shows it again.
    /// </summary>
    public static bool ShowsWhatsNew =>
#if DEBUG
        DataDirectory is not null && Environment.GetEnvironmentVariable("DIARION_SANDBOX_WHATSNEW") == "1";
#else
        false;
#endif
}

#if DEBUG
/// <summary>The news of the release waits to be told until it is told, for the life of one sandbox run.</summary>
internal sealed class DebugPendingWhatsNew : Diarion.Services.WhatsNew.IWhatsNewService
{
    public bool IsPending { get; private set; } = true;

    public void MarkSeen() => IsPending = false;
}
#endif
