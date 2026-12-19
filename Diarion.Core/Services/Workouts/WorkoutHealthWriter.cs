using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Diarion.Diagnostics;
using Diarion.Models.Workouts;

namespace Diarion.Services.Workouts;

/// <summary>What the person said about writing the phone's workouts to Health (spec 22, R16).</summary>
public enum WorkoutHealthConsent
{
    /// <summary>Nobody has asked yet: the screen after a session does.</summary>
    NotAsked,
    Allowed,
    Declined
}

/// <summary>
/// The person's word about it, on this device (as spec 23, D3 has it for sleep and steps): the
/// device remembers, not the database, so a diary restored on another phone asks again.
/// </summary>
public interface IWorkoutHealthConsentStore
{
    WorkoutHealthConsent Consent { get; set; }
}

/// <summary>For tests, and for a sandbox run with a made-up Health.</summary>
public sealed class InMemoryWorkoutHealthConsentStore : IWorkoutHealthConsentStore
{
    public WorkoutHealthConsent Consent { get; set; }
}

/// <summary>Where writing the phone's workouts to Health stands, as the screens show it.</summary>
public enum WorkoutHealthStatus
{
    /// <summary>No Health on this device: nothing about it is shown anywhere.</summary>
    Unavailable,

    /// <summary>Never answered: the screen after a session offers it, the switch is off.</summary>
    Offered,

    /// <summary>The person said no, or switched it off.</summary>
    Off,

    /// <summary>On, and the system lets the app write.</summary>
    On,

    /// <summary>On, but the system's own permission says no: the screens say where to change that.</summary>
    Refused
}

/// <summary>What Health was given for a session.</summary>
/// <param name="SessionId">The id of the session's record.</param>
/// <param name="ActiveKilocalories">The estimate that went with it; null when it went without one.</param>
/// <param name="ByWatch">True when the phone wrote nothing: the watch measured the session and writes it itself.</param>
public sealed record WorkoutHealthEntry(Guid SessionId, double? ActiveKilocalories, bool ByWatch = false);

/// <summary>
/// Puts the sessions done on this phone into Apple Health (spec 22, R16; the owner's word,
/// 2026-12-19: a workout started on the phone reaches Health by itself, with a watch or without).
/// A session done on the watch is the watch's to write, never this one's.
/// </summary>
public interface IWorkoutHealthWriter
{
    WorkoutHealthStatus Status { get; }

    /// <summary>
    /// The person's yes: the system's sheet, and then the session that was waiting for the answer,
    /// if one was. False when the system could not be asked; what was answered is in
    /// <see cref="Status"/> afterwards.
    /// </summary>
    Task<bool> EnableAsync(CancellationToken cancellationToken = default);

    /// <summary>The person's no. Nothing is taken out of Health: what is there is theirs.</summary>
    void Disable();

    /// <summary>
    /// Takes a session that has just ended on this phone. True when Health holds it now. While
    /// nobody has answered yet the session waits here, in memory, for <see cref="EnableAsync"/>.
    /// Never throws: the end of a workout is no place for an error about Health.
    /// </summary>
    Task<bool> WriteAsync(WorkoutSessionRecord record, IReadOnlyList<WorkoutPause>? pauses = null);

    /// <summary>
    /// The watch measured this session of the phone's and writes it to Health itself, with what it
    /// measured (spec 22, R17): the phone writes nothing, one session has one writer. Should the
    /// watch say later that it did not write, <see cref="WriteAsync"/> still does.
    /// </summary>
    void LeaveToWatch(WorkoutSessionRecord record);

    /// <summary>What Health was given for this session during this run of the app; null when nothing.</summary>
    WorkoutHealthEntry? EntryOf(Guid sessionId);

    /// <summary>
    /// Waits for the writing that is on its way, if one is, and says whether Health holds the
    /// session: Health may take longer than the screen that ended the workout waits for it.
    /// </summary>
    Task<bool> WrittenAsync(Guid sessionId);

    /// <summary>The status changed, or a session was written.</summary>
    event EventHandler? Changed;
}

/// <inheritdoc />
public sealed class WorkoutHealthWriter : IWorkoutHealthWriter
{
    private readonly IWorkoutHealthStore _store;
    private readonly IWorkoutHealthConsentStore _consent;
    private readonly IProfileService _profiles;
    private readonly ICrashReporter? _crashReporter;

    // One at a time: the session that ended and the yes that follows it may come close together.
    private readonly SemaphoreSlim _gate = new(1, 1);

    // Read by a screen while a writing may be finishing on another thread.
    private readonly ConcurrentDictionary<Guid, WorkoutHealthEntry> _written = new();

    /// <summary>The session that ended while nobody had answered yet. The latest one only.</summary>
    private HealthWorkout? _waiting;

    public WorkoutHealthWriter(
        IWorkoutHealthStore store,
        IWorkoutHealthConsentStore consent,
        IProfileService profiles,
        ICrashReporter? crashReporter = null)
    {
        _store = store;
        _consent = consent;
        _profiles = profiles;
        _crashReporter = crashReporter;
    }

