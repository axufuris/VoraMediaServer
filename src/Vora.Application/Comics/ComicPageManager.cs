using System.Globalization;
using Microsoft.Extensions.Logging;
using Vora.Application.Books.Files;
using Vora.Application.Comics.Panels;
using Vora.Application.Comics.Text;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Logging;
using Vora.Application.Media;
using Vora.Application.Streaming;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Enums;

namespace Vora.Application.Comics;

public sealed record ComicPagesAnswer(ComicPagesVM? Pages, string? WhyNot);

public sealed record ComicPiece(int Index, int Of);

public interface IComicPageManager
{
    Task<ComicPagesAnswer> GetPagesAsync(Guid issueId, Guid? versionId, int? largestSide, int startPage, MediaAccessFilter access, bool canReadAloud, CancellationToken cancellationToken = default);
    Task<ComicPanelsVM?> GetPanelsAsync(string token, int index, bool rightToLeft, CancellationToken cancellationToken = default);
    Task<ComicTextsVM?> GetTextAsync(string token, int index, bool rightToLeft, CancellationToken cancellationToken = default);
    Task<ComicPageImage?> OpenPageAsync(string token, int index, int? width, ComicPiece? piece, CancellationToken cancellationToken = default);
}

public sealed class ComicPageManager(IComicRepository comics, IComicReader reader, IComicPanels panels, IComicTexts texts, IComicTextRepository textReads, IComicPageEditRepository edits, IStreamingTokenSigner signer, ILogger<ComicPageManager> logger) : IComicPageManager
{
    public const string FileIsGone = "The comic's file can't be found. It may have been moved or its drive may be offline.";
    public const string CouldNotBeRead = "The comic's file could not be read.";
    public const int MostPieces = 64;

    private const string Scope = "comic";
    private const string WithText = "text";
    private const int StripWidth = 1200;
    private const double StripShape = 3;
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(24);

