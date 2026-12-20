using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Services;
using Diarion.Services.Database;
using Diarion.Services.Photos;
using Diarion.Services.Store;
using FluentAssertions;
using LiteDB;
using Xunit;

namespace Diarion.Tests;

/// <summary>What is taken out of a picture before it is kept (spec 24, step E).</summary>
public class JpegMetadataTests
{
    private static bool Holds(byte[] bytes, string text) => bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0;

    [Fact]
    public void The_fixture_does_carry_what_a_phone_writes()
    {
        // Or the tests below would prove nothing.
        var dirty = PhotoFixtures.BaselineDirty;

        foreach (var trace in new[] { "Exif", "TestPhone", "GPSLatitude", "Photoshop", "City-Kyiv", "MPF", "secret comment", "ftypmp42" })
        {
            Holds(dirty, trace).Should().BeTrue(trace);
        }
    }

    [Fact]
    public void A_stripped_picture_is_the_same_picture_without_a_word_about_where_and_how_it_was_taken()
    {
        var clean = JpegMetadata.Strip(PhotoFixtures.BaselineDirty);

        clean.Should().NotBeNull();
        clean.Should().Equal(PhotoFixtures.BaselineClean, "every byte the picture is drawn from stays where it was");

        foreach (var trace in new[] { "TestPhone", "GPSLatitude", "xap", "Photoshop", "City-Kyiv", "MPF", "secret comment", "ftypmp42" })
        {
            Holds(clean!, trace).Should().BeFalse(trace);
        }
    }

    [Fact]
    public void Of_the_exif_block_only_the_way_up_is_kept()
    {
        // A phone held upright writes the picture lying on its side and a note to turn it; without
        // the note the photo would lie on its side in the diary.
        JpegMetadata.ReadOrientation(PhotoFixtures.BaselineDirty).Should().Be(6);

        var clean = JpegMetadata.Strip(PhotoFixtures.BaselineDirty)!;

        JpegMetadata.ReadOrientation(clean).Should().Be(6);
        JpegMetadata.LiesOnItsSide(6).Should().BeTrue();

        // The block that says so is 36 bytes and holds that one number: the clean picture is the
        // bare one plus it, the colour profile and Adobe's marker.
        var bare = PhotoFixtures.Bare;
        var withoutTurn = JpegMetadata.WithOrientation(PhotoFixtures.BaselineDirty, 1)!;
        Holds(withoutTurn, "Exif").Should().BeFalse();
        clean.Length.Should().Be(withoutTurn.Length + 36);
        withoutTurn.Length.Should().BeGreaterThan(bare.Length, "the colour blocks stay");
    }

    [Fact]
    public void A_picture_that_says_nothing_about_its_way_up_gets_nothing_added()
    {
        var bare = PhotoFixtures.Bare;

        JpegMetadata.ReadOrientation(bare).Should().Be(1);
        JpegMetadata.Strip(bare).Should().Equal(bare);
        Holds(JpegMetadata.Strip(bare)!, "Exif").Should().BeFalse();
        JpegMetadata.LiesOnItsSide(1).Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(8)]
    public void The_way_up_can_be_given_from_outside(int orientation)
    {
        // For a picture encoded anew by something that kept the pixels as they lay and dropped the note.
        var turned = JpegMetadata.WithOrientation(PhotoFixtures.Bare, orientation)!;

        JpegMetadata.ReadOrientation(turned).Should().Be(orientation);
        JpegMetadata.TryReadSize(turned, out var width, out var height).Should().BeTrue();
        (width, height).Should().Be((PhotoFixtures.Width, PhotoFixtures.Height), "the pixels are not touched");
        JpegMetadata.Strip(turned).Should().Equal(turned);

        // Given again, it replaces what was there and does not pile up.
        JpegMetadata.WithOrientation(turned, 3)!.Length.Should().Be(turned.Length);
        JpegMetadata.WithOrientation(turned, 1).Should().Equal(PhotoFixtures.Bare);
        JpegMetadata.WithOrientation(turned, 99).Should().Equal(PhotoFixtures.Bare, "a number that is no orientation is none");
    }

