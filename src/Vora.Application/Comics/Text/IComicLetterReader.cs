using Vora.Domain.Entities.Comics;

namespace Vora.Application.Comics.Text;

public sealed record ComicTextLine(ComicPanel Place, string Text, double Sureness);

public sealed record ComicTextModelFiles(string Finder, string Reader, string Letters);

public interface IComicLetterReader
{
    Task<IReadOnlyList<ComicTextLine>> ReadAsync(byte[] picture, ComicTextModelFiles models, bool gently = false, CancellationToken cancellationToken = default);
}
