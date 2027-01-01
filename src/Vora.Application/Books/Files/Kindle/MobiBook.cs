using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Vora.Application.Books.Files.Epub;

namespace Vora.Application.Books.Files.Kindle;

internal sealed partial class MobiBook
{
    private const int PositionTag = 1;
    private const int StartOffsetField = 116;
    private const int LongestContentsPageSearch = 12;
    private const int FewestContentsLinks = 3;
    private const string AnchorPrefix = "filepos";
    private const string Stylesheet = "styles/kindle.css";

    private const string DefaultStyle =
        """
        p { margin: 0; text-indent: 1.5em; }
        blockquote { margin: 0 0 0 1.5em; }
        h1, h2, h3, h4, h5, h6 { text-indent: 0; }
        img { max-width: 100%; }
        """;

    private readonly KindleHeader _header;
    private readonly KindleResources _resources;
    private readonly string _title;
    private readonly Dictionary<string, string> _anchorPaths = new(StringComparer.Ordinal);

    private MobiBook(KindleHeader header, KindleResources resources, string title)
    {
        _header = header;
        _resources = resources;
        _title = title;
    }

    public static KindleDraft Read(
        PalmDatabase database,
        KindleHeader header,
        KindleResources resources,
        string title,
        CancellationToken cancellationToken) =>
        new MobiBook(header, resources, title).Build(KindleText.Read(database, header, cancellationToken), database, cancellationToken);

    private KindleDraft Build(byte[] text, PalmDatabase database, CancellationToken cancellationToken)
    {
        var index = KindleIndex.Read(database, _header.ContentsIndex);
        var markup = Encoding.Latin1.GetString(text);
        var guide = ReadGuide(markup);
        var startOffset = (int?)_header.Number(StartOffsetField);

        var targets = index.Entries.Select(entry => entry.Value(PositionTag) ?? 0)
            .Concat(guide.Select(reference => reference.Position))
            .Concat(PositionLink().Matches(markup).Select(match => ParsePosition(match.Groups[1].Value)))
            .Append(startOffset ?? 0);
        var pages = MarkupReader.ReadPages(_header.Encoding.GetString(InsertAnchors(text, markup, targets)), cancellationToken);

        if (pages.Count > 1 && IsBlank(pages[^1])) pages = pages.Take(pages.Count - 1).ToList();
        var documents = pages.Select((page, number) => new EpubDraftDocument($"text/part{number + 1:0000}.xhtml", page)).ToList();
        foreach (var document in documents)
        {
            foreach (var id in document.Content.Descendants().Attributes("id")) _anchorPaths.TryAdd(id.Value, document.Path);
        }
        foreach (var document in documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var element in document.Content.Descendants().ToList()) Modernize(element, document.Path);
            KindlePages.Finish(document.Content, _title, [Stylesheet], null);
        }

