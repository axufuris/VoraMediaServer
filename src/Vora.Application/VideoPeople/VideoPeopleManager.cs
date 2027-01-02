using Vora.Application.Analysis;
using Vora.Application.FileSystem;
using Vora.Application.Media;
using Vora.Application.VideoPeople.Requests;
using Vora.Application.VideoPeople.ViewModels;
using Vora.Domain.Entities.Media;

namespace Vora.Application.VideoPeople;

public enum VideoPersonOutcome
{
    Saved,
    NotFound,
    NameTaken
}

public sealed record VideoPersonResult(VideoPersonOutcome Outcome, VideoPersonVM? Person = null);

public interface IVideoPeopleManager
{
    Task<List<VideoPersonVM>> ListAsync(MediaAccessFilter access, Guid? libraryId, bool isAdmin, CancellationToken cancellationToken = default);
    Task<VideoPersonDetailsVM?> GetAsync(Guid id, Guid? profileId, MediaAccessFilter access, bool isAdmin, CancellationToken cancellationToken = default);
    Task<VideoPersonResult> CreateAsync(CreateVideoPersonRequest request, CancellationToken cancellationToken = default);
    Task<VideoPersonResult> UpdateAsync(Guid id, UpdateVideoPersonRequest request, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
    Task<bool> MergeAsync(Guid keptId, Guid duplicateId, CancellationToken cancellationToken = default);
    Task<bool> TagAsync(TagVideoPeopleRequest request, CancellationToken cancellationToken = default);
    Task<string?> UploadPhotoAsync(Guid id, UploadedFile file, PictureCrop? crop, CancellationToken cancellationToken = default);
    Task<string?> UseFrameAsync(Guid id, VideoPersonFrameRequest request, CancellationToken cancellationToken = default);
    Task<bool> RemovePhotoAsync(Guid id, CancellationToken cancellationToken = default);
    Task<byte[]?> PreviewFrameAsync(Guid mediaItemId, double seconds, CancellationToken cancellationToken = default);
}

public sealed class VideoPeopleManager(
    IVideoPeopleRepository repository,
    IVideoPersonPhotoStore photos,
    IClientNotifier notifier) : IVideoPeopleManager
{
    public const int MaxNoteLength = 2000;
    public const int MaxVideosAtOnce = 2000;

    public Task<List<VideoPersonVM>> ListAsync(MediaAccessFilter access, Guid? libraryId, bool isAdmin, CancellationToken cancellationToken = default) =>
        repository.ListAsync(access, libraryId, includeWithoutVideos: isAdmin && libraryId == null, cancellationToken);

    public async Task<VideoPersonDetailsVM?> GetAsync(Guid id, Guid? profileId, MediaAccessFilter access, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var person = await repository.FindAsync(id, cancellationToken);
        if (person == null) return null;

        var videos = await repository.GetVideosAsync(id, profileId, access, cancellationToken);
        if (videos.Count == 0 && !isAdmin) return null;

        return new VideoPersonDetailsVM
        {
            Id = person.Id,
            Name = person.Name,
            PhotoUrl = person.PhotoUrl,
            Birthday = person.Birthday,
            Note = person.Note,
            Videos = videos
        };
    }

    public async Task<VideoPersonResult> CreateAsync(CreateVideoPersonRequest request, CancellationToken cancellationToken = default)
    {
        var name = NameFrom(request.Name);
        var person = new VideoPerson { Name = name, NameKey = VideoPersonName.KeyOf(name) };
        if (await repository.FindIdByNameAsync(name, cancellationToken) != null || !await repository.AddAsync(person, cancellationToken))
        {
            return new VideoPersonResult(VideoPersonOutcome.NameTaken);
        }

        await notifier.NotifyVideoPeopleChangedAsync();
        return Saved(person);
    }

    public async Task<VideoPersonResult> UpdateAsync(Guid id, UpdateVideoPersonRequest request, CancellationToken cancellationToken = default)
    {
        var name = NameFrom(request.Name);
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > MaxNoteLength) throw new InvalidOperationException($"A note can be at most {MaxNoteLength} characters long.");

        var person = await repository.FindAsync(id, cancellationToken);
        if (person == null) return new VideoPersonResult(VideoPersonOutcome.NotFound);

        var holder = await repository.FindIdByNameAsync(name, cancellationToken);
        if (holder != null && holder != id) return new VideoPersonResult(VideoPersonOutcome.NameTaken);

        person.Name = name;
        person.NameKey = VideoPersonName.KeyOf(name);
        person.Birthday = request.Birthday;
        person.Note = note;
        if (!await repository.SaveAsync(cancellationToken)) return new VideoPersonResult(VideoPersonOutcome.NameTaken);

        await notifier.NotifyVideoPeopleChangedAsync();
        return Saved(person);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var person = await repository.FindAsync(id, cancellationToken);
        if (person == null) return false;

        await repository.DeleteAsync(id, cancellationToken);
        photos.Remove(person.PhotoUrl);
        await notifier.NotifyVideoPeopleChangedAsync();
        return true;
    }

