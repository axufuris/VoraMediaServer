using System.Net;
using System.Text;
using System.Xml.Linq;
using Vora.Application.Books.Files.Epub;

namespace Vora.Application.Books.Files.Kindle;

internal static class KindleContents
{
    private const int LabelTag = 3;
    private const int LevelTag = 4;
    private const int FirstChildTag = 22;
    private const int LastChildTag = 23;
    private const int DeepestLevel = 16;
    private const int LongestHeading = 120;
    private const int MostSteps = 1_000_000;

    public static IReadOnlyList<EpubTocEntry> Build(KindleIndex index, Encoding encoding, Func<KindleIndexEntry, (string Path, string? Fragment)?> locate)
    {
        var entries = index.Entries;
        var listed = new HashSet<int>();
        var steps = 0;
        return Level(0, entries.Count, 0);

        List<EpubTocEntry> Level(int start, int end, int depth)
        {
            var level = new List<EpubTocEntry>();
            for (var position = start; position < Math.Min(end, entries.Count) && steps < MostSteps; position++)
            {
                steps++;
                var entry = entries[position];
                if ((entry.Value(LevelTag) ?? 0) != depth || index.Label(entry.Value(LabelTag)) is not { } label || !listed.Add(position)) continue;
                var title = Title(encoding.GetString(label));
                var first = entry.Value(FirstChildTag);
                var children = first > position && depth < DeepestLevel
                    ? Level(first.Value, (entry.Value(LastChildTag) ?? first.Value) + 1, depth + 1)
                    : [];
                var target = locate(entry);
                if (target is null && children.Count == 0) continue;
                level.Add(new EpubTocEntry(title ?? "—", target?.Path, target?.Fragment, children));
            }
            return level;
        }
    }

    public static IReadOnlyList<EpubTocEntry> FromHeadings(IEnumerable<EpubDraftDocument> documents)
    {
        var entries = new List<EpubTocEntry>();
        foreach (var document in documents)
        {
            var heading = document.Content.Descendants()
                .Where(element => element.Name.LocalName is "h1" or "h2" or "h3")
                .Select(element => element.Text())
                .FirstOrDefault(text => text is { Length: <= LongestHeading });
            if (heading is not null) entries.Add(new EpubTocEntry(heading, document.Path, null, []));
        }
        return entries;
    }

    private static string? Title(string label)
    {
        var text = string.Join(' ', WebUtility.HtmlDecode(Xhtml.Clean(label)).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length == 0 ? null : Xhtml.Clean(text);
    }
}