    [Fact]
    public void The_way_up_is_read_in_either_byte_order_and_a_broken_block_reads_as_upright()
    {
        var bare = PhotoFixtures.Bare;
        var afterJfif = 4 + ((bare[4] << 8) | bare[5]);

        byte[] WithExif(params byte[] tiff)
        {
            var payload = Encoding.ASCII.GetBytes("Exif\0\0").Concat(tiff).ToArray();
            var block = new byte[] { 0xFF, 0xE1, (byte)((payload.Length + 2) >> 8), (byte)(payload.Length + 2) }.Concat(payload);
            return bare[..afterJfif].Concat(block).Concat(bare[afterJfif..]).ToArray();
        }

        // Motorola byte order, as some cameras write.
        JpegMetadata.ReadOrientation(WithExif(
            (byte)'M', (byte)'M', 0x00, 0x2A, 0x00, 0x00, 0x00, 0x08,
            0x00, 0x01,
            0x01, 0x12, 0x00, 0x03, 0x00, 0x00, 0x00, 0x01, 0x00, 0x03, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00)).Should().Be(3);

        // A directory that points past the block, a count of entries that is a lie, a value that is no orientation.
        JpegMetadata.ReadOrientation(WithExif((byte)'I', (byte)'I', 0x2A, 0x00, 0xFF, 0xFF, 0x00, 0x00)).Should().Be(1);
        JpegMetadata.ReadOrientation(WithExif((byte)'I', (byte)'I', 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00, 0xFF, 0xFF)).Should().Be(1);
        JpegMetadata.ReadOrientation(WithExif(
            (byte)'I', (byte)'I', 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00,
            0x01, 0x00,
            0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, 0x09, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00)).Should().Be(1);
        JpegMetadata.ReadOrientation(WithExif((byte)'X', (byte)'Y')).Should().Be(1);

        JpegMetadata.ReadOrientation(null).Should().Be(1);
        JpegMetadata.ReadOrientation(new byte[] { 0x89, 0x50, 0x4E, 0x47 }).Should().Be(1);
    }

    [Fact]
    public void What_the_colours_depend_on_is_kept()
    {
        var clean = JpegMetadata.Strip(PhotoFixtures.BaselineDirty)!;

        Holds(clean, "JFIF").Should().BeTrue();
        Holds(clean, "ICC_PROFILE").Should().BeTrue("a phone's photo is in a wider colour space than the default one");
        Holds(clean, "Adobe").Should().BeTrue();
    }

    [Fact]
    public void A_picture_kept_in_several_scans_is_stripped_as_well()
    {
        var clean = JpegMetadata.Strip(PhotoFixtures.ProgressiveDirty);

        clean.Should().Equal(PhotoFixtures.ProgressiveClean);
    }

    [Fact]
    public void Nothing_is_left_after_the_end_of_the_picture()
    {
        // Some phones put a short video after the picture.
        var clean = JpegMetadata.Strip(PhotoFixtures.BaselineDirty)!;

        clean[^2..].Should().Equal(0xFF, 0xD9);
    }

    [Fact]
    public void A_clean_picture_stays_as_it_is()
    {
        JpegMetadata.Strip(PhotoFixtures.BaselineClean).Should().Equal(PhotoFixtures.BaselineClean);
        JpegMetadata.Strip(PhotoFixtures.ProgressiveClean).Should().Equal(PhotoFixtures.ProgressiveClean);
    }

    [Fact]
    public void What_is_not_a_whole_jpeg_is_not_kept()
    {
        JpegMetadata.Strip(null).Should().BeNull();
        JpegMetadata.Strip(Array.Empty<byte>()).Should().BeNull();
        JpegMetadata.Strip(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }).Should().BeNull("a PNG");
        JpegMetadata.Strip(Encoding.ASCII.GetBytes("not a picture at all")).Should().BeNull();

        var cutShort = PhotoFixtures.BaselineClean[..^40];
        JpegMetadata.Strip(cutShort).Should().BeNull("a picture cut short is a broken picture");

