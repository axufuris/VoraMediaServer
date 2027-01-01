using System.Collections.Frozen;
using System.Globalization;
using System.Xml.Linq;
using Vora.Application.Books.Files;
using Vora.Application.Books.Files.Epub;
using Vora.Application.Books.Reading.Documents;

namespace Vora.Application.Books.ReadAlong;

internal sealed record PageSentence(string Id, string Text);

internal sealed record BookPageSentences(string Href, IReadOnlyList<PageSentence> Sentences)
{
    public IReadOnlyDictionary<string, int> Anchors { get; init; } = FrozenDictionary<string, int>.Empty;
}

internal static class SentenceMarker
{
    public const int Version = 1;
    public const string IdPrefix = "vora-s";

    private static readonly FrozenSet<string> Inline = Names(
        "a abbr b bdi bdo big br cite code data del dfn em font i img ins kbd mark q ruby s samp rb rp rt rtc small span strike strong sub sup time tt u var wbr");
    private static readonly FrozenSet<string> Unread = Names("head nav audio video rp rt rtc");

    public static IReadOnlyList<PageSentence> Mark(XElement page, CancellationToken cancellationToken = default)
    {
        var sentences = new List<PageSentence>();
        foreach (var body in page.Elements(Xhtml.Name("body"))) MarkInside(body, sentences, cancellationToken);
        return sentences;
    }

    public static IReadOnlyDictionary<string, int> Anchors(XElement markedPage, IReadOnlySet<string> wanted)
    {
        var anchors = new Dictionary<string, int>(StringComparer.Ordinal);
        if (wanted.Count == 0) return anchors;
        var passed = 0;
        foreach (var element in markedPage.Descendants())
        {
            var id = element.Attr("id");
            if (id is not null && id.StartsWith(IdPrefix, StringComparison.Ordinal))
            {
                passed++;
                continue;
            }
            foreach (var name in new[] { id, element.Attr("name") })
            {
                if (name is null || !wanted.Contains(name)) continue;
                var isInside = element.Ancestors().Any(parent => parent.Attr("id") is { } sentence && sentence.StartsWith(IdPrefix, StringComparison.Ordinal));
                anchors.TryAdd(name, isInside ? passed - 1 : passed);
            }
        }
        return anchors;
    }

    private static void MarkInside(XElement block, List<PageSentence> sentences, CancellationToken cancellationToken)
    {
        var run = new List<XNode>();
        foreach (var node in block.Nodes().ToList())
        {
            if (node is XText || node is XElement inline && IsInline(inline))
            {
                run.Add(node);
                continue;
            }
            MarkRun(run, sentences, cancellationToken);
            run.Clear();
            if (node is XElement element && element.Name.Namespace == Xhtml.Html && !IsUnread(element)) MarkInside(element, sentences, cancellationToken);
        }
        MarkRun(run, sentences, cancellationToken);
    }

    private static void MarkRun(List<XNode> run, List<PageSentence> sentences, CancellationToken cancellationToken)
    {
        if (run.Count == 0) return;
        var pieces = new List<Piece>();
        var end = 0;
        foreach (var node in run)
        {
            var piece = Piece.Of(node, end);
            pieces.Add(piece);
            end = piece.End;
        }

        var text = string.Concat(pieces.Select(piece => piece.Text));
        var found = SentenceSplitter.Split(text).Where(sentence => text.AsSpan(sentence.Start, sentence.End - sentence.Start).ContainsAnyLetterOrDigit()).ToList();
        if (found.Count == 0) return;

        var marked = new List<XNode>();
        var done = 0;
        var first = 0;
        foreach (var (start, stop) in found)
        {
            cancellationToken.ThrowIfCancellationRequested();
            marked.AddRange(Between(done, start));
            var id = IdPrefix + sentences.Count.ToString(CultureInfo.InvariantCulture);
            marked.Add(new XElement(Xhtml.Name("span"), new XAttribute("id", id), Between(start, stop)));
            sentences.Add(new PageSentence(id, text[start..stop]));
            done = stop;
        }
        marked.AddRange(pieces.SelectMany(piece => piece.Cut(done, end, true)));

        run[0].AddBeforeSelf(marked);
        foreach (var node in run) node.Remove();

        List<XNode> Between(int from, int to)
        {
            while (first < pieces.Count - 1 && pieces[first].End < from) first++;
            return pieces.Skip(first).TakeWhile(piece => piece.Start <= to).SelectMany(piece => piece.Cut(from, to, false)).ToList();
        }
    }

    private static bool IsInline(XElement element) =>
        element.Name.Namespace != Xhtml.Html
            ? element.Name.Namespace == Xhtml.Svg || element.Name.Namespace == Xhtml.MathMl
            : Inline.Contains(element.Name.LocalName) && element.Elements().All(IsInline);

    private static bool IsUnread(XElement element) =>
        Unread.Contains(element.Name.LocalName)
        || element.Attribute("hidden") is not null
        || element.Attribute("aria-hidden")?.Value == "true"
        || element.Attribute(Xhtml.Ops + "type")?.Value.Split(' ').Any(type => type is "pagebreak" or "noteref") == true
        || element.Name.LocalName == "sup" && element.Value.Trim() is { Length: > 0 and < 5 } mark && !mark.Any(char.IsLetter);

    private static FrozenSet<string> Names(string names) => names.Split(' ').ToFrozenSet(StringComparer.Ordinal);

    private static bool ContainsAnyLetterOrDigit(this ReadOnlySpan<char> text)
    {
        foreach (var character in text)
        {
            if (char.IsLetterOrDigit(character)) return true;
        }
        return false;
    }

    private sealed record Piece(XNode Node, int Start, string Text, IReadOnlyList<Piece> Children)
    {
        public int End => Start + Text.Length;

        public static Piece Of(XNode node, int start)
        {
            if (node is XText text) return new Piece(node, start, text.Value, []);
            if (node is not XElement element) return new Piece(node, start, "", []);
            if (element.Name.Namespace != Xhtml.Html || IsUnread(element)) return new Piece(node, start, FlowText.Picture.ToString(), []);
            switch (element.Name.LocalName)
            {
                case "br":
                    return new Piece(node, start, "\n", []);
                case "img":
                    return new Piece(node, start, FlowText.Picture.ToString(), []);
                case "ruby":
                    return new Piece(node, start, string.Concat(element.DescendantNodes().OfType<XText>().Where(part => !part.Ancestors().TakeWhile(above => above != element).Any(IsUnread)).Select(part => part.Value)), []);
            }

            var children = new List<Piece>();
            var end = start;
            foreach (var child in element.Nodes())
            {
                var piece = Of(child, end);
                children.Add(piece);
                end = piece.End;
            }
            return new Piece(node, start, string.Concat(children.Select(child => child.Text)), children);
        }

        public IEnumerable<XNode> Cut(int from, int to, bool isLast)
        {
            var startsHere = Start >= from && (Start < to || isLast && Start == to);
            if (Node is XText text)
            {
                var begin = Math.Max(from, Start);
                var stop = Math.Min(to, End);
                return stop > begin ? [new XText(text.Value[(begin - Start)..(stop - Start)])] : [];
            }
            if (Node is not XElement element) return startsHere ? [Node] : [];
            if (Children.Count == 0) return startsHere ? [new XElement(element)] : [];

            var inside = Children.SelectMany(child => child.Cut(from, to, isLast)).ToList();
            if (inside.Count == 0) return [];
            return [new XElement(element.Name, element.Attributes().Where(attribute => startsHere || attribute.Name.LocalName != "id"), inside)];
        }
    }
}