    public async Task<bool> MergeAsync(Guid keptId, Guid duplicateId, CancellationToken cancellationToken = default)
    {
        if (keptId == duplicateId) throw new InvalidOperationException("Pick two different people to merge.");

        var kept = await repository.FindAsync(keptId, cancellationToken);
        var duplicate = await repository.FindAsync(duplicateId, cancellationToken);
        if (kept == null || duplicate == null) return false;

        var unusedPhoto = kept.PhotoUrl == null ? null : duplicate.PhotoUrl;
        await repository.MergeAsync(keptId, duplicateId, cancellationToken);
        photos.Remove(unusedPhoto);
        await notifier.NotifyVideoPeopleChangedAsync();
        return true;
    }

    public async Task<bool> TagAsync(TagVideoPeopleRequest request, CancellationToken cancellationToken = default)
    {
        var videos = request.MediaItemIds.Distinct().ToList();
        if (videos.Count > MaxVideosAtOnce) throw new InvalidOperationException($"Pick at most {MaxVideosAtOnce} videos at once.");

        var added = request.AddPersonIds.Distinct().ToList();
        var removed = request.RemovePersonIds.Except(added).ToList();
        if (videos.Count == 0 || added.Count + removed.Count == 0) return true;
        if (!await repository.ChangeTagsAsync(videos, added, removed, cancellationToken)) return false;

        await notifier.NotifyVideoPeopleChangedAsync();
        return true;
    }

    public async Task<string?> UploadPhotoAsync(Guid id, UploadedFile file, PictureCrop? crop, CancellationToken cancellationToken = default)
    {
        var person = await repository.FindAsync(id, cancellationToken);
        if (person == null) return null;

        using var buffer = new MemoryStream();
        await file.Content.CopyToAsync(buffer, cancellationToken);
        return await ReplacePhotoAsync(person, buffer.ToArray(), crop, cancellationToken);
    }

    public async Task<string?> UseFrameAsync(Guid id, VideoPersonFrameRequest request, CancellationToken cancellationToken = default)
    {
        var person = await repository.FindAsync(id, cancellationToken);
        if (person == null) return null;

        var frame = await PreviewFrameAsync(request.MediaItemId, request.Seconds, cancellationToken);
        return frame == null ? null : await ReplacePhotoAsync(person, frame, request.Crop, cancellationToken);
    }

    public async Task<bool> RemovePhotoAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var person = await repository.FindAsync(id, cancellationToken);
        if (person == null) return false;

        var former = person.PhotoUrl;
        person.PhotoUrl = null;
        await repository.SaveAsync(cancellationToken);
        photos.Remove(former);
        await notifier.NotifyVideoPeopleChangedAsync();
        return true;
    }

    public async Task<byte[]?> PreviewFrameAsync(Guid mediaItemId, double seconds, CancellationToken cancellationToken = default)
    {
        var source = await repository.GetFrameSourceAsync(mediaItemId, cancellationToken);
        return source == null ? null : await photos.GrabFrameAsync(source, seconds, cancellationToken);
    }

    private async Task<string> ReplacePhotoAsync(VideoPerson person, byte[] picture, PictureCrop? crop, CancellationToken cancellationToken)
    {
        var former = person.PhotoUrl;
        var photoUrl = await photos.SaveAsync(person.Id, picture, crop, cancellationToken);
        person.PhotoUrl = photoUrl;
        await repository.SaveAsync(cancellationToken);
        photos.Remove(former);
        await notifier.NotifyVideoPeopleChangedAsync();
        return photoUrl;
    }

    private static string NameFrom(string? typed)
    {
        var name = VideoPersonName.Clean(typed);
        if (name.Length == 0) throw new InvalidOperationException("Enter a name.");
        if (name.Length > VideoPersonName.MaxLength) throw new InvalidOperationException($"A name can be at most {VideoPersonName.MaxLength} characters long.");
        return name;
    }

    private static VideoPersonResult Saved(VideoPerson person) =>
        new(VideoPersonOutcome.Saved, new VideoPersonVM { Id = person.Id, Name = person.Name, PhotoUrl = person.PhotoUrl });
}