    public async Task<ComicPagesAnswer> GetPagesAsync(Guid issueId, Guid? versionId, int? largestSide, int startPage, MediaAccessFilter access, bool canReadAloud, CancellationToken cancellationToken = default)
    {
        if (await comics.GetFactsAsync(issueId, access, cancellationToken) is not { } comic) return new ComicPagesAnswer(null, null);

        string? whyNot = null;
        foreach (var file in (await comics.GetFilesAsync(issueId, cancellationToken)).Where(f => versionId == null || f.Id == versionId))
        {
            if (!File.Exists(file.Path)) continue;
            using var inComic = logger.BeginScope(About(issueId, file.Path, ReadingJobs.Reading));
            try
            {
                var pages = await reader.GetPagesAsync(file.Path, cancellationToken);
                var credits = ComicCreditsPage.IndexIn(pages);
                var corrected = await edits.ListAsync(issueId, cancellationToken);
                var rightToLeft = comic.Direction == ComicDirection.RightToLeft;
                var side = largestSide is { } limit ? Math.Max(limit, ComicPageWidths.SmallestSide) : int.MaxValue;
                var hasText = canReadAloud && texts.AreOffered;
                var root = $"/api/comics/pages/{signer.Sign(Scope, hasText ? $"{issueId:N}|{file.Id:N}|{WithText}" : $"{issueId:N}|{file.Id:N}", Ttl)}";
                return new ComicPagesAnswer(new ComicPagesVM
                {
                    IssueId = issueId,
                    VersionId = file.Id,
                    Direction = comic.Direction,
                    StartPage = Math.Clamp(startPage, 0, Math.Max(0, pages.Count - 1)),
                    ExpiresAt = DateTime.UtcNow.Add(Ttl),
                    Pages = pages.Select(page => Describe(page, root, side, page.Index == credits, page.Index == 0 && pages.Count > 1, rightToLeft, hasText, ComicPageEditor.For(page, corrected))).ToList()
                }, null);
            }
            catch (BookFileException ex)
            {
                logger.LogWarning("Could not open {FilePath} for reading: {Reason}", file.Path, ex.Message);
                whyNot ??= ex.Message;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "Could not open {FilePath} for reading.", file.Path);
                whyNot ??= CouldNotBeRead;
            }
        }
        return new ComicPagesAnswer(null, whyNot ?? FileIsGone);
    }

    public async Task<ComicPageImage?> OpenPageAsync(string token, int index, int? width, ComicPiece? piece, CancellationToken cancellationToken = default)
    {
        if (piece is { } wanted && (wanted.Of is < 1 or > MostPieces || wanted.Index < 0 || wanted.Index >= wanted.Of)) return null;
        if (await FileForAsync(token, index, cancellationToken) is not { } part) return null;

        using var inComic = logger.BeginScope(About(part.IssueId, part.Path, ReadingJobs.Reading));
        try
        {
            var page = await reader.GetPageAsync(part.Path, index, width, cancellationToken: cancellationToken);
            return page == null || piece is null or { Of: 1 } ? page : await CutAsync(page, piece, cancellationToken);
        }
        catch (Exception ex) when (ex is BookFileException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not read page {Page} of {FilePath}: {Reason}", index + 1, part.Path, ex.Message);
            return null;
        }
    }

    public async Task<ComicPanelsVM?> GetPanelsAsync(string token, int index, bool rightToLeft, CancellationToken cancellationToken = default)
    {
        if (await FileForAsync(token, index, cancellationToken) is not { } part) return null;

        using var inComic = logger.BeginScope(About(part.IssueId, part.Path, ReadingJobs.Panels));
        try
        {
            if ((await reader.GetPagesAsync(part.Path, cancellationToken)).ElementAtOrDefault(index) is not { } page) return null;
            var (shown, isEdited) = await PanelsOnAsync(part.IssueId, part.Path, page, rightToLeft, cancellationToken);
            return new ComicPanelsVM
            {
                Panels = shown.Select(panel => new ComicPanelVM { Left = panel.Left, Top = panel.Top, Width = panel.Width, Height = panel.Height }).ToList(),
                IsEdited = isEdited
            };
        }
        catch (Exception ex) when (ex is BookFileException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not find the panels on page {Page} of {FilePath}: {Reason}", index + 1, part.Path, ex.Message);
            return null;
        }
    }

    public async Task<ComicTextsVM?> GetTextAsync(string token, int index, bool rightToLeft, CancellationToken cancellationToken = default)
    {
        if (!texts.AreOffered || await FileForAsync(token, index, cancellationToken) is not { HasText: true } part) return null;

        using var inComic = logger.BeginScope(About(part.IssueId, part.Path, ReadingJobs.Text));
        try
        {
            var pages = await reader.GetPagesAsync(part.Path, cancellationToken);
            if (pages.ElementAtOrDefault(index) is not { } page) return null;
            var found = await texts.FindAsync(part.Path, index, cancellationToken);
            if (found.IsNew) await CountAsync(part.FileId, part.Path, pages, cancellationToken);
            var (shown, _) = await PanelsOnAsync(part.IssueId, part.Path, page, rightToLeft, cancellationToken);
            var regions = ComicTextLayout.InOrder(found.Regions, shown, rightToLeft, page.IsDoublePage);
            return new ComicTextsVM
            {
                Regions = regions.Select(region => new ComicTextRegionVM
                {
                    Kind = region.Kind,
                    Left = region.Place.Left,
                    Top = region.Place.Top,
                    Width = region.Place.Width,
                    Height = region.Place.Height,
                    Text = region.Text,
                    Panel = region.Panel
                }).ToList()
            };
        }
        catch (Exception ex) when (ex is BookFileException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not read the text on page {Page} of {FilePath}: {Reason}", index + 1, part.Path, ex.Message);
            return null;
        }
    }

    private async Task CountAsync(Guid fileId, string path, IReadOnlyList<ComicPage> pages, CancellationToken cancellationToken)
    {
        var progress = await texts.GetProgressAsync(path, pages, cancellationToken);
        await textReads.SaveAsync(new ComicTextRead
        {
            MediaPartId = fileId,
            Fingerprint = progress.Fingerprint,
            Version = ComicTextStore.Version,
            PagesRead = progress.PagesRead,
            Pages = progress.Pages
        }, cancellationToken: cancellationToken);
    }

    private static LogSubject About(Guid issueId, string path, string job) => new() { Item = Path.GetFileName(path), ItemId = issueId, Job = job };

    private async Task<(IReadOnlyList<ComicPanel> Panels, bool IsEdited)> PanelsOnAsync(Guid issueId, string path, ComicPage page, bool rightToLeft, CancellationToken cancellationToken)
    {
        if (ComicPageEditor.For(page, await edits.ListAsync(issueId, cancellationToken))?.Panels is { } byHand) return (byHand, true);
        var found = IsStrip(page) ? [] : await panels.FindAsync(path, page.Index, cancellationToken);
        return (ComicPanelOrder.Sort(found, rightToLeft, page.IsDoublePage), false);
    }

    private async Task<(Guid IssueId, Guid FileId, string Path, bool HasText)?> FileForAsync(string token, int index, CancellationToken cancellationToken)
    {
        if (index < 0
            || !signer.TryVerify(token, Scope, out var payload)
            || payload.Split('|') is not [var issue, var file, .. var rest]
            || !Guid.TryParse(issue, out var issueId)
            || !Guid.TryParse(file, out var fileId))
        {
            return null;
        }
        return (await comics.GetFilesAsync(issueId, cancellationToken)).FirstOrDefault(f => f.Id == fileId) is { } part ? (issueId, fileId, part.Path, rest is [WithText]) : null;
    }

    private static async Task<ComicPageImage> CutAsync(ComicPageImage page, ComicPiece piece, CancellationToken cancellationToken)
    {
        if (!ComicPicture.CanDecode(page.MediaType)) return page;
        using (page)
        {
            using var whole = new MemoryStream();
            await page.Content.CopyToAsync(whole, cancellationToken);
            return new ComicPageImage(new MemoryStream(ComicPicture.CutToJpeg(whole.ToArray(), piece.Index, piece.Of)), ComicPicture.Jpeg);
        }
    }

    private static bool IsStrip(ComicPage page) => page.IsReadable && page.Height >= page.Width * StripShape;

    private static ComicPageVM Describe(ComicPage page, string root, int largestSide, bool isCredits, bool isCover, bool rightToLeft, bool hasText, ComicPageEdit? edit)
    {
        var known = page.IsReadable;
        var isStrip = IsStrip(page);
        var medium = !known || isStrip ? ComicPageWidths.StepWithin(page, StripWidth, largestSide, fitsHeight: false) : ComicPageWidths.StepWithin(page, page.Width * ComicPageWidths.MediumHeight / page.Height, largestSide);
        var large = isStrip ? ComicPageWidths.StepWithin(page, StripWidth, largestSide, fitsHeight: false) : ComicPageWidths.StepWithin(page, page.IsDoublePage ? ComicPageWidths.LargeWidth * 2 : ComicPageWidths.LargeWidth, largestSide);
        var pieces = isStrip && largestSide < int.MaxValue ? PiecesFor(page, large, largestSide) : 1;
        return new ComicPageVM
        {
            Index = page.Index,
            Width = page.Width,
            Height = page.Height,
            IsDoublePage = page.IsDoublePage,
            SmallUrl = Address(root, page.Index, ComicPageWidths.SmallWidth),
            MediumUrl = Address(root, page.Index, medium),
            LargeUrl = Address(root, page.Index, large),
            PieceUrls = pieces == 1 ? [] : Enumerable.Range(0, pieces).Select(i => $"{Address(root, page.Index, large)}&piece={i}&of={pieces}").ToList(),
            IsCredits = edit?.IsCredits ?? isCredits,
            IsEdited = edit != null,
            PanelsUrl = (edit?.Panels is { } panels ? panels.Count == 0 : isStrip || (edit?.IsCredits ?? isCredits) || isCover) ? null : string.Create(CultureInfo.InvariantCulture, $"{root}/{page.Index}/panels?rightToLeft={(rightToLeft ? "true" : "false")}"),
            TextUrl = !hasText || !known || (edit?.IsCredits ?? isCredits) ? null : string.Create(CultureInfo.InvariantCulture, $"{root}/{page.Index}/text?rightToLeft={(rightToLeft ? "true" : "false")}")
        };
    }

    private static int PiecesFor(ComicPage page, int width, int largestSide)
    {
        var drawn = (double)page.Height * Math.Min(width, page.Width) / page.Width;
        return Math.Clamp((int)Math.Ceiling(drawn / largestSide), 1, MostPieces);
    }

    private static string Address(string root, int index, int width) => string.Create(CultureInfo.InvariantCulture, $"{root}/{index}?w={width}");
}