        var lyingLength = PhotoFixtures.BaselineClean.ToArray();
        lyingLength[4] = 0xFF;
        lyingLength[5] = 0xFF;
        JpegMetadata.Strip(lyingLength).Should().BeNull("a block that says it is longer than the file");
    }

    [Fact]
    public void The_size_is_read_from_the_picture_itself()
    {
        foreach (var picture in new[] { PhotoFixtures.BaselineDirty, PhotoFixtures.BaselineClean, PhotoFixtures.ProgressiveDirty, PhotoFixtures.ProgressiveClean })
        {
            JpegMetadata.TryReadSize(picture, out var width, out var height).Should().BeTrue();
            (width, height).Should().Be((PhotoFixtures.Width, PhotoFixtures.Height));
        }

        JpegMetadata.TryReadSize(null, out _, out _).Should().BeFalse();
        JpegMetadata.TryReadSize(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, out _, out _).Should().BeFalse();
        JpegMetadata.TryReadSize(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 }, out _, out _).Should().BeFalse("a picture with no frame");
    }
}

/// <summary>Whose a photo is.</summary>
public class PhotoOwnerTests
{
    [Fact]
    public void A_day_is_its_number_whatever_the_hour()
    {
        PhotoOwner.Day(new DateTime(2026, 12, 20)).ToString().Should().Be("day:20261220");
        PhotoOwner.Day(new DateTime(2026, 12, 20, 23, 59, 0)).Should().Be(PhotoOwner.Day(new DateTime(2026, 12, 20)));
        PhotoOwner.Day(new DateTime(2026, 1, 3)).Key.Should().Be("20260103");
    }

    [Fact]
    public void A_happy_moment_is_its_own_id()
    {
        var id = Guid.Parse("3f2a8c1e-0b7d-4e55-9a10-6c2f1d9e8b77");

        PhotoOwner.HappyMoment(id).ToString().Should().Be("moment:3f2a8c1e0b7d4e559a106c2f1d9e8b77");
    }

    [Fact]
    public void Each_kind_of_owner_has_its_limit()
    {
        PhotoOwner.Day(DateTime.Today).Limit.Should().Be(5);
        PhotoOwner.HappyMoment(Guid.NewGuid()).Limit.Should().Be(1);
    }

    [Fact]
    public void The_numbers_of_the_kinds_are_what_the_database_holds()
    {
        // Written into every photo's owner text through the prefix; a kind is added, never renumbered.
        ((int)PhotoOwnerKind.Day).Should().Be(0);
        ((int)PhotoOwnerKind.HappyMoment).Should().Be(1);
        ((int)PhotoOwnerKind.Meal).Should().Be(2);
    }
}

/// <summary>The photos in the database.</summary>
public class PhotoServiceTests : IDisposable
{
    private static readonly DateTime Day = new(2026, 12, 20);

    private readonly DatabaseContext _db = new(useInMemory: true);
    private readonly PhotoService _service;

    public PhotoServiceTests() => _service = new PhotoService(_db);

    public void Dispose() => _db.Dispose();

    internal static PreparedPhoto Picture() => new(PhotoFixtures.BaselineDirty, PhotoFixtures.ProgressiveDirty);

    [Fact]
    public async Task A_photo_comes_back_as_its_row_and_its_picture()
    {
        var added = await _service.AddAsync(PhotoOwner.Day(Day), Picture());

        added.Outcome.Should().Be(PhotoAddOutcome.Added);
        var row = (await _service.GetAsync(PhotoOwner.Day(Day))).Should().ContainSingle().Subject;
        row.Id.Should().Be(added.Photo!.Id);
        row.Owner.Should().Be("day:20261220");
        row.Order.Should().Be(1);
        (row.Width, row.Height).Should().Be((PhotoFixtures.Height, PhotoFixtures.Width), "the size is of the picture as shown, and this one lies on its side");
        row.Thumbnail.Should().Equal(PhotoFixtures.ProgressiveClean);

        (await _service.GetImageAsync(row.Id)).Should().Equal(PhotoFixtures.BaselineClean);
        (await _service.FindAsync(row.Id))!.Owner.Should().Be(row.Owner);
    }

    [Fact]
    public async Task A_picture_that_stands_as_it_is_keeps_its_own_size()
    {
        var added = await _service.AddAsync(PhotoOwner.Day(Day), new PreparedPhoto(PhotoFixtures.Bare, PhotoFixtures.Bare));

        (added.Photo!.Width, added.Photo.Height).Should().Be((PhotoFixtures.Width, PhotoFixtures.Height));
        PhotoService.CanBeKept(new PreparedPhoto(PhotoFixtures.Bare, PhotoFixtures.Bare)).Should().BeTrue();
        PhotoService.CanBeKept(new PreparedPhoto(PhotoFixtures.Bare, Encoding.ASCII.GetBytes("no picture"))).Should().BeFalse();
        PhotoService.CanBeKept(null).Should().BeFalse();
    }