        var landmarks = ReadLandmarks(guide, startOffset);
        return new KindleDraft(
            documents,
            [new EpubDraftFile(Stylesheet, "text/css", () => Encoding.UTF8.GetBytes(DefaultStyle))],
            ReadContents(index, documents, landmarks),
            landmarks);
    }

    private IReadOnlyList<EpubTocEntry> ReadContents(KindleIndex index, List<EpubDraftDocument> documents, List<EpubLandmark> landmarks)
    {
        var indexed = KindleContents.Build(index, _header.Encoding, entry => entry.Value(PositionTag) switch
        {
            null => null,
            0 => (documents[0].Path, null),
            { } position => Locate(position)
        });
        if (indexed.Count > 0) return indexed;

        var tocPath = landmarks.FirstOrDefault(landmark => landmark.Type == "toc")?.Path;
        var listed = documents.Where(document => document.Path == tocPath)
            .Concat(documents.Take(LongestContentsPageSearch).Where(IsContentsPage))
            .Select(ReadContentsPage)
            .FirstOrDefault(entries => entries.Count > 0);
        return listed ?? KindleContents.FromHeadings(documents);
    }

    private static bool IsBlank(XDocument page) =>
        !page.DescendantsNamed("body").Any(body =>
            body.Text() is not null || body.Descendants().Any(element => element.Attribute("id") is not null || element.Name.LocalName is "img" or "svg" or "hr"));

    private static bool IsContentsPage(EpubDraftDocument document)
    {
        var body = document.Content.DescendantsNamed("body").FirstOrDefault();
        var links = body?.DescendantsNamed("a").Where(IsInternalLink).ToList() ?? [];
        return links.Count >= FewestContentsLinks && links.Sum(link => link.Text()?.Length ?? 0) * 2 > (body?.Text()?.Length ?? 0);
    }

    private static List<EpubTocEntry> ReadContentsPage(EpubDraftDocument document) =>
        document.Content.DescendantsNamed("a")
            .Where(IsInternalLink)
            .Select(link => (Title: link.Text(), Href: link.Attr("href") ?? ""))
            .Where(link => link.Title is not null)
            .Select(link => new EpubTocEntry(
                link.Title ?? "",
                link.Href.StartsWith('#') ? document.Path : EpubPath.Resolve("text", link.Href),
                EpubPath.Fragment(link.Href),
                []))
            .DistinctBy(entry => (entry.Path, entry.Fragment))
            .ToList();

    private static bool IsInternalLink(XElement link) => link.Attr("href") is { } href && !EpubPath.IsRemote(href) && href.Contains('#');

    private List<EpubLandmark> ReadLandmarks(List<(string Type, string? Title, int Position)> guide, int? startOffset)
    {
        var landmarks = new List<EpubLandmark>();
        foreach (var (type, title, position) in guide.Append(("text", null, startOffset ?? 0)))
        {
            if (KindleLandmarks.TypeOf(type) is not { } known || landmarks.Any(landmark => landmark.Type == known)) continue;
            if (Locate(position) is { } target) landmarks.Add(new EpubLandmark(known, title, target.Path, target.Fragment));
        }
        return landmarks;
    }

    private List<(string Type, string? Title, int Position)> ReadGuide(string markup) =>
        GuideReference().Matches(markup[..Math.Min(markup.Length, 64 * 1024)])
            .Select(match => (
                Type: TypeAttribute().Match(match.Value).Groups[1].Value,
                Title: TitleAttribute().Match(match.Value) is { Success: true } title
                    ? Xhtml.Clean(_header.Encoding.GetString(Encoding.Latin1.GetBytes(title.Groups[1].Value)))
                    : null,
                Position: ParsePosition(PositionAttribute().Match(match.Value).Groups[1].Value)))
            .Where(reference => reference.Type.Length > 0 && reference.Position > 0)
            .ToList();

    private (string Path, string? Fragment)? Locate(int position)
    {
        var id = AnchorPrefix + position.ToString(CultureInfo.InvariantCulture);
        return _anchorPaths.TryGetValue(id, out var path) ? (path, id) : null;
    }

    private static byte[] InsertAnchors(byte[] text, string markup, IEnumerable<int> targets)
    {
        using var result = new MemoryStream(text.Length + 4096);
        var written = 0;
        var anchors = targets.Where(target => target > 0 && target < text.Length)
            .Distinct()
            .Select(target => (Target: target, Place: PlaceOf(markup, target)))
            .OrderBy(anchor => anchor.Place);
        foreach (var (target, place) in anchors)
        {
            result.Write(text, written, place - written);
            written = place;
            result.Write(Encoding.ASCII.GetBytes($"<{MarkupReader.AnchorTag} id=\"{AnchorPrefix}{target}\"/>"));
        }
        result.Write(text, written, text.Length - written);
        return result.ToArray();
    }

    private static int PlaceOf(string markup, int target)
    {
        var open = markup.LastIndexOf('<', target);
        var close = markup.LastIndexOf('>', target);
        if (open > close && open < target)
        {
            var end = markup.IndexOf('>', target);
            if (end >= 0) target = end + 1;
        }
        while (target < markup.Length && PageBreakAhead().Match(markup, target) is { Success: true } pageBreak)
        {
            target += pageBreak.Length;
        }
        return target;
    }

    private void Modernize(XElement element, string path)
    {
        var style = new List<string>();
        switch (element.Name.LocalName)
        {
            case "a":
                ResolveLink(element, path);
                break;
            case "img":
                ResolvePicture(element);
                break;
            case "center":
                element.Name = Xhtml.Name("div");
                style.Add("text-align:center");
                break;
            case "font":
                element.Name = Xhtml.Name("span");
                AddIfPresent(Take(element, "face"), face => $"font-family:{face}");
                AddIfPresent(Take(element, "color"), color => $"color:{color}");
                AddIfPresent(Take(element, "size"), size => FontSize(size) is { } em ? $"font-size:{em}em" : null);
                break;
            case "big":
                element.Name = Xhtml.Name("span");
                style.Add("font-size:1.2em");
                break;
            case "tt":
                element.Name = Xhtml.Name("code");
                break;
            case "strike":
                element.Name = Xhtml.Name("s");
                break;
            case "dir" or "menu":
                element.Name = Xhtml.Name("ul");
                break;
            case "p" or "div" or "blockquote" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "li":
                AddIfPresent(Take(element, "height"), height => Length(height) is { } size ? $"margin-top:{size}" : null);
                AddIfPresent(Take(element, "width"), width => Length(width) is { } size ? $"text-indent:{size}" : null);
                break;
        }

        if (element.Name.LocalName is not "img")
        {
            AddIfPresent(Take(element, "align"), align => align.ToLowerInvariant() is "left" or "right" or "center" or "justify" ? $"text-align:{align.ToLowerInvariant()}" : null);
        }
        AddIfPresent(Take(element, "bgcolor"), color => $"background-color:{color}");
        if (style.Count > 0) element.SetAttributeValue("style", string.Join(';', style.Append(element.Attribute("style")?.Value).Where(rule => !string.IsNullOrEmpty(rule))));

        void AddIfPresent(string? value, Func<string, string?> rule)
        {
            if (value is null || value.AsSpan().ContainsAny(";{}\\<>") || rule(value) is not { } text) return;
            style.Add(text);
        }
    }

    private void ResolveLink(XElement link, string path)
    {
        if (Take(link, "filepos") is { } position)
        {
            var target = Locate(ParsePosition(position));
            link.SetAttributeValue("href", target switch
            {
                null => null,
                { } same when same.Path == path => "#" + same.Fragment,
                { } other => Path.GetFileName(other.Path) + "#" + other.Fragment
            });
        }
        if (link.Attribute("name") is { } name)
        {
            if (link.Attribute("id") is null && name.Value.Length > 0) link.SetAttributeValue("id", name.Value);
            name.Remove();
        }
    }

    private void ResolvePicture(XElement picture)
    {
        var number = Take(picture, "recindex") ?? Take(picture, "hirecindex") ?? Take(picture, "lowrecindex");
        foreach (var attribute in picture.Attributes().Where(attribute => attribute.Name.LocalName is not ("alt" or "id" or "class" or "style" or "width" or "height")).ToList()) attribute.Remove();
        foreach (var name in new[] { "width", "height" })
        {
            if (picture.Attribute(name) is { } size && !size.Value.All(char.IsAsciiDigit)) size.Remove();
        }
        picture.SetAttributeValue("src", _resources.Use(ParsePosition(number ?? "")) is { } resource ? "../" + resource.Path : null);
    }

    private static string? Take(XElement element, string name)
    {
        var attribute = element.Attribute(name);
        attribute?.Remove();
        return string.IsNullOrWhiteSpace(attribute?.Value) ? null : attribute.Value.Trim();
    }

    private static int ParsePosition(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var position) ? position : 0;

    private static string? Length(string value)
    {
        var match = CssLength().Match(value);
        if (!match.Success) return null;
        var unit = match.Groups[2].Value.ToLowerInvariant();
        return match.Groups[1].Value + (unit.Length == 0 ? "px" : unit);
    }

    private static string? FontSize(string value)
    {
        if (!int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var size)) return null;
        if (value[0] is '+' or '-') size += 3;
        return Math.Clamp(size, 1, 7) switch
        {
            1 => "0.63",
            2 => "0.82",
            3 => "1",
            4 => "1.13",
            5 => "1.5",
            6 => "2",
            _ => "3"
        };
    }

    [GeneratedRegex("""<[^<>]+\sfilepos\s*=\s*["']?([0-9]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex PositionLink();

    [GeneratedRegex("""\sfilepos\s*=\s*["']?([0-9]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex PositionAttribute();

    [GeneratedRegex("<reference\\s[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex GuideReference();

    [GeneratedRegex("""\stype\s*=\s*["']([^"']*)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex TypeAttribute();

    [GeneratedRegex("""\stitle\s*=\s*["']([^"']*)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex TitleAttribute();

    [GeneratedRegex(@"\G(?:\s|</[a-z0-9]+\s*>){0,40}<mbp:pagebreak[^>]*>(?:\s*</mbp:pagebreak\s*>)?", RegexOptions.IgnoreCase)]
    private static partial Regex PageBreakAhead();

    [GeneratedRegex("^(-?[0-9]+(?:\\.[0-9]+)?)(em|pt|px|%)?$", RegexOptions.IgnoreCase)]
    private static partial Regex CssLength();
}
