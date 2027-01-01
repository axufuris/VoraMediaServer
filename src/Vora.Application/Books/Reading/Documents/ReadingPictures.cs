using Vora.Application.Books.Files;
using Vora.Application.Books.Files.Epub;

namespace Vora.Application.Books.Reading.Documents;

internal sealed class ReadingPictures(BookArchive archive, IReadOnlyDictionary<string, EpubResource> resources)
{
    private readonly Dictionary<string, ReadingImage?> _found = new(StringComparer.Ordinal);

    public ReadingImage? Find(string path)
    {
        if (!_found.TryGetValue(path, out var image)) _found[path] = image = Read(path);
        return image;
    }

    private ReadingImage? Read(string path)
    {
        if (!resources.TryGetValue(path, out var resource)) return null;
        var kind = EbookKinds.Of(resource.MediaType);
        if (kind == EbookKind.Drawing) return new ReadingImage { Href = EbookAddresses.Href(path), Type = EbookKinds.DrawingType };
        if (kind != EbookKind.Picture) return null;
        try
        {
            var picture = BookImage.Read(archive.ReadBytes(path, EbookLimits.LongestResource));
            return new ReadingImage { Href = EbookAddresses.Href(path), Type = picture.MediaType, Width = picture.Width, Height = picture.Height };
        }
        catch (BookFileException)
        {
            return null;
        }
    }
}
