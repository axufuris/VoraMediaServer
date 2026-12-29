using Vora.Application.Posters;

namespace Vora.Infrastructure.Tests;

internal sealed class NoSeriesCanvases : ISeriesMultiAudioCanvases
{
    public static readonly NoSeriesCanvases Instance = new();

    public Task<SeriesCanvases> InLibraryAsync(Guid libraryId) => Task.FromResult(SeriesCanvases.None);

    public Task<bool> AnyAsync() => Task.FromResult(false);

    public void Forget()
    {
    }
}
