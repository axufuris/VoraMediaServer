using Vora.Plugins;

namespace Vora.Api.Endpoints;

public static class LibraryFileResult
{
    public static IResult For(string path, string contentType) =>
        Results.File(LinkedFiles.FinalPath(path), contentType, enableRangeProcessing: true);
}