    [Fact]
    public async Task What_is_kept_carries_no_metadata_whatever_prepared_the_picture()
    {
        await _service.AddAsync(PhotoOwner.Day(Day), Picture());

        var file = _db.GetCollection<PhotoFile>(DatabaseConstants.PhotoFilesCollection).FindAll().Single();
        var row = _db.GetCollection<Photo>(DatabaseConstants.PhotosCollection).FindAll().Single();

        foreach (var kept in new[] { file.Bytes, row.Thumbnail })
        {
            kept.AsSpan().IndexOf(Encoding.ASCII.GetBytes("TestPhone")).Should().Be(-1);
            kept.AsSpan().IndexOf(Encoding.ASCII.GetBytes("secret comment")).Should().Be(-1);
            kept.AsSpan().IndexOf(Encoding.ASCII.GetBytes("ftypmp42")).Should().Be(-1);
        }
    }

    [Fact]
    public async Task The_photos_of_an_owner_stand_in_the_order_they_were_added()
    {
        var owner = PhotoOwner.Day(Day);
        var first = (await _service.AddAsync(owner, Picture())).Photo!;
        var second = (await _service.AddAsync(owner, Picture())).Photo!;
        var third = (await _service.AddAsync(owner, Picture())).Photo!;

        (await _service.GetAsync(owner)).Select(p => p.Id).Should().Equal(first.Id, second.Id, third.Id);

        // A photo added after one was deleted still comes last.
        await _service.DeleteAsync(second.Id);
        var fourth = (await _service.AddAsync(owner, Picture())).Photo!;
        (await _service.GetAsync(owner)).Select(p => p.Id).Should().Equal(first.Id, third.Id, fourth.Id);
    }

    [Fact]
    public async Task An_owner_has_no_more_photos_than_its_limit()
    {
        var day = PhotoOwner.Day(Day);
        for (var i = 0; i < PhotoRules.MaxPerDay; i++)
        {
            (await _service.AddAsync(day, Picture())).Outcome.Should().Be(PhotoAddOutcome.Added);
        }

        var extra = await _service.AddAsync(day, Picture());
        extra.Outcome.Should().Be(PhotoAddOutcome.OwnerFull);
        extra.Photo.Should().BeNull();
        (await _service.GetAsync(day)).Should().HaveCount(PhotoRules.MaxPerDay);
        _db.GetCollection<PhotoFile>(DatabaseConstants.PhotoFilesCollection).Count().Should().Be(PhotoRules.MaxPerDay);

        // Another day has its own five; a happy moment has one.
        (await _service.AddAsync(PhotoOwner.Day(Day.AddDays(1)), Picture())).Outcome.Should().Be(PhotoAddOutcome.Added);
        var moment = PhotoOwner.HappyMoment(Guid.NewGuid());
        (await _service.AddAsync(moment, Picture())).Outcome.Should().Be(PhotoAddOutcome.Added);
        (await _service.AddAsync(moment, Picture())).Outcome.Should().Be(PhotoAddOutcome.OwnerFull);
    }

    [Fact]
    public async Task What_is_not_a_picture_is_not_kept()
    {
        var day = PhotoOwner.Day(Day);
        var notAPicture = Encoding.ASCII.GetBytes("not a picture");

        (await _service.AddAsync(day, new PreparedPhoto(notAPicture, PhotoFixtures.BaselineClean))).Outcome.Should().Be(PhotoAddOutcome.NotAPicture);
        (await _service.AddAsync(day, new PreparedPhoto(PhotoFixtures.BaselineClean, notAPicture))).Outcome.Should().Be(PhotoAddOutcome.NotAPicture);
        (await _service.AddAsync(day, new PreparedPhoto(PhotoFixtures.BaselineClean[..^40], PhotoFixtures.BaselineClean))).Outcome.Should().Be(PhotoAddOutcome.NotAPicture);

        // A picture that was never scaled down: every copy of the diary would carry it.
        var tooHeavy = PhotoFixtures.BaselineClean[..^2]
            .Concat(new byte[PhotoRules.MaxImageBytes])
            .Concat(new byte[] { 0xFF, 0xD9 })
            .ToArray();
        JpegMetadata.Strip(tooHeavy).Should().NotBeNull("it is a JPEG, only a huge one");
        (await _service.AddAsync(day, new PreparedPhoto(tooHeavy, PhotoFixtures.BaselineClean))).Outcome.Should().Be(PhotoAddOutcome.NotAPicture);

        (await _service.GetAsync(day)).Should().BeEmpty();
        _db.GetCollection<PhotoFile>(DatabaseConstants.PhotoFilesCollection).Count().Should().Be(0);
    }

