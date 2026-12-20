using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;

namespace Diarion.Services;

public interface IDiaryHabitSyncService
{
    /// <summary>
    /// Gives the day the habits it is shown with. True when that changed a tick the day already carried:
    /// the goal of a counted habit was edited after the day was counted (spec 24, step C), so the entry
    /// now differs from the stored one in something the person recorded, and whoever owns the day saves
    /// it. Everything else the sync does (names, order, rows of new habits) is not a reason to save.
    /// </summary>
    Task<bool> SyncHabitsForEntryAsync(DiaryEntry entry);
}

public class DiaryHabitSyncService : IDiaryHabitSyncService
{
    private readonly IHabitService _habitService;

    public DiaryHabitSyncService(IHabitService habitService)
    {
        _habitService = habitService;
    }

    public async Task<bool> SyncHabitsForEntryAsync(DiaryEntry entry)
    {
        var activeDefs = await _habitService.GetActiveHabitsForDateAsync(entry.Date);
        var validIds = new HashSet<Guid>(activeDefs.Select(d => d.Id));

        var filteredHabits = entry.HabitsList.Where(h => validIds.Contains(h.HabitId)).ToList();

        // A day that is over keeps what was recorded in the form it was recorded: a tick stays a tick
        // and an amount stays beside the goal it was counted against, whatever the habit became later.
        // Today, the days ahead and a past day with nothing recorded take the habit as it is now.
        var dayIsOver = entry.Date.Date < DateTime.Today;
        var recounted = false;

        var existingIds = new HashSet<Guid>(filteredHabits.Select(h => h.HabitId));
        foreach (var def in activeDefs)
        {
            if (!existingIds.Contains(def.Id))
            {
                filteredHabits.Add(new HabitItem { HabitId = def.Id, Name = def.Name, Measure = HabitCounting.Usable(def.Measure) });
            }
            else
            {
                var h = filteredHabits.First(x => x.HabitId == def.Id);
                if (h.Name != def.Name) h.Name = def.Name;
                if (!(dayIsOver && HabitCounting.HasRecord(h)))
                {
                    recounted |= HabitCounting.Adopt(h, def.Measure);
                }
            }
        }

        entry.HabitsList = filteredHabits.OrderBy(h => 
        {
            var def = activeDefs.FirstOrDefault(d => d.Id == h.HabitId);
            return def?.Order ?? int.MaxValue;
        }).ThenBy(h => 
        {
            var def = activeDefs.FirstOrDefault(d => d.Id == h.HabitId);
            return def?.CreatedAt ?? DateTime.MaxValue;
        }).ToList();

        return recounted;
    }
}
