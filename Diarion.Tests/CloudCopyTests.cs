using System;
using System.IO;
using System.Linq;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Services.Database;
using FluentAssertions;
using LiteDB;
using Xunit;
using static Diarion.Tests.WorkoutSessionDoubles;

namespace Diarion.Tests;

/// <summary>
/// The copy that goes to iCloud holds nothing Apple Health gave (spec 23, D2 and D14): no measured
/// sleep or steps, no heart rate or calories on a workout. A copy the person makes carries it all.
/// </summary>
public class CloudCopyTests : IDisposable
{
    private const string Key = "unit-test-device-key";
    private static readonly DateTime Day = new(2026, 12, 9);
    private readonly string _dir;

    public CloudCopyTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "diarion_cloudcopy_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best-effort */ }
    }

    private sealed class FixedKey : IEncryptionKeyProvider
    {
        public string GetOrCreateKey() => Key;
    }

    private string NewPath() => Path.Combine(_dir, $"db_{Guid.NewGuid():N}.db");

    /// <summary>A diary with an entry, a workout a watch measured, and two days from Health.</summary>
    private DatabaseContext NewDiary()
    {
        var db = new DatabaseContext(NewPath(), keyProvider: new FixedKey());

        db.GetCollection<DiaryEntry>(DatabaseConstants.EntriesCollection)
            .Insert(new DiaryEntry { Id = Guid.NewGuid(), Date = Day, Content = "запис" });

        var workout = Done(Day);
        workout.AverageHeartRate = 128;
        workout.ActiveCalories = 61.5;
        db.GetCollection<WorkoutSessionRecord>(DatabaseConstants.WorkoutSessionsCollection).Insert(workout);

        db.GetCollection<HealthDay>(DatabaseConstants.HealthDaysCollection).InsertBulk(new[]
        {
            new HealthDay { Id = 20261208, SleepHours = 7.5, Steps = 8200 },
            new HealthDay { Id = 20261209, SleepHours = 6.25 },
        });

        return db;
    }

    private static LiteDatabase Open(string path, string password) =>
        new(new ConnectionString { Filename = path, Password = password });

    [Fact]
    public void TheCopyForICloud_HoldsNothingAppleHealthGave_AndEverythingElse()
    {
        using var db = NewDiary();
        var copy = NewPath();

        db.ExportForCloudTo(copy, Key);

        using var exported = Open(copy, Key);
        exported.GetCollectionNames().Should().NotContain(DatabaseConstants.HealthDaysCollection);
        exported.GetCollection<HealthDay>(DatabaseConstants.HealthDaysCollection).Count().Should().Be(0);

        var workout = exported.GetCollection<WorkoutSessionRecord>(DatabaseConstants.WorkoutSessionsCollection)
            .FindAll().Should().ContainSingle().Subject;
        workout.AverageHeartRate.Should().BeNull();
        workout.ActiveCalories.Should().BeNull();
        workout.Date.Should().Be(Day, "the workout itself is all there");
        workout.WorkoutId.Should().Be("classic-circuit");
        workout.ActiveSeconds.Should().Be(480);
        workout.Counts.Should().BeTrue();

        var raw = exported.GetCollection<BsonDocument>(DatabaseConstants.WorkoutSessionsCollection).FindAll().Single();
        raw.Keys.Should().NotContain(new[] { "AverageHeartRate", "ActiveCalories" });

        exported.GetCollection<DiaryEntry>(DatabaseConstants.EntriesCollection).FindAll()
            .Select(e => e.Content).Should().Equal("запис");
        exported.UserVersion.Should().Be(MigrationRunner.CurrentVersion);
    }

    [Fact]
    public void MakingThatCopy_TakesNothingOutOfTheDiaryItself()
    {
        using var db = NewDiary();

        db.ExportForCloudTo(NewPath(), Key);

        db.GetCollection<HealthDay>(DatabaseConstants.HealthDaysCollection).Count().Should().Be(2);
        var workout = db.GetCollection<WorkoutSessionRecord>(DatabaseConstants.WorkoutSessionsCollection).FindAll().Single();
        workout.AverageHeartRate.Should().Be(128);
        workout.ActiveCalories.Should().Be(61.5);
    }

    [Fact]
    public void ACopyThePersonMakes_CarriesAllOfIt()
    {
        using var db = NewDiary();
        var copy = NewPath();

        db.ExportTo(copy, "backup-key");

        using var exported = Open(copy, "backup-key");
        var days = exported.GetCollection<HealthDay>(DatabaseConstants.HealthDaysCollection).FindAll().OrderBy(d => d.Id).ToList();
        days.Select(d => d.Date).Should().Equal(new DateTime(2026, 12, 8), new DateTime(2026, 12, 9));
        days[0].SleepHours.Should().Be(7.5);
        days[0].Steps.Should().Be(8200);
        days[1].Steps.Should().BeNull();

        var workout = exported.GetCollection<WorkoutSessionRecord>(DatabaseConstants.WorkoutSessionsCollection).FindAll().Single();
        workout.AverageHeartRate.Should().Be(128);
        workout.ActiveCalories.Should().Be(61.5);
    }

    [Fact]
    public void ARestoreFromTheCloudCopy_OpensAsADiary()
    {
        var copy = NewPath();
        using (var db = NewDiary())
        {
            db.ExportForCloudTo(copy, Key);
        }

        using var restored = new DatabaseContext(copy, keyProvider: new FixedKey());

        restored.MigrationFailure.Should().BeNull();
        restored.GetCollection<DiaryEntry>(DatabaseConstants.EntriesCollection).Count().Should().Be(1);
        restored.GetCollection<WorkoutSessionRecord>(DatabaseConstants.WorkoutSessionsCollection).FindAll()
            .Should().ContainSingle().Which.AverageHeartRate.Should().BeNull();
        restored.GetCollection<HealthDay>(DatabaseConstants.HealthDaysCollection).FindAll().Should().BeEmpty();
    }

    [Fact]
    public void TheRules_NameFieldsThatDocumentsReallyHave()
    {
        // A rule that names a field under another spelling would leave the field in the copy and
        // nothing would say so: the names here are checked against what the mapper writes.
        using var db = NewDiary();

        foreach (var (collection, fields) in CloudCopyRules.LeftOutFields)
        {
            var written = db.GetCollection<BsonDocument>(collection).FindAll().Single();
            written.Keys.Should().Contain(fields, $"'{collection}' is written with these fields");
        }

        CloudCopyRules.LeftOutCollections.Should().Contain(DatabaseConstants.HealthDaysCollection);
        db.GetCollection<BsonDocument>(DatabaseConstants.HealthDaysCollection).Count().Should().Be(2);
    }
}
