using System;
using System.Collections.Generic;
using Diarion.Models.Workouts;

namespace Diarion.Services.Database;

/// <summary>
/// What the recovery copy in iCloud is built without (spec 23, D2 and D14): everything Apple Health
/// gave. App Review 5.1.3(ii) does not let an app keep personal health information in iCloud, and
/// that copy is the one thing the app itself puts there. The copies a person makes themselves carry
/// the whole database.
/// <para>
/// A restore from such a copy therefore has no sleep and no steps from Health (they are read again
/// once the person switches them on) and no heart rate or calories on its workouts (those stay in
/// Health); the workouts themselves are all there.
/// </para>
/// </summary>
public static class CloudCopyRules
{
    /// <summary>Collections left out whole.</summary>
    public static IReadOnlySet<string> LeftOutCollections { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        DatabaseConstants.HealthDaysCollection,
    };

    /// <summary>Fields left out of the documents of a collection that is otherwise copied.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> LeftOutFields { get; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            [DatabaseConstants.WorkoutSessionsCollection] = new[]
            {
                nameof(WorkoutSessionRecord.AverageHeartRate),
                nameof(WorkoutSessionRecord.ActiveCalories),
            },
        };
}
