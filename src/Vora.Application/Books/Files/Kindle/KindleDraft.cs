using Vora.Application.Books.Files.Epub;

namespace Vora.Application.Books.Files.Kindle;

internal sealed record KindleDraft(
    IReadOnlyList<EpubDraftDocument> Documents,
    IReadOnlyList<EpubDraftFile> Files,
    IReadOnlyList<EpubTocEntry> Contents,
    IReadOnlyList<EpubLandmark> Landmarks);
