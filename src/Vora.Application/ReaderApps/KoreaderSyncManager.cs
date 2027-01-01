using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vora.Application.Books.Stats;
using Vora.Application.Books;
using Vora.Application.Books.Activity;
using Vora.Application.Books.Files;
using Vora.Application.Books.Reading;
using Vora.Application.Books.Scanning;
using Vora.Application.Comics;
using Vora.Application.Logging;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Domain.Entities.ReaderApps;

namespace Vora.Application.ReaderApps;

public class KoreaderPlaceDto
{
    [JsonPropertyName("document")]
    public string? Document { get; set; }

    [JsonPropertyName("progress")]
    public string? Progress { get; set; }

    [JsonPropertyName("percentage")]
    public double? Percentage { get; set; }

    [JsonPropertyName("device")]
    public string? Device { get; set; }

    [JsonPropertyName("device_id")]
    public string? DeviceId { get; set; }
}

public class KoreaderPlaceVM
{
    [JsonPropertyName("document"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Document { get; set; }

    [JsonPropertyName("progress"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Progress { get; set; }

    [JsonPropertyName("percentage"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Percentage { get; set; }

    [JsonPropertyName("device"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Device { get; set; }

    [JsonPropertyName("device_id"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DeviceId { get; set; }

    [JsonPropertyName("timestamp"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Timestamp { get; set; }
}

public interface IKoreaderSyncManager
{
    Task<KoreaderPlaceVM> GetPlaceAsync(Guid profileId, string document, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<KoreaderPlaceVM?> SavePlaceAsync(Guid profileId, KoreaderPlaceDto place, MediaAccessFilter access, CancellationToken cancellationToken = default);
}

public sealed partial class KoreaderSyncManager(
    IReaderAppRepository repository,
    IReaderAppFiles files,
    IReadingManager books,
    IComicReadingManager comics,
    IEbookShelf shelf,
    IOptions<StoragePathsOptions> paths,
    TimeProvider clock,
    IReadingActivity activity,
    ILogger<KoreaderSyncManager> logger) : IKoreaderSyncManager
{
    public const int LongestProgress = 2000;
    public const int LongestDevice = 128;
    public const int LongestDeviceId = 64;

    private const string Vora = "Vora";
    private const string AppName = "KOReader";

    public async Task<KoreaderPlaceVM> GetPlaceAsync(Guid profileId, string document, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var known = document.ToLowerInvariant();
        if (!Document().IsMatch(known)) return new KoreaderPlaceVM();

        var saved = await repository.GetPlaceAsync(profileId, known, cancellationToken);
        var newer = await files.FindAsync(known, access, cancellationToken) is { } file
            ? file.IsComic
                ? await ComicPlaceAsync(profileId, file, saved?.UpdatedAt, access, cancellationToken)
                : await BookPlaceAsync(profileId, file, saved?.UpdatedAt, access, cancellationToken)
            : null;
        if (newer != null)
        {
            newer.Document = known;
            newer.DeviceId = Vora;
            return newer;
        }
        return saved == null ? new KoreaderPlaceVM() : new KoreaderPlaceVM
        {
            Document = known,
            Progress = saved.Progress,
            Percentage = saved.Percentage,
            Device = saved.Device,
            DeviceId = saved.DeviceId,
            Timestamp = Seconds(saved.UpdatedAt)
        };
    }

    public async Task<KoreaderPlaceVM?> SavePlaceAsync(Guid profileId, KoreaderPlaceDto place, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var document = place.Document?.ToLowerInvariant() ?? string.Empty;
        if (!Document().IsMatch(document)
            || place.Percentage is not { } percentage || !double.IsFinite(percentage)
            || place.Progress is not { Length: > 0 and <= LongestProgress } progress
            || string.IsNullOrWhiteSpace(place.Device))
        {
            return null;
        }

        percentage = Math.Clamp(percentage, 0, 1);
        var device = Shortened(place.Device.Trim(), LongestDevice);
        var reader = new ReadingDevice(place.DeviceId, AppName, device);
        if (await files.FindAsync(document, access, cancellationToken) is { } file)
        {
            if (file.IsComic)
            {
                if (int.TryParse(progress, CultureInfo.InvariantCulture, out var page) && page >= 1)
                {
                    if (await comics.SavePlaceAsync(profileId, file.ItemId, new ComicPlaceUpdate(page - 1, device), access, cancellationToken) != null)
                    {
                        activity.Note(new ReadingMoment { ProfileId = profileId, ItemId = file.ItemId, Kind = ReadingKind.Comic, Device = reader, Progress = percentage, PageIndex = page - 1 });
                    }
                }
            }
            else if (file.Container == EbookFormats.Pdf)
            {
                if (int.TryParse(progress, CultureInfo.InvariantCulture, out var page) && page >= 1)
                {
                    var locator = BookPagePlaces.LocatorFor(page - 1, percentage);
                    if (await books.SavePlaceAsync(profileId, file.ItemId, new ReadingUpdate(locator, percentage, device), access, cancellationToken) != null)
                    {
                        activity.Note(new ReadingMoment { ProfileId = profileId, ItemId = file.ItemId, Kind = ReadingKind.EBook, Device = reader, Progress = percentage, Place = EbookPlaceSummary.Of(locator) });
                    }
                }
            }
            else if (await FromBookAsync(file, book => KoreaderPlaces.PlaceIn(book, progress, percentage), cancellationToken) is { } found
                && await books.SavePlaceAsync(profileId, file.ItemId, new ReadingUpdate(found.Locator, found.Progress, device), access, cancellationToken) != null)
            {
                activity.Note(new ReadingMoment { ProfileId = profileId, ItemId = file.ItemId, Kind = ReadingKind.EBook, Device = reader, Progress = found.Progress, Place = EbookPlaceSummary.Of(found.Locator) });
            }
        }

        var now = clock.GetUtcNow().UtcDateTime;
        await repository.SavePlaceAsync(new ReaderAppPlace
        {
            ProfileId = profileId,
            Document = document,
            Progress = progress,
            Percentage = percentage,
            Device = device,
            DeviceId = place.DeviceId is { } id ? Shortened(id, LongestDeviceId) : null,
            UpdatedAt = now
        }, cancellationToken);
        return new KoreaderPlaceVM { Document = document, Timestamp = Seconds(now) };
    }

    private async Task<KoreaderPlaceVM?> ComicPlaceAsync(Guid profileId, RecognisedFile file, DateTime? since, MediaAccessFilter access, CancellationToken cancellationToken)
    {
        if (await comics.GetStateAsync(profileId, file.ItemId, access, cancellationToken) is not { LastReadAt: { } readAt } state || readAt <= since) return null;
        return new KoreaderPlaceVM
        {
            Progress = (state.PageIndex + 1).ToString(CultureInfo.InvariantCulture),
            Percentage = state.Progress,
            Device = state.DeviceName ?? Vora,
            Timestamp = Seconds(readAt)
        };
    }

    private async Task<KoreaderPlaceVM?> BookPlaceAsync(Guid profileId, RecognisedFile file, DateTime? since, MediaAccessFilter access, CancellationToken cancellationToken)
    {
        if (file.Container is not ("epub" or EbookFormats.Pdf)) return null;
        if (await books.GetStateAsync(profileId, file.ItemId, access, cancellationToken) is not { LastListenedAt: { } readAt, Locator: { } locator } state || readAt <= since) return null;
        var pointer = file.Container == EbookFormats.Pdf
            ? (BookPagePlaces.PageIn(locator) + 1)?.ToString(CultureInfo.InvariantCulture)
            : await FromBookAsync(file, book => KoreaderPlaces.PointerTo(book, locator), cancellationToken);
        if (pointer == null) return null;
        return new KoreaderPlaceVM
        {
            Progress = pointer,
            Percentage = state.Progress,
            Device = state.DeviceName ?? Vora,
            Timestamp = Seconds(readAt)
        };
    }

    private async Task<T?> FromBookAsync<T>(RecognisedFile file, Func<Ebook, T?> find, CancellationToken cancellationToken) where T : class
    {
        using var inBook = logger.BeginScope(new LogSubject { Item = Path.GetFileName(file.Path), ItemId = file.ItemId, Job = ReadingJobs.ReaderApp });
        try
        {
            return await Task.Run(() => find(shelf.Open(file.Path, StorageRoots.ConvertedBooks(paths.Value), cancellationToken)), cancellationToken);
        }
        catch (Exception ex) when (ex is BookFileException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not open {FilePath} to follow a reading app's place: {Reason}", file.Path, ex.Message);
            return null;
        }
    }

    private static long Seconds(DateTime time) => new DateTimeOffset(DateTime.SpecifyKind(time, DateTimeKind.Utc)).ToUnixTimeSeconds();

    private static string Shortened(string text, int length) => text.Length <= length ? text : text[..length];

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex Document();
}
