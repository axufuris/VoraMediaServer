using Vora.Domain.Entities.Comics;

namespace Vora.Application.Comics.Panels;

public interface IComicPanelFinder
{
    IReadOnlyList<ComicPanel> Find(Stream picture);
}
