namespace Vora.Application.Books.Files.Epub;

public sealed record EpubResource(string Path, string MediaType, IReadOnlyList<string> Properties, string? MediaOverlayPath);

public sealed record EpubSpineItem(EpubResource Resource, bool IsLinear, IReadOnlyList<string> Properties);

public sealed record EpubTocEntry(string Title, string? Path, string? Fragment, IReadOnlyList<EpubTocEntry> Children);

public sealed record EpubLandmark(string Type, string? Title, string Path, string? Fragment);

public enum EpubPageProgression
{
    Default,
    LeftToRight,
    RightToLeft
}

public sealed record EpubBook(
    string Version,
    BookMetadata Metadata,
    string PackagePath,
    IReadOnlyList<EpubResource> Resources,
    IReadOnlyList<EpubSpineItem> Spine,
    IReadOnlyList<EpubTocEntry> Contents,
    IReadOnlyList<EpubLandmark> Landmarks,
    EpubPageProgression PageProgression,
    bool IsFixedLayout,
    bool HasMediaOverlays,
    string? CoverPath);
