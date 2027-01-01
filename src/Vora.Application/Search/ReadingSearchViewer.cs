using Vora.Application.Media;

namespace Vora.Application.Search;

public sealed record ReadingSearchViewer(Guid? ProfileId, MediaAccessFilter Access, bool ShowsEbooks, bool ShowsAudiobooks, bool ShowsComics, MediaAccessFilter? Collections = null)
{
    public bool ShowsAnything => ShowsEbooks || ShowsAudiobooks || ShowsComics;
}
