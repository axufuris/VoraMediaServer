namespace Vora.Application.Books.Reading.Documents;

internal static class WritingScripts
{
    private static readonly (int From, int To, string Name)[] Ranges =
    [
        (0x0530, 0x058F, "Armn"), (0x0590, 0x05FF, "Hebr"), (0x0600, 0x06FF, "Arab"), (0x0750, 0x077F, "Arab"), (0x08A0, 0x08FF, "Arab"), (0x0900, 0x097F, "Deva"),
        (0x0980, 0x09FF, "Beng"), (0x0A00, 0x0A7F, "Guru"), (0x0A80, 0x0AFF, "Gujr"), (0x0B80, 0x0BFF, "Taml"), (0x0C00, 0x0C7F, "Telu"), (0x0C80, 0x0CFF, "Knda"),
        (0x0D00, 0x0D7F, "Mlym"), (0x0E00, 0x0E7F, "Thai"), (0x10A0, 0x10FF, "Geor"), (0x1100, 0x11FF, "Hang"), (0x1200, 0x139F, "Ethi"), (0x3040, 0x309F, "Hira"),
        (0x30A0, 0x30FF, "Kana"), (0x3130, 0x318F, "Hang"), (0x3400, 0x4DBF, "Hani"), (0x4E00, 0x9FFF, "Hani"), (0xAC00, 0xD7AF, "Hang"), (0xF900, 0xFAFF, "Hani"),
        (0xFB1D, 0xFB4F, "Hebr"), (0xFB50, 0xFDFF, "Arab"), (0xFE70, 0xFEFC, "Arab"), (0xFF66, 0xFF9F, "Kana"), (0x20000, 0x323AF, "Hani")
    ];

    public static void Add(string text, ISet<string> found)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value < Ranges[0].From) continue;
            foreach (var (from, to, name) in Ranges)
            {
                if (rune.Value < from) break;
                if (rune.Value > to) continue;
                found.Add(name);
                break;
            }
        }
    }
}
