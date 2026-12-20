using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Models;
using Diarion.Services.Database;
using Diarion.Services.Store;
using LiteDB;

namespace Diarion.Services.Photos;

/// <summary>What came of adding a photo.</summary>
public enum PhotoAddOutcome
{
    Added,

    /// <summary>The owner already has as many photos as it can have.</summary>
    OwnerFull,

    /// <summary>What was handed over is not a picture the diary keeps: not a JPEG, cut short or far too heavy.</summary>
    NotAPicture,
}

public sealed record PhotoAddResult(PhotoAddOutcome Outcome, Photo? Photo = null);

/// <summary>What became of putting another picture in a photo's place.</summary>
public enum PhotoReplaceOutcome
{
    /// <summary>The photo shows the new picture; it kept its id, its owner and its place.</summary>
    Replaced,

    /// <summary>The photo is not in the diary any more.</summary>
    Gone,

    /// <summary>The new picture is not one the diary keeps; the old one stays.</summary>
    NotAPicture,
}

/// <summary>
/// The photos of the diary (spec 24, step E): one store for every kind of owner — a day, a happy
/// moment, whatever comes next. The pictures live inside the encrypted database, so every copy of
/// the diary carries them and nothing lies beside it unencrypted.
/// </summary>
public interface IPhotoService
{
    /// <summary>The owner's photos in the order they were added, without the pictures themselves.</summary>
    Task<IReadOnlyList<Photo>> GetAsync(PhotoOwner owner);

    /// <summary>The photos of several owners at once, by <see cref="PhotoOwner.ToString"/>; owners without photos are absent.</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<Photo>>> GetManyAsync(IReadOnlyCollection<PhotoOwner> owners);

    Task<Photo?> FindAsync(Guid photoId);

    /// <summary>The picture itself, a JPEG; null when the photo is gone.</summary>
    Task<byte[]?> GetImageAsync(Guid photoId);

    /// <summary>
    /// Keeps a picture for the owner, after the last one it has. What is kept carries no metadata
    /// (<see cref="JpegMetadata.Strip"/>), whatever prepared the picture.
    /// </summary>
    Task<PhotoAddResult> AddAsync(PhotoOwner owner, PreparedPhoto picture);

    /// <summary>
    /// Puts another picture in a photo's place (spec 24, step F; the owner's word: «якщо відкрили
    /// можна замінити ту картинку»). The photo keeps its id, its owner and its place among the
    /// owner's photos; the new picture is cleaned as an added one is.
    /// </summary>
    Task<PhotoReplaceOutcome> ReplaceAsync(Guid photoId, PreparedPhoto picture);

    Task DeleteAsync(Guid photoId);

    /// <summary>Every photo of the owner: for when the owner itself is deleted.</summary>
    Task DeleteOfOwnerAsync(PhotoOwner owner);
}

public class PhotoService : IPhotoService
{
    /// <summary>One writer at a time: the limit is counted and the photo added in one step.</summary>
    private static readonly object Writing = new();

    private readonly IDatabaseContext _dbContext;
    private readonly IAccessGuard _accessGuard;

    public PhotoService(IDatabaseContext dbContext, IAccessGuard? accessGuard = null)
    {
        _dbContext = dbContext;
        _accessGuard = accessGuard ?? AccessGuard.Unrestricted;
    }

    private ILiteCollection<Photo> Photos => _dbContext.GetCollection<Photo>(DatabaseConstants.PhotosCollection);

    private ILiteCollection<PhotoFile> Files => _dbContext.GetCollection<PhotoFile>(DatabaseConstants.PhotoFilesCollection);

    public Task<IReadOnlyList<Photo>> GetAsync(PhotoOwner owner)
        => Task.Run<IReadOnlyList<Photo>>(() => Of(owner.ToString()));

    public Task<IReadOnlyDictionary<string, IReadOnlyList<Photo>>> GetManyAsync(IReadOnlyCollection<PhotoOwner> owners)
        => Task.Run<IReadOnlyDictionary<string, IReadOnlyList<Photo>>>(() =>
        {
            var found = new Dictionary<string, IReadOnlyList<Photo>>();
            foreach (var key in owners.Select(owner => owner.ToString()).Distinct())
            {
                var photos = Of(key);
                if (photos.Count > 0) found[key] = photos;
            }

            return found;
        });

    public Task<Photo?> FindAsync(Guid photoId) => Task.Run(() => (Photo?)Photos.FindById(photoId));

    public Task<byte[]?> GetImageAsync(Guid photoId) => Task.Run(() => Files.FindById(photoId)?.Bytes);