    [Fact]
    public async Task A_deleted_photo_is_gone_with_its_picture_and_the_others_stay()
    {
        var day = PhotoOwner.Day(Day);
        var first = (await _service.AddAsync(day, Picture())).Photo!;
        var second = (await _service.AddAsync(day, Picture())).Photo!;

        await _service.DeleteAsync(first.Id);

        (await _service.GetAsync(day)).Should().ContainSingle().Which.Id.Should().Be(second.Id);
        (await _service.GetImageAsync(first.Id)).Should().BeNull();
        (await _service.FindAsync(first.Id)).Should().BeNull();
        (await _service.GetImageAsync(second.Id)).Should().NotBeNull();

        await _service.Invoking(s => s.DeleteAsync(Guid.NewGuid())).Should().NotThrowAsync("deleting what is already gone is not an error");
    }

    [Fact]
    public async Task The_photos_of_an_owner_go_together_and_nobody_elses()
    {
        var day = PhotoOwner.Day(Day);
        var otherDay = PhotoOwner.Day(Day.AddDays(1));
        await _service.AddAsync(day, Picture());
        await _service.AddAsync(day, Picture());
        await _service.AddAsync(otherDay, Picture());

        await _service.DeleteOfOwnerAsync(day);

        (await _service.GetAsync(day)).Should().BeEmpty();
        (await _service.GetAsync(otherDay)).Should().ContainSingle();
        _db.GetCollection<PhotoFile>(DatabaseConstants.PhotoFilesCollection).Count().Should().Be(1);
    }

    [Fact]
    public async Task The_photos_of_several_owners_are_read_at_once()
    {
        var first = PhotoOwner.HappyMoment(Guid.NewGuid());
        var second = PhotoOwner.HappyMoment(Guid.NewGuid());
        var without = PhotoOwner.HappyMoment(Guid.NewGuid());
        await _service.AddAsync(first, Picture());
        await _service.AddAsync(second, Picture());
        await _service.AddAsync(PhotoOwner.Day(Day), Picture());

        var found = await _service.GetManyAsync(new[] { first, second, without });

        found.Keys.Should().BeEquivalentTo(new[] { first.ToString(), second.ToString() });
        found[first.ToString()].Should().ContainSingle();
    }

    [Fact]
    public void The_collections_are_where_new_collections_have_to_be()
    {
        DatabaseConstants.PhotosCollection.Should().Be("photos");
        DatabaseConstants.PhotoFilesCollection.Should().Be("photo_files");

        // The schema: the upgrade test reads every collection listed there.
        DatabaseSchema.Collections.Should().Contain(new DatabaseSchema.Collection("photos", typeof(Photo)));
        DatabaseSchema.Collections.Should().Contain(new DatabaseSchema.Collection("photo_files", typeof(PhotoFile)));

        // A person's own pictures are not what Apple Health gave: they are in the copy for iCloud.
        CloudCopyRules.LeftOutCollections.Should().NotContain(new[] { "photos", "photo_files" });
    }

    [Fact]
    public async Task Deleting_all_data_deletes_the_photos()
    {
        await _service.AddAsync(PhotoOwner.Day(Day), Picture());

        _db.DropAllData();

        (await _service.GetAsync(PhotoOwner.Day(Day))).Should().BeEmpty();
        _db.GetCollection<PhotoFile>(DatabaseConstants.PhotoFilesCollection).Count().Should().Be(0);
    }

