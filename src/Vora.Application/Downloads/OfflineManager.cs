using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Vora.Application.Artwork.Drawn;
using Vora.Application.Books;
using Vora.Application.Books.Reading;
using Vora.Application.Books.Scanning;
using Vora.Application.Comics;
using Vora.Application.Downloads.Copies;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Users.AccessHours;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Podcasts;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Downloads;

public sealed record OfflineViewer(Guid ProfileId, string? DeviceId, MediaAccessFilter Access, bool IsAdmin, OfflineQuality BestQuality);

public sealed record OfflineFile(string Path, string ContentType, string? Identity, OfflineCopyPick? Copy = null);

public interface IOfflineManager
{
    Task<OfflineCheckVM> CheckAsync(OfflineViewer viewer, bool isAllowed, OfflineCheckRequest request, CancellationToken cancellationToken = default);
    Task<OfflinePreparedVM> PrepareAsync(OfflineViewer viewer, OfflinePrepareRequest request, CancellationToken cancellationToken = default);
    Task<OfflineFile?> OpenFileAsync(string token, CancellationToken cancellationToken = default);
}

public sealed class OfflineManager(
    IOfflineRepository offline,
    IComicRepository comics,
    IEbookOpener opener,
    IOfflinePackages packages,
    IOfflineCopyManager copies,
    IAudioTranscodeService audio,
    ISubtitleExtractionService subtitles,
    IStreamingTokenSigner signer,
    ISystemSettingsRepository settings,
    IProfileHours hours) : IOfflineManager
{
    public const int MostToCheck = 1000;
    public const int MostToPrepare = 50;
    public const string FileIsGone = "The file can't be found. It may have been moved or its drive may be offline.";

    private const string Scope = "offline";
    private const string Route = "/api/downloads/file/";
    private const string FromLibrary = "part";
    private const string FromRecording = "recording";
    private const string FromPackage = "package";
    private const string FromSubtitle = "subtitle";
    private const string FromConversion = "audio";
    private const string FromCopy = "copy";
    private const string ConvertedFormat = "mp3";
    private const int MostDaysOfHours = 90;
    private const string AppleLossless = "alac";
    private const int MusicKbps = 192;
    private const int RetryAfterSeconds = 5;
    private const int RetryCopyAfterSeconds = 15;
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(24);
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(8);

    public async Task<OfflineCheckVM> CheckAsync(OfflineViewer viewer, bool isAllowed, OfflineCheckRequest request, CancellationToken cancellationToken = default)
    {
        var (deviceKey, removeAll) = await KnowDeviceAsync(viewer.DeviceId, request.DeviceKey, cancellationToken);
        var days = (await settings.GetSettingsAsync()).OfflineDays;
        var answer = new OfflineCheckVM
        {
            Allowed = isAllowed,
            RemoveAll = removeAll,
            DeviceKey = deviceKey,
            ValidForSeconds = days > 0 ? (long)TimeSpan.FromDays(days).TotalSeconds : null,
            BestQuality = viewer.BestQuality,
            OpenTimes = hours.OpenTimes(viewer.ProfileId, days > 0 ? Math.Min(days, MostDaysOfHours) : MostDaysOfHours)
        };
        if (isAllowed && !removeAll) answer.Items = await StatesAsync(viewer, request.Items, cancellationToken);
        return answer;
    }

    public async Task<OfflinePreparedVM> PrepareAsync(OfflineViewer viewer, OfflinePrepareRequest request, CancellationToken cancellationToken = default)
    {
        var media = (await offline.LoadAsync(Ids(request.Items, OfflineKind.Media), viewer.Access, cancellationToken)).ToDictionary(m => m.Id);
        var episodes = (await offline.GetEpisodesAsync(Ids(request.Items, OfflineKind.PodcastEpisode), cancellationToken)).ToDictionary(e => e.Id);
        var recordings = (await offline.GetRecordingsAsync(Ids(request.Items, OfflineKind.Recording), cancellationToken)).ToDictionary(r => r.Id);
        var device = viewer.DeviceId is { } deviceId ? await offline.GetDeviceAsync(deviceId, cancellationToken) : null;
        var folder = StreamManager.ResolveTempDirectory(await settings.GetSettingsAsync());
        var work = new Work(viewer, device, folder, Formats(request.AudioFormats), DateTime.UtcNow + LongestWait);

        var answer = new OfflinePreparedVM();
        foreach (var item in request.Items)
        {
            answer.Items.Add(item.Kind switch
            {
                OfflineKind.Media when media.TryGetValue(item.Id, out var shown) && request.OnlyChoices => await ShowChoicesAsync(work, item, shown, cancellationToken),
                OfflineKind.Media when media.TryGetValue(item.Id, out var title) => await PrepareMediaAsync(work, item, title, cancellationToken),
                OfflineKind.PodcastEpisode when episodes.TryGetValue(item.Id, out var episode) => Podcast(item, episode),
                OfflineKind.Recording when recordings.TryGetValue(item.Id, out var recording) && Owns(viewer, recording) => Recording(item, recording),
                _ => new OfflineTitleVM { Kind = item.Kind, Id = item.Id, Status = OfflineStatus.NotFound }
            });
        }
        return answer;
    }

    public async Task<OfflineFile?> OpenFileAsync(string token, CancellationToken cancellationToken = default)
    {
        if (!signer.TryVerify(token, Scope, out var payload)) return null;

        var folder = StreamManager.ResolveTempDirectory(await settings.GetSettingsAsync());
        if (payload.Split('|') is [FromCopy, var copyText, var requestText] && Guid.TryParse(copyText, out var copyId) && Guid.TryParse(requestText, out var requestId))
        {
            return await copies.OpenAsync(copyId, cancellationToken) is { } made ? new OfflineFile(made, OfflineContentTypes.For(made), null, new OfflineCopyPick(copyId, requestId)) : null;
        }

        var path = payload.Split('|') switch
        {
            [FromLibrary, var id] when Guid.TryParse(id, out var partId) => await offline.GetPartPathAsync(partId, cancellationToken),
            [FromRecording, var id] when Guid.TryParse(id, out var recordingId) => (await offline.GetRecordingsAsync([recordingId], cancellationToken)).FirstOrDefault()?.FilePath,
            [FromPackage, var name] => packages.Find(PackageFolder(folder), name),
            [FromSubtitle, var id] when Guid.TryParse(id, out var trackId) => await SubtitleAsync(trackId, folder, cancellationToken),
            [FromConversion, var id, var kbps] when Guid.TryParse(id, out var partId) && int.TryParse(kbps, NumberStyles.None, CultureInfo.InvariantCulture, out var rate)
                && await offline.GetPartPathAsync(partId, cancellationToken) is { } source => await audio.GetTranscodedFileAsync(partId, source, rate, ConvertedFormat, folder, cancellationToken),
            _ => null
        };
        return HasFile(path) ? new OfflineFile(path, OfflineContentTypes.For(path), payload.StartsWith(FromPackage, StringComparison.Ordinal) ? Path.GetFileName(path) : null) : null;
    }

    private async Task<(string? Key, bool RemoveAll)> KnowDeviceAsync(string? deviceId, string? sentKey, CancellationToken cancellationToken)
    {
        if (deviceId == null || await offline.GetDeviceAsync(deviceId, cancellationToken) is not { } device) return (null, !string.IsNullOrEmpty(sentKey));

        var key = device.OfflineKey;
        if (key == null)
        {
            key = Guid.NewGuid().ToString("N");
            await offline.SetOfflineKeyAsync(device.Id, key, cancellationToken);
        }
        return (key, !string.IsNullOrEmpty(sentKey) && sentKey != key);
    }

    private async Task<List<OfflineItemStateVM>> StatesAsync(OfflineViewer viewer, IReadOnlyList<OfflineCheckItem> items, CancellationToken cancellationToken)
    {
        var mediaIds = items.Where(i => i.Kind == OfflineKind.Media).Select(i => i.Id).Distinct().ToList();
        var parts = await offline.GetPartsAsync(mediaIds, cancellationToken);
        var openable = await offline.GetOpenableIdsAsync(mediaIds, viewer.Access, cancellationToken);
        var episodes = (await offline.GetEpisodesAsync(items.Where(i => i.Kind == OfflineKind.PodcastEpisode).Select(i => i.Id).Distinct().ToList(), cancellationToken)).ToDictionary(e => e.Id);
        var recordings = (await offline.GetRecordingsAsync(items.Where(i => i.Kind == OfflineKind.Recording).Select(i => i.Id).Distinct().ToList(), cancellationToken)).ToDictionary(r => r.Id);

        return items.Select(item => new OfflineItemStateVM
        {
            Kind = item.Kind,
            Id = item.Id,
            State = item.Kind switch
            {
                OfflineKind.Media => !parts.TryGetValue(item.Id, out var files) ? OfflineItemState.Gone
                    : !openable.Contains(item.Id) ? OfflineItemState.NotAllowed
                    : OfflineVersions.IsCurrent(item.Version, files) ? OfflineItemState.Ok : OfflineItemState.Newer,
                OfflineKind.PodcastEpisode => !episodes.TryGetValue(item.Id, out var episode) ? OfflineItemState.Gone
                    : item.Version == null || item.Version == OfflineVersions.Hash(episode.AudioUrl) ? OfflineItemState.Ok : OfflineItemState.Newer,
                _ => !recordings.TryGetValue(item.Id, out var recording) ? OfflineItemState.Gone
                    : !Owns(viewer, recording) ? OfflineItemState.NotAllowed
                    : item.Version == null || item.Version == VersionOf(recording) ? OfflineItemState.Ok : OfflineItemState.Newer
            }
        }).ToList();
    }

    private async Task<OfflineTitleVM> ShowChoicesAsync(Work work, OfflinePrepareItem item, MediaItem title, CancellationToken cancellationToken)
    {
        var answer = new OfflineTitleVM { Kind = item.Kind, Id = item.Id, Type = TypeOf(title), Status = OfflineStatus.Choices };
        if (title is not (Movie or Episode)) return answer;

        var versions = VersionsOf(item, title);
        if (versions.Count == 0)
        {
            NotPossible(answer, FileIsGone);
            return answer;
        }

        answer.Choices = await ChoicesAsync(work, versions, work.Viewer.BestQuality, cancellationToken);
        if (answer.Choices.Count == 0)
        {
            var source = OfflineCopyRules.PickSource(versions, work.Viewer.BestQuality);
            NotPossible(answer, (source == null ? null : await copies.WhyNotAsync(source, work.Viewer.BestQuality)) ?? OfflinePackages.CouldNotBeMade);
        }
        return answer;
    }

    private static List<MediaPart> VersionsOf(OfflinePrepareItem item, MediaItem title) =>
        title.MediaParts.Where(p => HasFile(p.FilePath) && (item.VersionId == null || p.Id == item.VersionId)).ToList();

    private async Task<OfflineTitleVM> PrepareMediaAsync(Work work, OfflinePrepareItem item, MediaItem title, CancellationToken cancellationToken)
    {
        var answer = new OfflineTitleVM { Kind = item.Kind, Id = item.Id, Type = TypeOf(title) };
        switch (title)
        {
            case Book { Format: BookFormat.EBook }:
                await PrepareEbookAsync(work, answer, item, title, cancellationToken);
                break;
            case ComicIssue:
                await PrepareComicAsync(work, answer, item, title, cancellationToken);
                break;
            case Book:
                await PrepareAudioAsync(work, answer, title, InOrder(title), AudiobookStreaming.OriginalKbps, cancellationToken);
                break;
            case Track:
                await PrepareAudioAsync(work, answer, title, InOrder(title).Where(p => item.VersionId == null || p.Id == item.VersionId).Take(1).ToList(), MusicKbps, cancellationToken);
                break;
            case Movie or Episode:
                await PrepareVideoAsync(work, answer, item, title, cancellationToken);
                break;
            default:
                answer.Status = OfflineStatus.NotFound;
                return answer;
        }

        if (answer.Status is OfflineStatus.Ready or OfflineStatus.Preparing) AddPictures(answer, title);
        return answer;
    }

    private async Task PrepareEbookAsync(Work work, OfflineTitleVM answer, OfflinePrepareItem item, MediaItem title, CancellationToken cancellationToken)
    {
        var readable = item.VersionId is { } file ? [.. title.MediaParts.Where(p => p.Id == file)] : InOrder(title);
        var pdf = readable.FirstOrDefault(p => HasFile(p.FilePath) && IsPdf(p));
        var opening = item.VersionId is { } wanted
            ? await opener.OpenAsync(title.Id, wanted, cancellationToken) == null ? new EbookOpening(null, EbookOpener.CouldNotBeRead) : new EbookOpening(wanted, null)
            : await opener.FindReadableFileAsync(title.Id, cancellationToken);
        if (opening.FileId is not { } fileId || title.MediaParts.FirstOrDefault(p => p.Id == fileId) is not { } part)
        {
            if (pdf != null)
            {
                await PreparePackageAsync(work, answer, pdf, "pages.zip", OfflineBookPackages.BookPages(title.Id, pdf.Id), cancellationToken);
                return;
            }
            NotPossible(answer, opening.WhyNot ?? EbookOpener.FileIsGone);
            return;
        }
        await PreparePackageAsync(work, answer, part, "book.zip", OfflineBookPackages.Ebook(title.Id, fileId), cancellationToken);
    }

    private async Task PrepareComicAsync(Work work, OfflineTitleVM answer, OfflinePrepareItem item, MediaItem title, CancellationToken cancellationToken)
    {
        var file = (await comics.GetFilesAsync(title.Id, cancellationToken)).FirstOrDefault(f => (item.VersionId == null || f.Id == item.VersionId) && HasFile(f.Path));
        if (file == null || title.MediaParts.FirstOrDefault(p => p.Id == file.Id) is not { } part)
        {
            NotPossible(answer, ComicPageManager.FileIsGone);
            return;
        }
        await PreparePackageAsync(work, answer, part, "comic.zip", OfflineBookPackages.Comic(title.Id, file.Id), cancellationToken);
    }

    private async Task PreparePackageAsync(Work work, OfflineTitleVM answer, MediaPart part, string name, OfflinePackageWriter write, CancellationToken cancellationToken)
    {
        answer.Version = OfflineVersions.Of(PartOf(part));
        var order = new OfflinePackageOrder(PackageFolder(work.Folder), $"{answer.Version}-{OfflineBookPackages.Layout}", work.Viewer.ProfileId, answer.Id);
        var made = await packages.GetAsync(order, write, work.TimeLeft, cancellationToken);
        if (made.IsWorking)
        {
            Preparing(answer, part.FileSizeBytes);
        }
        else if (made.Package is { } package)
        {
            Ready(answer, package.SizeBytes);
            answer.Files.Add(File(OfflineFileRole.Package, name, $"{FromPackage}|{package.FileName}", package.SizeBytes, OfflineContentTypes.Zip));
        }
        else
        {
            NotPossible(answer, made.Problem ?? OfflinePackages.CouldNotBeMade);
        }
    }

    private async Task PrepareAudioAsync(Work work, OfflineTitleVM answer, MediaItem title, IReadOnlyList<MediaPart> parts, int kbps, CancellationToken cancellationToken)
    {
        if (parts.Count == 0 || parts.Any(p => !HasFile(p.FilePath)))
        {
            NotPossible(answer, FileIsGone);
            return;
        }

        answer.Version = title is Book ? OfflineVersions.Of(OfflineVersions.InOrder(parts.Select(PartOf))) : OfflineVersions.Of(PartOf(parts[0]));
        var startsAt = 0d;
        long total = 0;
        var isWaiting = false;
        for (var index = 0; index < parts.Count; index++)
        {
            var part = parts[index];
            var seconds = part.Duration?.TotalSeconds ?? 0;
            var source = new FileInfo(part.FilePath);
            var ending = source.Extension.TrimStart('.').ToLowerInvariant();
            var size = source.Length;
            if (work.Plays(ending) && (!IsAppleLossless(title, part) || work.Plays(AppleLossless)))
            {
                answer.Files.Add(Audio(part, index, ending, $"{FromLibrary}|{part.Id:N}", size, startsAt, seconds));
            }
            else if (await ConvertAsync(work, part, kbps, cancellationToken) is { } converted)
            {
                if (converted.Path == null)
                {
                    answer.Files.Clear();
                    NotPossible(answer, OfflinePackages.CouldNotBeMade);
                    return;
                }
                size = new FileInfo(converted.Path).Length;
                answer.Files.Add(Audio(part, index, ConvertedFormat, string.Create(CultureInfo.InvariantCulture, $"{FromConversion}|{part.Id:N}|{kbps}"), size, startsAt, seconds));
            }
            else
            {
                isWaiting = true;
                size = (long)(seconds * kbps * 1000 / 8);
            }
            total += size;
            startsAt += seconds;
        }

        if (!isWaiting)
        {
            Ready(answer, total);
            return;
        }
        answer.Files.Clear();
        Preparing(answer, total);
    }

    private async Task<Converted?> ConvertAsync(Work work, MediaPart part, int kbps, CancellationToken cancellationToken)
    {
        if (work.TimeLeft <= TimeSpan.Zero) return null;
        try
        {
            return new Converted(await audio.GetTranscodedFileAsync(part.Id, part.FilePath, kbps, ConvertedFormat, work.Folder, cancellationToken).WaitAsync(work.TimeLeft, cancellationToken));
        }
        catch (TimeoutException)
        {
            return null;
        }
    }

    private async Task PrepareVideoAsync(Work work, OfflineTitleVM answer, OfflinePrepareItem item, MediaItem title, CancellationToken cancellationToken)
    {
        var best = work.Viewer.BestQuality;
        var limit = (OfflineQuality)Math.Max((int)item.Quality, (int)best);
        var versions = VersionsOf(item, title);
        if (versions.Count == 0)
        {
            NotPossible(answer, FileIsGone);
            return;
        }

        answer.Choices = await ChoicesAsync(work, versions, best, cancellationToken);
        var (file, problem) = item.Quality == OfflineQuality.Original && Largest(versions, best) is { } original
            ? (original, null)
            : (AsItIs(work, versions, limit), null as string);
        if (file == null && OfflineCopyRules.PickSource(versions, limit) is { } source)
        {
            var copy = await copies.GetAsync(new OfflineCopyOrder(source, title.Id, limit, OfflineVersions.Of(PartOf(source)), work.Viewer.ProfileId, work.Device?.Id), cancellationToken);
            if (copy.Problem == null && copy.Copy is { } made)
            {
                answer.Version = made.SourceVersion;
                if (!copy.IsReady)
                {
                    Preparing(answer, made.EstimatedBytes);
                    answer.Progress = copy.Progress;
                    answer.RetryAfterSeconds = RetryCopyAfterSeconds;
                    return;
                }
                AddVideo(answer, source, $"{FromCopy}|{made.Id:N}|{copy.RequestId:N}", OfflineCopyFiles.Extension, made.SizeBytes ?? made.EstimatedBytes);
                AddSubtitles(answer, source, withEmbedded: true);
                return;
            }
            problem = copy.Problem;
        }

        file ??= Largest(versions, limit);
        if (file == null)
        {
            NotPossible(answer, problem ?? OfflinePackages.CouldNotBeMade);
            return;
        }

        answer.Version = OfflineVersions.Of(PartOf(file));
        AddVideo(answer, file, $"{FromLibrary}|{file.Id:N}", Path.GetExtension(file.FilePath).ToLowerInvariant(), SizeOf(file));
        AddSubtitles(answer, file, withEmbedded: false);
    }

    private async Task<List<OfflineChoiceVM>> ChoicesAsync(Work work, List<MediaPart> versions, OfflineQuality best, CancellationToken cancellationToken)
    {
        var choices = new List<OfflineChoiceVM>();
        var offered = new HashSet<Guid>();
        if (Largest(versions, best) is { } original)
        {
            offered.Add(original.Id);
            choices.Add(new OfflineChoiceVM { Quality = OfflineQuality.Original, SizeBytes = SizeOf(original), PlaysHere = PlaysOn(work.Device, original) });
        }

        foreach (var quality in new[] { OfflineQuality.P1080, OfflineQuality.P720 }.Where(q => q >= best))
        {
            if (AsItIs(work, versions, quality) is { } file)
            {
                if (offered.Add(file.Id)) choices.Add(new OfflineChoiceVM { Quality = quality, SizeBytes = SizeOf(file), PlaysHere = PlaysOn(work.Device, file) });
            }
            else if (OfflineCopyRules.PickSource(versions, quality) is { } source && await copies.WhyNotAsync(source, quality) == null)
            {
                var made = (await copies.FindAsync(source.Id, quality, OfflineVersions.Of(PartOf(source)), cancellationToken))?.SizeBytes;
                choices.Add(new OfflineChoiceVM { Quality = quality, SizeBytes = made ?? OfflineCopyRules.EstimateBytes(source, quality), IsEstimate = made == null, PlaysHere = PlaysCopies(work.Device) });
            }
        }
        return choices;
    }

    private static MediaPart? Largest(IEnumerable<MediaPart> versions, OfflineQuality limit) =>
        versions.Where(p => OfflineCopyRules.FitsPicture(p, limit)).OrderByDescending(PixelsOf).ThenByDescending(p => p.OverallBitrate).ThenBy(p => p.Id).FirstOrDefault();

    private static MediaPart? AsItIs(Work work, IEnumerable<MediaPart> versions, OfflineQuality quality) =>
        Largest(versions.Where(p => OfflineCopyRules.IsLight(p, quality) && PlaysOn(work.Device, p) != false), quality);

    private void AddVideo(OfflineTitleVM answer, MediaPart part, string payload, string ending, long size)
    {
        Ready(answer, size);
        var name = $"video{ending}";
        var video = File(OfflineFileRole.Video, name, payload, size, OfflineContentTypes.For(name));
        video.PartIndex = 0;
        video.StartSeconds = 0;
        video.DurationSeconds = part.Duration?.TotalSeconds;
        answer.Files.Add(video);
    }

    private void AddSubtitles(OfflineTitleVM answer, MediaPart part, bool withEmbedded)
    {
        var tracks = part.SubtitleTracks.Where(t => t.ExternalFilePath != null && HasFile(t.ExternalFilePath));
        if (withEmbedded) tracks = tracks.Concat(OfflineCopyRules.EmbeddedText(part));
        foreach (var track in tracks.OrderBy(t => t.Language).ThenBy(t => t.Id))
        {
            var isPicture = BestPathDecisionManager.IsImageSubtitleCodec(track.Codec);
            var name = $"subtitle-{track.Id:N}{(isPicture ? Path.GetExtension(track.ExternalFilePath) : ".vtt")}";
            var subtitle = File(OfflineFileRole.Subtitle, name, $"{FromSubtitle}|{track.Id:N}", null, OfflineContentTypes.For(name));
            subtitle.Language = track.Language;
            subtitle.Label = track.Title;
            subtitle.IsForced = track.IsForced;
            subtitle.IsHearingImpaired = track.IsHearingImpaired;
            answer.Files.Add(subtitle);
        }
    }

    private async Task<string?> SubtitleAsync(Guid trackId, string folder, CancellationToken cancellationToken)
    {
        if (await offline.GetSubtitleAsync(trackId, cancellationToken) is not { } track) return null;
        return BestPathDecisionManager.IsImageSubtitleCodec(track.Codec)
            ? track.FilePath
            : await subtitles.GetOrExtractWebVttAsync(
                track.FilePath is { } file ? SubtitleSource.External(track.VideoPath, file) : SubtitleSource.Embedded(track.VideoPath, track.StreamIndex, track.Ordinal), folder, track.PartId, track.Id, cancellationToken);
    }

    private static OfflineTitleVM Podcast(OfflinePrepareItem item, PodcastEpisode episode)
    {
        var answer = new OfflineTitleVM
        {
            Kind = item.Kind,
            Id = item.Id,
            Type = nameof(OfflineKind.PodcastEpisode),
            Status = OfflineStatus.Ready,
            Version = OfflineVersions.Hash(episode.AudioUrl),
            IsEstimate = true
        };
        answer.Files.Add(new OfflineFileVM { Role = OfflineFileRole.Audio, Name = "episode", Url = episode.AudioUrl, PartIndex = 0, StartSeconds = 0, DurationSeconds = episode.DurationSeconds });
        AddPicture(answer, OfflineFileRole.Cover, episode.ArtworkUrl ?? episode.Show.ArtworkUrl);
        return answer;
    }

    private OfflineTitleVM Recording(OfflinePrepareItem item, OfflineRecording recording)
    {
        var answer = new OfflineTitleVM { Kind = item.Kind, Id = item.Id, Type = nameof(OfflineKind.Recording) };
        if (!HasFile(recording.FilePath))
        {
            NotPossible(answer, FileIsGone);
            return answer;
        }

        var size = new FileInfo(recording.FilePath).Length;
        answer.Version = VersionOf(recording);
        Ready(answer, size);
        var video = File(OfflineFileRole.Video, $"video{Path.GetExtension(recording.FilePath).ToLowerInvariant()}", $"{FromRecording}|{recording.Id:N}", size, OfflineContentTypes.For(recording.FilePath));
        video.PartIndex = 0;
        video.StartSeconds = 0;
        answer.Files.Add(video);
        return answer;
    }

    private OfflineFileVM Audio(MediaPart part, int index, string ending, string payload, long size, double startsAt, double seconds)
    {
        var name = string.Create(CultureInfo.InvariantCulture, $"part-{index:000}.{ending}");
        var file = File(OfflineFileRole.Audio, name, payload, size, OfflineContentTypes.For(name));
        file.PartIndex = index;
        file.StartSeconds = startsAt;
        file.DurationSeconds = part.Duration == null ? null : seconds;
        return file;
    }

    private OfflineFileVM File(OfflineFileRole role, string name, string payload, long? size, string contentType) =>
        new() { Role = role, Name = name, Url = Route + signer.Sign(Scope, payload, Ttl), SizeBytes = size, ContentType = contentType };

    private static void AddPictures(OfflineTitleVM answer, MediaItem title)
    {
        AddPicture(answer, OfflineFileRole.Cover, title.PosterUrl ?? (title is Book or ComicIssue ? DrawnCoverAddress.For(title.Id, title.Title) : null));
        if (answer.Files.Any(f => f.Role == OfflineFileRole.Video)) AddPicture(answer, OfflineFileRole.Backdrop, title.BackgroundUrl);
    }

    private static void AddPicture(OfflineTitleVM answer, OfflineFileRole role, string? address)
    {
        if (!string.IsNullOrWhiteSpace(address)) answer.Files.Add(new OfflineFileVM { Role = role, Name = role.ToString().ToLowerInvariant(), Url = address });
    }

    private static void Ready(OfflineTitleVM answer, long size)
    {
        answer.Status = OfflineStatus.Ready;
        answer.TotalBytes = size;
    }

    private static void Preparing(OfflineTitleVM answer, long? size)
    {
        answer.Status = OfflineStatus.Preparing;
        answer.TotalBytes = size;
        answer.IsEstimate = true;
        answer.RetryAfterSeconds = RetryAfterSeconds;
    }

    private static void NotPossible(OfflineTitleVM answer, string problem)
    {
        answer.Status = OfflineStatus.NotPossible;
        answer.Problem = problem;
    }

    private static bool Owns(OfflineViewer viewer, OfflineRecording recording) => viewer.IsAdmin || recording.ProfileId == viewer.ProfileId;

    private static string VersionOf(OfflineRecording recording) => OfflineVersions.Of(new OfflinePart(recording.Id, recording.SizeBytes));

    private static OfflinePart PartOf(MediaPart part) => new(part.Id, part.FileSizeBytes);

    private static List<MediaPart> InOrder(MediaItem title) => title.MediaParts.OrderBy(p => p.PartNumber).ThenBy(p => p.Id).ToList();

    private static string TypeOf(MediaItem title) => title is Book book ? book.Format.ToString() : title.GetType().Name;

    private static bool IsAppleLossless(MediaItem title, MediaPart part) =>
        part.AudioTracks.Any(track => track.Codec == AppleLossless) || title is Track { AudioCodec: AppleLossless };

    private static bool IsPdf(MediaPart part) => Path.GetExtension(part.FilePath).Equals($".{EbookFormats.Pdf}", StringComparison.OrdinalIgnoreCase);

    private static string PackageFolder(string folder) => Path.Combine(folder, OfflinePackages.FolderName);

    private static List<Guid> Ids(IEnumerable<OfflinePrepareItem> items, OfflineKind kind) => items.Where(i => i.Kind == kind).Select(i => i.Id).Distinct().ToList();

    private static HashSet<string>? Formats(List<string>? formats) =>
        formats == null ? null : formats.Select(f => f.Trim().TrimStart('.').ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);

    private static long SizeOf(MediaPart part) => part.FileSizeBytes ?? new FileInfo(part.FilePath).Length;

    private static long PixelsOf(MediaPart part) =>
        CoverImageTracks.MainVideoTrack(part.VideoTracks) is { Width: { } width, Height: { } height } ? (long)width * height : 0;

    private static bool? PlaysOn(ClientDevice? device, MediaPart part)
    {
        if (device is null || device.SupportedVideoCodecs.Count == 0 || device.SupportedContainers.Count == 0) return null;
        var codec = CoverImageTracks.MainVideoTrack(part.VideoTracks)?.Codec;
        if (codec == null || part.Container == null) return null;
        return device.SupportedVideoCodecs.Contains(codec, StringComparer.OrdinalIgnoreCase)
            && part.Container.Split(',').Any(container => device.SupportedContainers.Contains(container.Trim(), StringComparer.OrdinalIgnoreCase));
    }

    private static bool? PlaysCopies(ClientDevice? device) =>
        device is null || device.SupportedVideoCodecs.Count == 0 || device.SupportedContainers.Count == 0
            ? null
            : device.SupportedVideoCodecs.Contains("h264", StringComparer.OrdinalIgnoreCase) && device.SupportedContainers.Contains("mp4", StringComparer.OrdinalIgnoreCase);

    private static bool HasFile([NotNullWhen(true)] string? path) => !string.IsNullOrWhiteSpace(path) && System.IO.File.Exists(path);

    private sealed record Converted(string? Path);

    private sealed record Work(OfflineViewer Viewer, ClientDevice? Device, string Folder, HashSet<string>? Formats, DateTime Until)
    {
        public TimeSpan TimeLeft => Until - DateTime.UtcNow is { Ticks: > 0 } left ? left : TimeSpan.Zero;
        public bool Plays(string ending) => Formats == null || Formats.Contains(ending);
    }
}
