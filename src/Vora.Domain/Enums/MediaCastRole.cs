namespace Vora.Domain.Enums;

[Flags]
public enum MediaCastRole
{
    None = 0,
    Actor = 1 << 0,
    Director = 1 << 1,
    Writer = 1 << 2,
    Producer = 1 << 3,
    Creator = 1 << 4,
    Author = 1 << 5,
    Narrator = 1 << 6,
    Illustrator = 1 << 7,
    Translator = 1 << 8,
    Editor = 1 << 9,
    Penciller = 1 << 10,
    Inker = 1 << 11,
    Colorist = 1 << 12,
    Letterer = 1 << 13,
    CoverArtist = 1 << 14
}