    [Fact]
    public async Task In_a_diary_that_takes_no_changes_photos_are_read_and_not_written()
    {
        var photo = (await _service.AddAsync(PhotoOwner.Day(Day), Picture())).Photo!;
        var readOnly = new PhotoService(_db, new AccessGuard(new FixedEntitlementService(AccessState.ReadOnly)));

        await readOnly.Invoking(s => s.AddAsync(PhotoOwner.Day(Day), null!)).Should().ThrowExactlyAsync<ReadOnlyAccessException>();
        await readOnly.Invoking(s => s.DeleteAsync(photo.Id)).Should().ThrowExactlyAsync<ReadOnlyAccessException>();
        await readOnly.Invoking(s => s.DeleteOfOwnerAsync(PhotoOwner.Day(Day))).Should().ThrowExactlyAsync<ReadOnlyAccessException>();

        (await readOnly.GetAsync(PhotoOwner.Day(Day))).Should().ContainSingle();
        (await readOnly.GetImageAsync(photo.Id)).Should().NotBeNull();
    }

    [Fact]
    public void The_block_of_the_day_is_off_until_switched_on_and_a_profile_saved_before_it_reads_as_off()
    {
        new UserProfile().IsPhotosBlockVisible.Should().BeFalse();

        var written = BsonMapper.Global.ToDocument(new UserProfile { Name = "Марта" });
        written.Remove(nameof(UserProfile.IsPhotosBlockVisible));

        BsonMapper.Global.Deserialize<UserProfile>(written).IsPhotosBlockVisible.Should().BeFalse();
    }
}

/// <summary>
/// A copy of the database is made in portions (spec 24, step E): with pictures inside, a collection
/// read whole into memory is what kills the app on a phone.
/// </summary>
public class DatabaseCopyInPortionsTests
{
    [Fact]
    public void A_copy_carries_every_document_of_a_collection_longer_than_one_portion_and_the_photos()
    {
        using var source = new LiteDatabase(new MemoryStream());
        using var copy = new LiteDatabase(new MemoryStream());

        var entries = source.GetCollection<DiaryEntry>(DatabaseConstants.EntriesCollection);
        entries.InsertBulk(Enumerable.Range(0, 100).Select(i => new DiaryEntry
        {
            Id = Guid.NewGuid(), Date = new DateTime(2026, 1, 1).AddDays(i), Content = $"день {i}",
        }));

        var photos = source.GetCollection<Photo>(DatabaseConstants.PhotosCollection);
        var files = source.GetCollection<PhotoFile>(DatabaseConstants.PhotoFilesCollection);
        var ids = new List<Guid>();
        for (var i = 0; i < 40; i++)
        {
            var photo = new Photo { Owner = $"day:202612{i % 28 + 1:00}", Order = i, Thumbnail = PhotoFixtures.ProgressiveClean };
            ids.Add(photo.Id);
            photos.Insert(photo);
            files.Insert(new PhotoFile { Id = photo.Id, Bytes = PhotoFixtures.BaselineClean });
        }

        source.UserVersion = 7;
        source.GetCollection<BsonDocument>("empty_one").EnsureIndex("x");

        EncryptedLiteDatabaseFactory.CopyAllCollections(source, copy);

        copy.GetCollection<DiaryEntry>(DatabaseConstants.EntriesCollection).Count().Should().Be(100);
        copy.GetCollection<DiaryEntry>(DatabaseConstants.EntriesCollection).FindAll().Select(e => e.Content)
            .Should().BeEquivalentTo(Enumerable.Range(0, 100).Select(i => $"день {i}"));
        copy.GetCollection<Photo>(DatabaseConstants.PhotosCollection).FindAll().Select(p => p.Id).Should().BeEquivalentTo(ids);
        copy.GetCollection<PhotoFile>(DatabaseConstants.PhotoFilesCollection).FindAll()
            .Should().OnlyContain(f => f.Bytes.SequenceEqual(PhotoFixtures.BaselineClean));
        copy.GetCollection<PhotoFile>(DatabaseConstants.PhotoFilesCollection).Count().Should().Be(40);
        copy.UserVersion.Should().Be(7);
    }

