using Vora.Application.Media;
using Vora.Application.Posters;
using Vora.Plugins;

namespace Vora.Application.Books.Scanning;

internal static class HiddenBookFiles
{
    public static async Task<List<string>> LeaveOutAsync(
        IMediaRepository media, ISeriesMultiAudioCanvases canvases, IEnumerable<string> known, IReadOnlyCollection<string> libraryFolders, CancellationToken cancellationToken)
    {
        var hidden = known.Where(path => LibraryFileFilter.IsHidden(path, libraryFolders)).ToList();
        foreach (var path in hidden)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await media.LeaveOutFileAsync(path, canvases);
        }
        return hidden;
    }
}
