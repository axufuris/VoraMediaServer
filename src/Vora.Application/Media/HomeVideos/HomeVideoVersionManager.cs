using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Media;
using Vora.Plugins;
using Vora.Plugins.Providers.Local;

namespace Vora.Application.Media.HomeVideos;

public interface IHomeVideoVersionManager
{
    Task<IReadOnlyDictionary<Guid, Guid>> MergeVersionsAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task SplitAsync(Guid mediaItemId);
    Task<Guid> CombineAgainAsync(Guid mediaItemId, CancellationToken cancellationToken = default);
}

public class HomeVideoVersionManager(
    IHomeVideoVersionRepository repository,
    IMediaAnalyzerService analyzer,
    ITaskQueueManager taskQueue,
    IClientNotifier notifier,
    ILogger<HomeVideoVersionManager> logger) : IHomeVideoVersionManager
{
    public const string KeptApartLock = "Versions";

    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    public static bool IsKeptApartLock(string field) => field.Equals(KeptApartLock, StringComparison.OrdinalIgnoreCase);

    public async Task<IReadOnlyDictionary<Guid, Guid>> MergeVersionsAsync(Guid libraryId, CancellationToken cancellationToken = default)
    {
        await OneAtATime.WaitAsync(cancellationToken);
        try
        {
            return await MergeAsync(libraryId, cancellationToken);
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    public async Task SplitAsync(Guid mediaItemId)
    {
        await OneAtATime.WaitAsync();
        try
        {
            var libraryId = await LibraryOfAsync(mediaItemId);
            var files = (await repository.GetFilesAsync(mediaItemId)).OrderByDescending(f => f.File.PictureHeight).ThenBy(f => f.File.Path, StringComparer.OrdinalIgnoreCase).ToList();
            if (files.Count < 2) throw new InvalidOperationException("This video has only one file.");

            var leaving = files.Skip(1).Select(f => new HomeVideoToAdd(f.Id, HomeVideoNames.Title(f.File.Path), HomeVideoNames.Date(f.File.Path))).ToList();
            var added = await repository.SplitAsync(mediaItemId, leaving);

            foreach (var id in added.Prepend(mediaItemId))
            {
                taskQueue.QueueRefreshMediaItemMetadata(id, libraryId: libraryId);
                taskQueue.QueueAnalyzeMediaItemContent(id);
            }
            await notifier.NotifyMediaItemUpdatedAsync(mediaItemId);
            await notifier.NotifyLibraryUpdatedAsync(libraryId);
            logger.LogInformation("Split the {Count} files of home video {MediaItemId} into videos of their own; scans keep them apart.", files.Count, mediaItemId);
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    public async Task<Guid> CombineAgainAsync(Guid mediaItemId, CancellationToken cancellationToken = default)
    {
        var libraryId = await LibraryOfAsync(mediaItemId);
        await OneAtATime.WaitAsync(cancellationToken);
        try
        {
            var library = await repository.GetLibraryAsync(libraryId) ?? throw new KeyNotFoundException("Library not found.");
            var chosen = library.Videos.FirstOrDefault(v => v.Id == mediaItemId) ?? throw new KeyNotFoundException("Media item not found.");
            var names = new HomeVideoVersions(library.Folders);
            var apart = library.Videos
                .Where(v => v.IsKeptApart && (v.Id == chosen.Id || AreNamedAlike(v, chosen, names)))
                .Select(v => v.Id)
                .ToList();
            await repository.AllowMergingAsync(apart);
            return (await MergeAsync(libraryId, cancellationToken)).GetValueOrDefault(mediaItemId, mediaItemId);
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    private async Task<Guid> LibraryOfAsync(Guid mediaItemId) =>
        await repository.GetHomeVideoLibraryOfAsync(mediaItemId) ?? throw new KeyNotFoundException("Home video not found.");

    private async Task<IReadOnlyDictionary<Guid, Guid>> MergeAsync(Guid libraryId, CancellationToken cancellationToken)
    {
        var mergedInto = new Dictionary<Guid, Guid>();
        if (await repository.GetLibraryAsync(libraryId) is not { } library) return mergedInto;

        var names = new HomeVideoVersions(library.Folders);
        var sharingAName = library.Videos
            .Where(v => !v.IsKeptApart && !v.IsPlaying && v.Files.Count > 0)
            .GroupBy(v => HomeVideoVersions.FileKey(v.Files[0].Path))
            .Where(g => g.Skip(1).Any());

        foreach (var videos in sharingAName)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var measured = await MeasureAsync(videos.OrderBy(v => v.AddedAt).ThenBy(v => v.Id).ToList(), names, cancellationToken);
            foreach (var versions in VersionsOfOneVideo(measured, names))
            {
                await MergeIntoFirstAsync(versions, mergedInto, cancellationToken);
            }
        }

        if (mergedInto.Count == 0) return mergedInto;

        foreach (var keeperId in mergedInto.Values.Distinct()) await notifier.NotifyMediaItemUpdatedAsync(keeperId);
        await notifier.NotifyLibraryUpdatedAsync(libraryId);
        logger.LogInformation("Merged {Count} home video(s) of library {LibraryId} into the same video in another resolution.", mergedInto.Count, libraryId);
        return mergedInto;
    }

    private async Task MergeIntoFirstAsync(List<HomeVideo> versions, Dictionary<Guid, Guid> mergedInto, CancellationToken cancellationToken)
    {
        var keeper = versions[0];
        var named = versions.SelectMany(v => v.Files).Any(f => HomeVideoNames.Title(f.Path) == keeper.Title);
        var title = named ? HomeVideoVersions.TitleWithoutResolution(keeper.Title) : keeper.Title;
        foreach (var duplicate in versions.Skip(1))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await repository.MergeAsync(keeper.Id, duplicate.Id, title);
            mergedInto[duplicate.Id] = keeper.Id;
        }
    }

    private static IEnumerable<List<HomeVideo>> VersionsOfOneVideo(List<HomeVideo> videos, HomeVideoVersions names)
    {
        var groups = new List<List<HomeVideo>>();
        foreach (var video in videos)
        {
            var group = groups.FirstOrDefault(g => g.All(other => other.Files.All(a => video.Files.All(b => names.AreTheSameVideo(a, b)))));
            if (group == null) groups.Add([video]);
            else group.Add(video);
        }
        return groups.Where(g => g.Count > 1);
    }

    private static bool AreNamedAlike(HomeVideo one, HomeVideo other, HomeVideoVersions names) =>
        one.Files.Any(a => other.Files.Any(b => names.AreNamedAlike(a, b)));

    private async Task<List<HomeVideo>> MeasureAsync(List<HomeVideo> videos, HomeVideoVersions names, CancellationToken cancellationToken)
    {
        var measured = new List<HomeVideo>();
        foreach (var video in videos)
        {
            var hasAVersion = videos.Any(other => other.Id != video.Id && AreNamedAlike(video, other, names));
            if (!hasAVersion) continue;

            var files = new List<HomeVideoFile>();
            foreach (var file in video.Files) files.Add(await MeasureAsync(file, cancellationToken));
            measured.Add(video with { Files = files });
        }
        return measured;
    }

    private async Task<HomeVideoFile> MeasureAsync(HomeVideoFile file, CancellationToken cancellationToken)
    {
        if (file.Length != null) return file;

        var facts = await analyzer.AnalyzeFileAsync(file.Path, cancellationToken);
        if (facts.Duration == null) logger.LogInformation("Couldn't read how long {FilePath} is, so it isn't merged with another version of it yet.", file.Path);
        var tracks = facts.VideoTracks.Select(v => new MediaVideoTrack { StreamIndex = v.StreamIndex, Codec = v.Codec, Width = v.Width, Height = v.Height, IsDefault = v.IsDefault });
        return file with { Length = facts.Duration, PictureHeight = VideoResolution.Height(PartResolution.Of(file.Path, tracks)) };
    }
}
