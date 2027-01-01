using System.Globalization;
using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Vora.Application.Books.Files;
using Vora.Application.Books.Reading;
using Vora.Application.Comics;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Media;
using Vora.Application.Serialization;
using Vora.Domain.Enums;

namespace Vora.Application.Downloads;

public static class OfflineBookPackages
{
    public const int Layout = 1;
    private static readonly DateTimeOffset EntryTime = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTime NeverExpires = new(9999, 12, 31, 0, 0, 0, DateTimeKind.Utc);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(), new UtcDateTimeConverter() }
    };

    public static OfflinePackageWriter Ebook(Guid bookId, Guid fileId) => async (services, package, cancellationToken) =>
    {
        var opener = services.GetRequiredService<IEbookOpener>();
        if (await opener.OpenAsync(bookId, fileId, cancellationToken) is not { } book) throw new BookFileException(BookFileProblem.Damaged, EbookOpener.CouldNotBeRead);

        await AddJsonAsync(package, "manifest.json", book.Manifest.WithoutNarration(), cancellationToken);
        await AddJsonAsync(package, "positions.json", book.Positions, cancellationToken);
        var narration = book.NarrationAudio.ToHashSet(StringComparer.Ordinal);
        foreach (var path in book.Files.Where(path => !narration.Contains(path)))
        {
            if (await opener.ReadAsync(book, path, cancellationToken: cancellationToken) is not { } content) continue;
            await AddAsync(package, $"content/{path}", content.Content, content.ContentType.StartsWith("text/", StringComparison.Ordinal) || content.ContentType.EndsWith("xml", StringComparison.Ordinal), cancellationToken);
        }
    };

    public static OfflinePackageWriter Comic(Guid issueId, Guid fileId) => async (services, package, cancellationToken) =>
    {
        var manager = services.GetRequiredService<IComicPageManager>();
        var answer = await manager.GetPagesAsync(issueId, fileId, largestSide: null, startPage: 0, MediaAccessFilter.Everything, canReadAloud: false, cancellationToken);
        if (answer.Pages is not { } comic) throw new BookFileException(BookFileProblem.Damaged, answer.WhyNot ?? ComicPageManager.CouldNotBeRead);

        var rightToLeft = comic.Direction == ComicDirection.RightToLeft;
        var panels = new SortedDictionary<int, ComicPanelsVM>();
        foreach (var page in comic.Pages)
        {
            var (token, width) = Parse(page.LargeUrl);
            if (page.PanelsUrl != null && await manager.GetPanelsAsync(token, page.Index, rightToLeft, cancellationToken) is { } found) panels[page.Index] = found;

            using var picture = await manager.OpenPageAsync(token, page.Index, width, piece: null, cancellationToken);
            page.SmallUrl = page.MediumUrl = page.LargeUrl = await AddPageAsync(package, page.Index, picture, cancellationToken);
            page.PieceUrls = [];
            page.PanelsUrl = null;
            page.TextUrl = null;
        }

        comic.ExpiresAt = NeverExpires;
        await AddJsonAsync(package, "pages.json", comic, cancellationToken);
        await AddJsonAsync(package, "panels.json", panels, cancellationToken);
    };

    public static OfflinePackageWriter BookPages(Guid bookId, Guid fileId) => async (services, package, cancellationToken) =>
    {
        var manager = services.GetRequiredService<IBookPageManager>();
        var answer = await manager.GetPagesAsync(bookId, fileId, largestSide: null, state: null, MediaAccessFilter.Everything, cancellationToken);
        if (answer.Pages is not { } book) throw new BookFileException(BookFileProblem.Damaged, answer.WhyNot ?? EbookOpener.CouldNotBeRead);

        foreach (var page in book.Pages)
        {
            var (token, width) = Parse(page.LargeUrl);
            using var picture = await manager.OpenPageAsync(token, page.Index, width, cancellationToken);
            page.SmallUrl = page.MediumUrl = page.LargeUrl = page.ZoomUrl = await AddPageAsync(package, page.Index, picture, cancellationToken);
        }

        book.ExpiresAt = NeverExpires;
        await AddJsonAsync(package, "pages.json", book, cancellationToken);
    };

    private static async Task<string> AddPageAsync(ZipArchive package, int index, ComicPageImage? picture, CancellationToken cancellationToken)
    {
        if (picture == null) return string.Empty;

        var name = string.Create(CultureInfo.InvariantCulture, $"pages/{index:0000}{EndingOf(picture.MediaType)}");
        await using var entry = Create(package, name, CompressionLevel.NoCompression).Open();
        await picture.Content.CopyToAsync(entry, cancellationToken);
        return name;
    }

    private static (string Token, int? Width) Parse(string address)
    {
        var token = address.Split('/')[4];
        var at = address.LastIndexOf("?w=", StringComparison.Ordinal);
        return (token, at >= 0 && int.TryParse(address.AsSpan(at + 3), NumberStyles.None, CultureInfo.InvariantCulture, out var width) ? width : null);
    }

    private static string EndingOf(string mediaType) => mediaType switch
    {
        "image/png" => ".png",
        "image/webp" => ".webp",
        "image/gif" => ".gif",
        "image/avif" => ".avif",
        "image/jxl" => ".jxl",
        "image/bmp" => ".bmp",
        _ => ".jpg"
    };

    private static Task AddJsonAsync<T>(ZipArchive package, string name, T value, CancellationToken cancellationToken) =>
        AddAsync(package, name, JsonSerializer.SerializeToUtf8Bytes(value, Json), compress: true, cancellationToken);

    private static async Task AddAsync(ZipArchive package, string name, byte[] content, bool compress, CancellationToken cancellationToken)
    {
        await using var entry = Create(package, name, compress ? CompressionLevel.Optimal : CompressionLevel.NoCompression).Open();
        await entry.WriteAsync(content, cancellationToken);
    }

    private static ZipArchiveEntry Create(ZipArchive package, string name, CompressionLevel compression)
    {
        var entry = package.CreateEntry(name, compression);
        entry.LastWriteTime = EntryTime;
        return entry;
    }
}