    [Fact]
    public void The_copy_for_icloud_still_leaves_out_what_apple_health_gave_in_every_portion()
    {
        using var source = new LiteDatabase(new MemoryStream());
        using var copy = new LiteDatabase(new MemoryStream());

        source.GetCollection<HealthDay>(DatabaseConstants.HealthDaysCollection)
            .InsertBulk(Enumerable.Range(1, 28).Select(d => new HealthDay { Id = 20261200 + d, Steps = 8000 + d }));

        var workouts = source.GetCollection<BsonDocument>(DatabaseConstants.WorkoutSessionsCollection);
        workouts.InsertBulk(Enumerable.Range(0, 80).Select(i => new BsonDocument
        {
            ["_id"] = ObjectId.NewObjectId(),
            ["Seconds"] = 420 + i,
            ["AverageHeartRate"] = 128,
            ["ActiveCalories"] = 61.5,
        }));

        EncryptedLiteDatabaseFactory.CopyAllCollections(source, copy, forCloud: true);

        copy.GetCollectionNames().Should().NotContain(DatabaseConstants.HealthDaysCollection);
        var copied = copy.GetCollection<BsonDocument>(DatabaseConstants.WorkoutSessionsCollection).FindAll().ToList();
        copied.Should().HaveCount(80);
        copied.Should().OnlyContain(doc => !doc.ContainsKey("AverageHeartRate") && !doc.ContainsKey("ActiveCalories"));
        copied.Select(doc => doc["Seconds"].AsInt32).Should().BeEquivalentTo(Enumerable.Range(420, 80));

        // The source keeps what it had.
        workouts.FindAll().Should().OnlyContain(doc => doc.ContainsKey("AverageHeartRate"));
    }
}

/// <summary>
/// How a chosen picture is made ready (spec 24, step E): what is encoded anew, what is kept as it
/// came, and that a picture lying on its side comes out with its way up whatever the platform does.
/// </summary>
public class PhotoPreparationTests
{
    /// <summary>What a test's encoder was asked for.</summary>
    private readonly List<(int Length, int MaxSide, int Quality)> _asked = [];

    /// <summary>The bare test picture with another size written into its frame header.</summary>
    private static byte[] Sized(int width, int height, byte[]? from = null)
    {
        var picture = (from ?? PhotoFixtures.Bare).ToArray();
        var frame = picture.AsSpan().IndexOf(new byte[] { 0xFF, 0xC0 });
        frame.Should().BeGreaterThan(0);
        picture[frame + 5] = (byte)(height >> 8);
        picture[frame + 6] = (byte)height;
        picture[frame + 7] = (byte)(width >> 8);
        picture[frame + 8] = (byte)width;

        JpegMetadata.TryReadSize(picture, out var w, out var h).Should().BeTrue();
        (w, h).Should().Be((width, height));
        return picture;
    }

    private PhotoPreparation.Encoder Encoder(Func<int, byte[]?> answer) => (picture, maxSide, quality) =>
    {
        _asked.Add((picture.Length, maxSide, quality));
        return answer(maxSide);
    };

    [Fact]
    public void A_picture_that_is_already_what_the_diary_keeps_is_not_encoded_again()
    {
        var picked = Sized(1600, 1200);

        var prepared = PhotoPreparation.Prepare(picked, Encoder(_ => Sized(320, 240)), encoderTurnsUpright: false);

        prepared!.Image.Should().BeSameAs(picked, "encoding it once more would only cost sharpness");
        _asked.Should().Equal((picked.Length, PhotoRules.ThumbnailSide, PhotoRules.ThumbnailQuality));
        JpegMetadata.TryReadSize(prepared.Thumbnail, out var width, out _).Should().BeTrue();
        width.Should().Be(320);
        PhotoService.CanBeKept(prepared).Should().BeTrue();
    }

    [Fact]
    public void A_picture_too_large_is_scaled_down_and_its_small_copy_is_made_from_the_scaled_one()
    {
        var picked = Sized(4000, 3000);
        var scaled = Sized(1600, 1200);

        var prepared = PhotoPreparation.Prepare(
            picked, Encoder(maxSide => maxSide == PhotoRules.MaxSide ? scaled : Sized(320, 240)), encoderTurnsUpright: false);

        prepared!.Image.Should().Equal(scaled);
        _asked.Should().Equal(
            (picked.Length, PhotoRules.MaxSide, PhotoRules.ImageQuality),
            (scaled.Length, PhotoRules.ThumbnailSide, PhotoRules.ThumbnailQuality));
    }