    public Task<PhotoAddResult> AddAsync(PhotoOwner owner, PreparedPhoto picture)
    {
        _accessGuard.EnsureWritable();
        ArgumentNullException.ThrowIfNull(picture);

        return Task.Run(() =>
        {
            if (!TryClean(picture, out var image, out var thumbnail, out var width, out var height))
            {
                return new PhotoAddResult(PhotoAddOutcome.NotAPicture);
            }

            lock (Writing)
            {
                var key = owner.ToString();
                var kept = Of(key);
                if (kept.Count >= owner.Limit) return new PhotoAddResult(PhotoAddOutcome.OwnerFull);

                var photo = new Photo
                {
                    Owner = key,
                    Order = kept.Count == 0 ? 1 : kept[^1].Order + 1,
                    CreatedAt = DateTime.UtcNow,
                    Width = width,
                    Height = height,
                    Thumbnail = thumbnail,
                };

                // The picture first: a picture without its row is unseen litter, a row without its
                // picture is a broken photo on the screen.
                Files.Insert(new PhotoFile { Id = photo.Id, Bytes = image });
                Photos.Insert(photo);
                return new PhotoAddResult(PhotoAddOutcome.Added, photo);
            }
        });
    }

    public Task<PhotoReplaceOutcome> ReplaceAsync(Guid photoId, PreparedPhoto picture)
    {
        _accessGuard.EnsureWritable();
        ArgumentNullException.ThrowIfNull(picture);

        return Task.Run(() =>
        {
            if (!TryClean(picture, out var image, out var thumbnail, out var width, out var height))
            {
                return PhotoReplaceOutcome.NotAPicture;
            }

            lock (Writing)
            {
                var photo = Photos.FindById(photoId);
                if (photo is null) return PhotoReplaceOutcome.Gone;

                // The picture first, as when a photo is added.
                Files.Upsert(new PhotoFile { Id = photoId, Bytes = image });
                photo.Width = width;
                photo.Height = height;
                photo.Thumbnail = thumbnail;
                Photos.Update(photo);
                return PhotoReplaceOutcome.Replaced;
            }
        });
    }

    public Task DeleteAsync(Guid photoId)
    {
        _accessGuard.EnsureWritable();

        return Task.Run(() =>
        {
            lock (Writing)
            {
                Photos.Delete(photoId);
                Files.Delete(photoId);
            }
        });
    }

    public Task DeleteOfOwnerAsync(PhotoOwner owner)
    {
        _accessGuard.EnsureWritable();

        return Task.Run(() => DeleteOfOwner(_dbContext, owner));
    }

    /// <summary>
    /// For a service that deletes an owner inside its own write (a happy moment and its photo go
    /// together): the same deletion without the guard, which that service has already passed.
    /// </summary>
    internal static void DeleteOfOwner(IDatabaseContext dbContext, PhotoOwner owner)
    {
        var photos = dbContext.GetCollection<Photo>(DatabaseConstants.PhotosCollection);
        var files = dbContext.GetCollection<PhotoFile>(DatabaseConstants.PhotoFilesCollection);
        var key = owner.ToString();

        lock (Writing)
        {
            foreach (var id in photos.Query().Where(p => p.Owner == key).Select(p => p.Id).ToList())
            {
                photos.Delete(id);
                files.Delete(id);
            }
        }
    }

    /// <summary>
    /// True when the diary would keep this picture: for a screen that holds a picture before its
    /// owner exists (a moment not saved yet) and has to say at once that it will not do.
    /// </summary>
    public static bool CanBeKept(PreparedPhoto? picture)
        => picture is not null && TryClean(picture, out _, out _, out _, out _);

    private static bool TryClean(PreparedPhoto picture, out byte[] image, out byte[] thumbnail, out int width, out int height)
    {
        image = thumbnail = Array.Empty<byte>();
        width = height = 0;

        var cleanImage = JpegMetadata.Strip(picture.Image);
        var cleanThumbnail = JpegMetadata.Strip(picture.Thumbnail);
        if (cleanImage is null || cleanThumbnail is null
            || cleanImage.Length > PhotoRules.MaxImageBytes || cleanThumbnail.Length > PhotoRules.MaxThumbnailBytes
            || !JpegMetadata.TryReadSize(cleanImage, out width, out height))
        {
            return false;
        }

        // The size is of the picture as it is shown: one that lies on its side stands taller than wide.
        if (JpegMetadata.LiesOnItsSide(JpegMetadata.ReadOrientation(cleanImage))) (width, height) = (height, width);

        image = cleanImage;
        thumbnail = cleanThumbnail;
        return true;
    }

    private List<Photo> Of(string owner)
        => Photos.Query().Where(p => p.Owner == owner).ToList().OrderBy(p => p.Order).ThenBy(p => p.CreatedAt).ToList();
}
