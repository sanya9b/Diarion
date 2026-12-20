using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models.Workouts;
using Diarion.Services.Database;
using Diarion.Services.Store;
using LiteDB;

namespace Diarion.Services.Workouts;

/// <summary>
/// The weights of the workouts by sets (spec 22, R19): the collection <c>workout_loads</c>, a row
/// per session that had a weight. The row of a session that is deleted goes with the session
/// (<see cref="IWorkoutService.DeleteSessionAsync"/>).
/// </summary>
public interface IWorkoutLoadService
{
    /// <summary>Every row, oldest first.</summary>
    Task<List<WorkoutLoadRecord>> GetAllAsync();

    /// <summary>
    /// Writes the weights of a session, in place of what stood for it. A row without a set is not
    /// written, and takes away the one that stood.
    /// </summary>
    Task SaveAsync(WorkoutLoadRecord record);
}

public class WorkoutLoadService : IWorkoutLoadService
{
    private readonly IDatabaseContext _dbContext;
    private readonly IAccessGuard _accessGuard;

    public WorkoutLoadService(IDatabaseContext dbContext, IAccessGuard? accessGuard = null)
    {
        _dbContext = dbContext;
        _accessGuard = accessGuard ?? AccessGuard.Unrestricted;
    }

    private ILiteCollection<WorkoutLoadRecord> Loads =>
        _dbContext.GetCollection<WorkoutLoadRecord>(DatabaseConstants.WorkoutLoadsCollection);

    public Task<List<WorkoutLoadRecord>> GetAllAsync() => Task.Run(() => Loads
        .FindAll()
        .OrderBy(record => record.Date)
        .ThenBy(record => record.StartedAt)
        .ToList());

    public Task SaveAsync(WorkoutLoadRecord record)
    {
        _accessGuard.EnsureWritable();
        System.ArgumentNullException.ThrowIfNull(record);

        return Task.Run(() =>
        {
            if (record.Sets.Count == 0) Loads.Delete(record.Id);
            else Loads.Upsert(record);
        });
    }
}
