using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Diarion.Diagnostics;
using Diarion.Services.Store;

namespace Diarion.Services.Workouts;

/// <summary>
/// Where the sessions done on the Apple Watch enter the diary (spec 22, D12, R15). The watch keeps
/// each record until the phone has it and may deliver one twice, or deliver it again with the final
/// measurements; the record carries the id the watch gave the session, so there is one row for it
/// whatever arrives.
/// </summary>
public sealed class WatchSessionInbox
{
    private readonly IWorkoutService _workouts;
    private readonly ICrashReporter? _crashReporter;

    // Two words about one session are taken in the order they came.
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    public WatchSessionInbox(IWorkoutService workouts, ICrashReporter? crashReporter = null)
    {
        _workouts = workouts;
        _crashReporter = crashReporter;
    }

    /// <summary>
    /// Takes one message of the watch. True when the diary now holds the session; false for a text
    /// that is no such message, and while the diary is read-only. Never throws: nobody stands on
    /// the other side to hear it.
    /// </summary>
    public async Task<bool> AcceptAsync(string? json)
    {
        if (WatchSessionMessage.Read(json) is not { } record) return false;

        await _oneAtATime.WaitAsync();
        try
        {
            var kept = (await _workouts.GetSessionsAsync(record.Date, record.Date))
                .FirstOrDefault(session => session.Id == record.Id);
            // What the phone added to the record since the first delivery stays.
            if (kept is not null) record.Rating = kept.Rating;

            await _workouts.SaveSessionAsync(record);
            return true;
        }
        catch (ReadOnlyAccessException)
        {
            // The subscription has lapsed: the diary takes no new records, from the wrist either.
            return false;
        }
        catch (Exception ex)
        {
            _crashReporter?.Record("WatchSessionInbox.Accept (survived)", ex);
            return false;
        }
        finally
        {
            _oneAtATime.Release();
        }
    }
}
