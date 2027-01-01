using System.Xml.Linq;

namespace Vora.Application.Books.Files.Epub;

internal sealed record EpubDraftDocument(string Path, XDocument Content);

internal sealed record EpubDraftFile(string Path, string MediaType, Func<byte[]> Read);

internal sealed record EpubDraft
{
    public required BookMetadata Metadata { get; init; }
    public required IReadOnlyList<EpubDraftDocument> Documents { get; init; }
    public required IReadOnlyList<EpubDraftFile> Files { get; init; }
    public IReadOnlyList<EpubTocEntry> Contents { get; init; } = [];
    public IReadOnlyList<EpubLandmark> Landmarks { get; init; } = [];
    public EpubPageProgression PageProgression { get; init; }
    public (int Width, int Height)? FixedLayout { get; init; }
    public string? CoverPath { get; init; }
}