    [Fact]
    public void What_is_not_a_jpeg_goes_to_the_platform_to_be_read()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };

        var prepared = PhotoPreparation.Prepare(
            png, Encoder(maxSide => maxSide == PhotoRules.MaxSide ? Sized(1200, 1600) : Sized(240, 320)), encoderTurnsUpright: false);

        prepared.Should().NotBeNull();
        _asked[0].Should().Be((png.Length, PhotoRules.MaxSide, PhotoRules.ImageQuality));
        PhotoPreparation.FitsAsItIs(png).Should().BeFalse();
    }

    [Fact]
    public void A_picture_the_platform_cannot_read_is_not_prepared()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };

        PhotoPreparation.Prepare(png, Encoder(_ => null), false).Should().BeNull();
        PhotoPreparation.Prepare(png, Encoder(_ => Encoding.ASCII.GetBytes("no picture")), false).Should().BeNull();
        PhotoPreparation.Prepare(Sized(800, 600), Encoder(_ => null), false).Should().BeNull("no small copy, no photo");
        PhotoPreparation.Prepare(null, Encoder(_ => Sized(1, 1)), false).Should().BeNull();
        PhotoPreparation.Prepare([], Encoder(_ => Sized(1, 1)), false).Should().BeNull();
    }

    [Fact]
    public void Where_the_encoder_drops_the_note_to_turn_the_picture_the_note_is_put_back()
    {
        // Android and Windows: the pixels come out as they lay, without the note.
        var lying = Sized(1600, 1200, PhotoFixtures.BaselineClean);
        JpegMetadata.ReadOrientation(lying).Should().Be(6);

        var prepared = PhotoPreparation.Prepare(lying, Encoder(_ => Sized(320, 240)), encoderTurnsUpright: false);

        prepared!.Image.Should().BeSameAs(lying);
        JpegMetadata.ReadOrientation(prepared.Thumbnail).Should().Be(6, "or the small picture would lie on its side beside an upright big one");

        // The same for a picture that had to be scaled down: both copies carry the way up.
        var large = Sized(4000, 3000, PhotoFixtures.BaselineClean);
        prepared = PhotoPreparation.Prepare(
            large, Encoder(maxSide => maxSide == PhotoRules.MaxSide ? Sized(1600, 1200) : Sized(320, 240)), encoderTurnsUpright: false);

        JpegMetadata.ReadOrientation(prepared!.Image).Should().Be(6);
        JpegMetadata.ReadOrientation(prepared.Thumbnail).Should().Be(6);
    }

    [Fact]
    public void Where_the_encoder_turns_the_picture_itself_nothing_is_added()
    {
        // iOS: what comes out stands upright, or says itself how to turn.
        var large = Sized(4000, 3000, PhotoFixtures.BaselineClean);

        var prepared = PhotoPreparation.Prepare(
            large, Encoder(maxSide => maxSide == PhotoRules.MaxSide ? Sized(1200, 1600) : Sized(240, 320)), encoderTurnsUpright: true);

        JpegMetadata.ReadOrientation(prepared!.Image).Should().Be(1, "a note added to an upright picture would turn it again");
        JpegMetadata.ReadOrientation(prepared.Thumbnail).Should().Be(1);

        // And a note the encoder wrote itself stays as it wrote it.
        prepared = PhotoPreparation.Prepare(
            large, Encoder(maxSide => maxSide == PhotoRules.MaxSide ? JpegMetadata.WithOrientation(Sized(1600, 1200), 3) : Sized(240, 320)), encoderTurnsUpright: true);
        JpegMetadata.ReadOrientation(prepared!.Image).Should().Be(3);
    }

    [Fact]
    public void An_encoder_that_counts_in_its_own_units_is_asked_again_for_as_much_less()
    {
        // Three pixels to a point: asked for 320, it gives 960.
        var picked = Sized(1600, 1200);

        var prepared = PhotoPreparation.Prepare(
            picked, Encoder(maxSide => Sized(maxSide * 3, maxSide * 3 * 3 / 4)), encoderTurnsUpright: true);

        _asked.Select(a => a.MaxSide).Should().Equal(PhotoRules.ThumbnailSide, 106);
        JpegMetadata.TryReadSize(prepared!.Thumbnail, out var width, out _).Should().BeTrue();
        width.Should().BeLessThanOrEqualTo(PhotoRules.ThumbnailSide);
    }
}
