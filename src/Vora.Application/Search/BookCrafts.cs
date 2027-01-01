using Vora.Domain.Enums;

namespace Vora.Application.Search;

public static class BookCrafts
{
    private static readonly (MediaCastRole Role, string Name)[] Names =
    [
        (MediaCastRole.Author, "Author"), (MediaCastRole.Narrator, "Narrator"), (MediaCastRole.Illustrator, "Illustrator"),
        (MediaCastRole.Writer, "Writer"), (MediaCastRole.Penciller, "Penciller"), (MediaCastRole.Inker, "Inker"), (MediaCastRole.Colorist, "Colorist"),
        (MediaCastRole.Letterer, "Letterer"), (MediaCastRole.CoverArtist, "Cover artist"), (MediaCastRole.Editor, "Editor"), (MediaCastRole.Translator, "Translator")
    ];

    public static readonly MediaCastRole All = Names.Aggregate(MediaCastRole.None, (all, craft) => all | craft.Role);

    public static List<string> NamesOf(MediaCastRole roles) => Names.Where(craft => (roles & craft.Role) != 0).Select(craft => craft.Name).ToList();
}
