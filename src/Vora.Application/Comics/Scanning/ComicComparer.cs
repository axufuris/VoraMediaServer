using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Vora.Application.Books.Files;

namespace Vora.Application.Comics.Scanning;

public interface IComicComparer
{
    Task<bool?> CompareAsync(string one, string other, CancellationToken cancellationToken = default);
}

public sealed class ComicComparer(IComicReader comics) : IComicComparer
{
    public const int FewestPagesOfAComic = 4;
    private const int PageWidth = 240;
    private const int PagesSought = 5;
    private const int PagesSearchedEachWay = 2;
    private const int PagesAlike = 2;

    public async Task<bool?> CompareAsync(string one, string other, CancellationToken cancellationToken = default)
    {
        try
        {
            var first = await comics.ReadAsync(one, cancellationToken);
            var second = await comics.ReadAsync(other, cancellationToken);
            if (first.PageCount < FewestPagesOfAComic || second.PageCount < FewestPagesOfAComic) return null;
            if (first.PageCount == second.PageCount && new FileInfo(one).Length == new FileInfo(other).Length) return true;
            return first.PageCount <= second.PageCount
                ? await ShareAPageAsync(one, first.PageCount, other, second.PageCount, cancellationToken)
                : await ShareAPageAsync(other, second.PageCount, one, first.PageCount, cancellationToken);
        }
        catch (Exception ex) when (ex is BookFileException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task<bool?> ShareAPageAsync(string one, int pages, string other, int otherPages, CancellationToken cancellationToken)
    {
        var known = new Dictionary<int, ComicPagePrint?>();
        var reach = PagesSearchedEachWay + Math.Abs(pages - otherPages);
        int alike = 0, compared = 0;
        foreach (var index in Enumerable.Range(0, PagesSought).Select(step => step * (pages - 1) / PagesSought).Distinct())
        {
            if (await PrintAsync(one, index, cancellationToken) is not { } sought) continue;
            var nearest = Enumerable.Range(0, otherPages).Where(i => Math.Abs(i - index) <= reach).OrderBy(i => Math.Abs(i - index));
            foreach (var place in nearest)
            {
                if (!known.TryGetValue(place, out var found)) known[place] = found = await PrintAsync(other, place, cancellationToken);
                if (found == null) continue;
                compared++;
                if (!sought.IsLike(found)) continue;
                if (++alike >= PagesAlike) return true;
                break;
            }
        }
        return compared == 0 ? null : false;
    }

    private async Task<ComicPagePrint?> PrintAsync(string path, int index, CancellationToken cancellationToken)
    {
        try
        {
            using var page = await comics.GetPageAsync(path, index, PageWidth, cancellationToken: cancellationToken);
            if (page == null) return null;
            using var content = new MemoryStream();
            await page.Content.CopyToAsync(content, cancellationToken);
            return ComicPagePrint.Of(content.ToArray());
        }
        catch (Exception ex) when (ex is BookFileException or ImageFormatException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }
}

public sealed class ComicPagePrint
{
    private const int Side = 24;
    private const double LeastContrast = 12;
    private const double LeastLikeness = 0.72;

    private readonly double[] _shades;

    private ComicPagePrint(double[] shades) => _shades = shades;

    public static ComicPagePrint? Of(byte[] picture)
    {
        using var image = Image.Load<L8>(picture);
        image.Mutate(page => page.Resize(Side, Side));
        var shades = new double[Side * Side];
        for (var y = 0; y < Side; y++)
        {
            for (var x = 0; x < Side; x++) shades[y * Side + x] = image[x, y].PackedValue;
        }

        var mean = shades.Average();
        var contrast = Math.Sqrt(shades.Average(shade => (shade - mean) * (shade - mean)));
        return contrast < LeastContrast ? null : new ComicPagePrint(shades.Select(shade => (shade - mean) / contrast).ToArray());
    }

    public double LikenessTo(ComicPagePrint other) => _shades.Zip(other._shades, (one, two) => one * two).Average();

    public bool IsLike(ComicPagePrint other) => LikenessTo(other) >= LeastLikeness;
}
