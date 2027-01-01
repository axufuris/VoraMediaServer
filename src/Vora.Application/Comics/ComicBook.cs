using Vora.Application.Books.Files;

namespace Vora.Application.Comics;

public sealed record ComicBook(BookFileFormat Format, int PageCount, int CoverIndex, ComicInfo? Info)
{
    public IReadOnlyList<string> PageNames { get; init; } = [];
}

public sealed record ComicPage(int Index, string Name, int Width, int Height, bool IsDoublePage)
{
    public bool IsReadable => Width > 0 && Height > 0;
}

public sealed class ComicPageImage(Stream content, string mediaType) : IDisposable
{
    public Stream Content { get; } = content;
    public string MediaType { get; } = mediaType;

    public void Dispose() => Content.Dispose();
}
