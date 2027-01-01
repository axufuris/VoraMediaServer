using Vora.Domain.Entities.Comics;

namespace Vora.Application.Comics.Text;

public enum ComicTextKind
{
    Speech,
    Caption,
    Sound
}

public sealed record ComicTextRegion(ComicTextKind Kind, ComicPanel Place, string Text, int? Panel);
