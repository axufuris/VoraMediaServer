using Vora.Domain.Enums;

namespace Vora.Application.Media;

public sealed class MediaAccessFilter
{
    public static readonly MediaAccessFilter Everything = new();

    public bool HasAllLibraryAccess { get; init; } = true;
    public List<Guid> AllowedLibraryIds { get; init; } = new();
    public List<string> AllowedMovieRatings { get; init; } = new();
    public List<string> AllowedTvRatings { get; init; } = new();
    public List<string> AllowedMusicRatings { get; init; } = new();
    public List<string> AllowedBookRatings { get; init; } = new();
    public List<string> AllowedComicRatings { get; init; } = new();
    public bool BlockUnratedContent { get; init; }
    public bool HidesProtectedBooks { get; init; }
    public IReadOnlyCollection<LibraryType> CollectedReading { get; init; } = [];

    public bool AllowsLibrary(Guid? libraryId) =>
        HasAllLibraryAccess || libraryId is Guid id && AllowedLibraryIds.Contains(id);
}
