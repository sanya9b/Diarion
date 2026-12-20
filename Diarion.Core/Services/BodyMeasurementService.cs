using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Services.Database;
using Diarion.Services.Store;
using LiteDB;

namespace Diarion.Services;

/// <summary>Body measurements with their history (spec 24, step D).</summary>
public interface IBodyMeasurementService
{
    /// <summary>Every measurement, the latest day first.</summary>
    Task<IReadOnlyList<BodyMeasurement>> GetAllAsync();

    /// <summary>The measurement of one day, or null.</summary>
    Task<BodyMeasurement?> GetForDayAsync(DateTime day);

    /// <summary>
    /// Keeps the measurement of its day, in place of whatever that day had. One with nothing in it
    /// removes the day's row instead: a row that says nothing is not kept.
    /// </summary>
    Task SaveAsync(BodyMeasurement measurement);

    Task DeleteAsync(DateTime day);
}

public class BodyMeasurementService : IBodyMeasurementService
{
    private readonly IDatabaseContext _dbContext;
    private readonly IProfileService _profiles;
    private readonly IAccessGuard _accessGuard;

    public BodyMeasurementService(IDatabaseContext dbContext, IProfileService profiles, IAccessGuard? accessGuard = null)
    {
        _dbContext = dbContext;
        _profiles = profiles;
        _accessGuard = accessGuard ?? AccessGuard.Unrestricted;
    }

    private ILiteCollection<BodyMeasurement> Measurements =>
        _dbContext.GetCollection<BodyMeasurement>(DatabaseConstants.BodyMeasurementsCollection);

    public Task<IReadOnlyList<BodyMeasurement>> GetAllAsync()
        => Task.Run<IReadOnlyList<BodyMeasurement>>(() => Measurements.FindAll().OrderByDescending(m => m.Id).ToList());

    public Task<BodyMeasurement?> GetForDayAsync(DateTime day)
        => Task.Run(() => (BodyMeasurement?)Measurements.FindById(BodyMeasurement.KeyOf(day)));

    public async Task SaveAsync(BodyMeasurement measurement)
    {
        _accessGuard.EnsureWritable();
        ArgumentNullException.ThrowIfNull(measurement);

        await Task.Run(() =>
        {
            if (measurement.IsEmpty) Measurements.Delete(measurement.Id);
            else Measurements.Upsert(measurement);
        });
        await KeepTheProfileWeightAsync();
    }

    public async Task DeleteAsync(DateTime day)
    {
        _accessGuard.EnsureWritable();

        await Task.Run(() => Measurements.Delete(BodyMeasurement.KeyOf(day)));
        await KeepTheProfileWeightAsync();
    }

    /// <summary>
    /// The weight in the profile follows the latest measured one (the owner's choice, 2026-12-20), so
    /// it is typed in one place: the calorie estimate of the workouts reads the profile. One way only:
    /// a weight typed in the profile makes no measurement. With no measured weight left, the profile
    /// keeps what it has — a deleted measurement does not erase a weight the person may have typed there.
    /// </summary>
    private async Task KeepTheProfileWeightAsync()
    {
        var latest = await Task.Run(() => BodyMeasurementRules.LatestWeight(Measurements.FindAll()));
        if (latest is not { } weight) return;

        var profile = await _profiles.GetUserProfileAsync();
        if (profile.Weight == weight) return;

        profile.Weight = weight;
        await _profiles.SaveUserProfileAsync(profile);
    }
}