    public event EventHandler? Changed;

    public WorkoutHealthStatus Status
    {
        get
        {
            if (!_store.IsAvailable) return WorkoutHealthStatus.Unavailable;

            return _consent.Consent switch
            {
                WorkoutHealthConsent.Declined => WorkoutHealthStatus.Off,
                WorkoutHealthConsent.Allowed => _store.WriteAccess switch
                {
                    HealthWriteAccess.Allowed => WorkoutHealthStatus.On,
                    HealthWriteAccess.Denied => WorkoutHealthStatus.Refused,
                    // A yes carried over to a phone whose system has not been asked: asked again.
                    _ => WorkoutHealthStatus.Offered
                },
                _ => WorkoutHealthStatus.Offered
            };
        }
    }

    public async Task<bool> EnableAsync(CancellationToken cancellationToken = default)
    {
        if (!_store.IsAvailable) return false;

        bool asked;
        try
        {
            asked = await _store.RequestWriteAccessAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _crashReporter?.Record("WorkoutHealthWriter.Enable (survived)", ex);
            asked = false;
        }

        if (!asked) return false;

        _consent.Consent = WorkoutHealthConsent.Allowed;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_waiting is { } waiting && Status == WorkoutHealthStatus.On)
            {
                await SaveAsync(waiting);
            }

            // Written, or refused on the system's sheet: either way it waits for nothing any more.
            _waiting = null;
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void Disable()
    {
        _consent.Consent = WorkoutHealthConsent.Declined;
        _waiting = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task<bool> WriteAsync(WorkoutSessionRecord record, IReadOnlyList<WorkoutPause>? pauses = null)
    {
        ArgumentNullException.ThrowIfNull(record);

        // The watch writes its own sessions, with what it measured. And a session in which no
        // exercise was done to its end is noise among the person's real workouts: the watch's rule.
        if (record.Source != WorkoutSource.Phone || record.ExercisesDone <= 0) return false;

        var status = Status;
        if (status is not (WorkoutHealthStatus.On or WorkoutHealthStatus.Offered)) return false;

        await _gate.WaitAsync();
        try
        {
            // Written by this phone already. One left to the watch is written after all when the
            // watch says it did not: that is the only reason to come here with it again.
            if (_written.TryGetValue(record.Id, out var earlier) && !earlier.ByWatch) return true;

            var workout = await WorkoutOfAsync(record, pauses);
            if (status == WorkoutHealthStatus.Offered)
            {
                _waiting = workout;
                return false;
            }

            var saved = await SaveAsync(workout);
            if (saved) Changed?.Invoke(this, EventArgs.Empty);
            return saved;
        }
        catch (Exception ex)
        {
            _crashReporter?.Record("WorkoutHealthWriter.Write (survived)", ex);
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void LeaveToWatch(WorkoutSessionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        // The watch keeps what this phone would keep: a session in which no exercise was done to
        // its end reaches Health from neither, and there is nothing to say about it.
        if (record.ExercisesDone <= 0) return;

        // Nothing waits for an answer about a session somebody else writes.
        if (_waiting?.Id == record.Id) _waiting = null;
        _written[record.Id] = new WorkoutHealthEntry(record.Id, null, ByWatch: true);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public WorkoutHealthEntry? EntryOf(Guid sessionId) => _written.TryGetValue(sessionId, out var entry) ? entry : null;

    public async Task<bool> WrittenAsync(Guid sessionId)
    {
        await _gate.WaitAsync();
        try
        {
            return _written.TryGetValue(sessionId, out var entry) && !entry.ByWatch;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<HealthWorkout> WorkoutOfAsync(WorkoutSessionRecord record, IReadOnlyList<WorkoutPause>? pauses)
    {
        var profile = await _profiles.GetUserProfileAsync();
        return new HealthWorkout
        {
            Id = record.Id,
            StartedAt = Moment(record.StartedAt),
            EndedAt = Moment(record.EndedAt),
            Pauses = pauses ?? [],
            ActiveKilocalories = WorkoutEnergy.Estimate(profile.Weight, record.Level, record.ActiveSeconds)
        };
    }

    private async Task<bool> SaveAsync(HealthWorkout workout)
    {
        try
        {
            if (!await _store.SaveAsync(workout)) return false;
        }
        catch (Exception ex)
        {
            _crashReporter?.Record("WorkoutHealthWriter.Save (survived)", ex);
            return false;
        }

        _written[workout.Id] = new WorkoutHealthEntry(workout.Id, workout.ActiveKilocalories);
        return true;
    }

    /// <summary>The record keeps its instants in universal time, and the database hands them back in local time.</summary>
    private static DateTimeOffset Moment(DateTime instant) => instant.Kind switch
    {
        DateTimeKind.Local => new DateTimeOffset(instant),
        _ => new DateTimeOffset(DateTime.SpecifyKind(instant, DateTimeKind.Utc))
    };
}
