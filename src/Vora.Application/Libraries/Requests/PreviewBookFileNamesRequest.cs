using Vora.Domain.Enums;

namespace Vora.Application.Libraries.Requests;

public class PreviewBookFileNamesRequest : PreviewEpisodeFileNamesRequest
{
    public LibraryType Type { get; set; }
}
