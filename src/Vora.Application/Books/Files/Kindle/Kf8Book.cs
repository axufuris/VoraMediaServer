using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Vora.Application.Books.Files.Epub;

namespace Vora.Application.Books.Files.Kindle;

internal sealed partial class Kf8Book
{
    private const int FragmentCountTag = 1;
    private const int PlaceTag = 6;
    private const int LandmarkLabelTag = 1;
    private const int LandmarkFragmentTag = 3;
    private const string AidPrefix = "aid-";
    private const int AllInlineDrawings = 64 * 1024 * 1024;

    private readonly KindleHeader _header;
    private readonly KindleResources _resources;
    private readonly (int Width, int Height)? _viewport;
    private readonly string _title;
    private readonly List<byte[]> _flows = [];
    private readonly List<Part> _parts = [];
    private readonly List<int> _fragmentPositions = [];
    private readonly HashSet<string> _linkedAids = new(StringComparer.Ordinal);
    private readonly Dictionary<int, string> _flowPaths = [];
    private readonly List<EpubDraftFile> _flowFiles = [];
    private readonly Queue<(int Flow, string Path)> _unreadStyles = new();
    private long _inlineDrawings;

    private Kf8Book(KindleHeader header, KindleResources resources, string title, (int Width, int Height)? viewport)
    {
        _header = header;
        _resources = resources;
        _title = title;
        _viewport = viewport;
    }

    public static KindleDraft Read(
        PalmDatabase database,
        KindleHeader header,
        KindleResources resources,
        string title,
        (int Width, int Height)? viewport,
        CancellationToken cancellationToken)
    {
        var book = new Kf8Book(header, resources, title, viewport);
        book.SplitFlows(KindleText.Read(database, header, cancellationToken), database);
        book.Assemble(database, cancellationToken);
        return book.Build(database, cancellationToken);
    }

    private void SplitFlows(byte[] text, PalmDatabase database)
    {
        var starts = new List<int> { 0 };
        if (_header.FlowTable is { } record && database.Read(record) is var table && table.AsSpan().StartsWith("FDST"u8))
        {
            starts.Clear();
            var count = BinaryPrimitives.ReadUInt32BigEndian(table.AsSpan(8));
            for (var index = 0; index < count && 12 + index * 8 + 8 <= table.Length; index++)
            {
                starts.Add((int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(table.AsSpan(12 + index * 8)), (uint)text.Length));
            }
            if (starts.Count == 0) starts.Add(0);
        }

        for (var index = 0; index < starts.Count; index++)
        {
            var end = index + 1 < starts.Count ? starts[index + 1] : text.Length;
            _flows.Add(end <= starts[index] ? [] : text[starts[index]..end]);
        }
    }

    private void Assemble(PalmDatabase database, CancellationToken cancellationToken)
    {
        var text = _flows[0];
        var fragments = KindleIndex.Read(database, _header.FragmentIndex).Entries;
        var next = 0;
        long assembled = 0;
        foreach (var skeleton in KindleIndex.Read(database, _header.SkeletonIndex).Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var start = skeleton.Required(PlaceTag);
            var position = start + skeleton.Required(PlaceTag, 1);
            assembled += position - start;
            var content = new List<byte>(text[start..position]);
            for (var count = skeleton.Required(FragmentCountTag); count > 0 && next < fragments.Count; count--, next++)
            {
                var fragment = fragments[next];
                if (!int.TryParse(fragment.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var insertAt)) throw Damaged();
                var length = fragment.Required(PlaceTag, 1);
                assembled += length;
                if (assembled > text.Length) throw Damaged();
                _fragmentPositions.Add(insertAt);
                content.InsertRange(Math.Clamp(insertAt - start, 0, content.Count), text[position..(position + length)]);
                position += length;
            }
            _parts.Add(new Part($"text/part{_parts.Count + 1:0000}.xhtml", start, [.. content]));
        }

        if (_parts.Count == 0) _parts.Add(new Part("text/part0001.xhtml", 0, text));
    }

    private KindleDraft Build(PalmDatabase database, CancellationToken cancellationToken)
    {
        var contentsIndex = KindleIndex.Read(database, _header.ContentsIndex);
        var contents = KindleContents.Build(contentsIndex, _header.Encoding, entry =>
            entry.Value(PlaceTag) is { } fragment ? Locate(fragment, entry.Value(PlaceTag, 1) ?? 0) : null);
        var landmarks = ReadLandmarks(database);

        var documents = _parts.Select(part =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new EpubDraftDocument(part.Path, Parse(part.Content, part.Path, cancellationToken));
        }).ToList();
        foreach (var document in documents) ResolveLinks(document.Content);
        foreach (var document in documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LoadFlows(document.Content);
            NameLinkedElements(document.Content);
            KindlePages.Finish(document.Content, _title, [], _viewport);
        }
        ReadStyles(cancellationToken);

        return new KindleDraft(documents, _flowFiles, contents.Count > 0 ? contents : KindleContents.FromHeadings(documents), landmarks);
    }

    private XDocument Parse(byte[] content, string name, CancellationToken cancellationToken)
    {
        var text = _header.Encoding.GetString(content);
        try
        {
            return BookXml.Parse(text, BookArchiveLimits.Default, name);
        }
        catch (BookFileException)
        {
            return MarkupReader.ReadPages(text, cancellationToken)[0];
        }
    }

    private List<EpubLandmark> ReadLandmarks(PalmDatabase database)
    {
        var index = KindleIndex.Read(database, _header.GuideIndex);
        var landmarks = new List<EpubLandmark>();
        foreach (var entry in index.Entries)
        {
            if (KindleLandmarks.TypeOf(entry.Name) is not { } type || landmarks.Any(landmark => landmark.Type == type)) continue;
            if ((entry.Value(PlaceTag) ?? entry.Value(LandmarkFragmentTag)) is not { } fragment || Locate(fragment, 0) is not { } target) continue;
            var title = index.Label(entry.Value(LandmarkLabelTag)) is { } label ? Xhtml.Clean(_header.Encoding.GetString(label)).Trim() : "";
            landmarks.Add(new EpubLandmark(type, title.Length == 0 ? null : title, target.Path, target.Fragment));
        }
        return landmarks;
    }

    private (string Path, string? Fragment)? Locate(int fragment, int offset)
    {
        if (fragment < 0 || fragment >= _fragmentPositions.Count) return null;
        var position = _fragmentPositions[fragment] + (long)offset;
        var part = _parts.FirstOrDefault(part => position >= part.Start && position < part.Start + part.Content.Length)
            ?? _parts.LastOrDefault(part => part.Start <= _fragmentPositions[fragment]);
        return part is null ? null : (part.Path, IdBefore(part.Content, (int)Math.Min(position - part.Start, part.Content.Length)));
    }

    private string? IdBefore(byte[] content, int position)
    {
        var nextOpen = content.AsSpan(position).IndexOf((byte)'<');
        var nextClose = content.AsSpan(position).IndexOf((byte)'>');
        var end = nextClose >= 0 && (nextOpen == 0 || nextOpen < 0 || nextClose < nextOpen) ? position + nextClose + 1 : position;
        while (end > 0)
        {
            var close = content.AsSpan(0, end).LastIndexOf((byte)'>');
            var open = close < 0 ? -1 : content.AsSpan(0, close).LastIndexOf((byte)'<');
            if (open < 0) return null;
            end = open;

            var tag = Encoding.Latin1.GetString(content, open, close - open + 1);
            if (tag.StartsWith("<body", StringComparison.OrdinalIgnoreCase)) return null;
            if (tag.StartsWith("</", StringComparison.Ordinal) || tag.StartsWith("<meta", StringComparison.OrdinalIgnoreCase)) continue;
            var id = IdAttribute().Match(tag);
            if (!id.Success && tag.StartsWith("<a ", StringComparison.OrdinalIgnoreCase)) id = NameAttribute().Match(tag);
            if (id.Success) return _header.Encoding.GetString(Encoding.Latin1.GetBytes(id.Groups[1].Value));
            if (AidAttribute().Match(tag) is not { Success: true } aid) continue;
            _linkedAids.Add(aid.Groups[1].Value);
            return AidPrefix + aid.Groups[1].Value;
        }
        return null;
    }

    private void ResolveLinks(XDocument document)
    {
        foreach (var attribute in document.Descendants().Attributes().Where(attribute => attribute.Name.LocalName == "href"))
        {
            if (!attribute.Value.StartsWith("kindle:pos:", StringComparison.OrdinalIgnoreCase)) continue;
            var match = PositionLink().Match(attribute.Value);
            var target = match.Success ? Locate(FromBase32(match.Groups[1].Value), FromBase32(match.Groups[2].Value)) : null;
            attribute.Value = target is null ? "#" : Path.GetFileName(target.Value.Path) + (target.Value.Fragment is null ? "" : "#" + Uri.EscapeDataString(target.Value.Fragment));
        }
    }

    private void NameLinkedElements(XDocument document)
    {
        foreach (var element in document.Descendants().ToList())
        {
            if (element.Attribute("aid") is { } aid)
            {
                if (_linkedAids.Contains(aid.Value) && element.Attribute("id") is null) element.SetAttributeValue("id", AidPrefix + aid.Value);
                aid.Remove();
            }
            if (element.IsNamed("a") && element.Attribute("name") is { } name)
            {
                if (element.Attribute("id") is null && name.Value.Length > 0) element.SetAttributeValue("id", name.Value);
                name.Remove();
            }
            if (element.Attribute("data-AmznPageBreak") is { } pageBreak)
            {
                element.SetAttributeValue("style", $"page-break-after:{pageBreak.Value};{element.Attribute("style")?.Value}");
            }
        }
    }

    private void LoadFlows(XDocument document)
    {
        foreach (var picture in document.Descendants().Where(element => element.IsNamed("img")).ToList())
        {
            if (picture.Attr("src") is not { } source || FlowNumber(source) is not { } flow || ReadSvg(flow) is not { } svg) continue;
            if (svg.DescendantsNamed("image").Any())
            {
                _inlineDrawings += _flows[flow].Length;
                if (_inlineDrawings > AllInlineDrawings) throw Damaged();
                picture.ReplaceWith(svg);
            }
            else picture.SetAttributeValue("src", "../" + AddDrawing(flow, svg));
        }

        foreach (var attribute in document.Descendants().Attributes().Where(attribute => attribute.Value.Contains("kindle:", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            attribute.Value = ReplaceReferences(attribute.Value);
            if (attribute.Value.Length == 0) attribute.Remove();
        }
        foreach (var style in document.DescendantsNamed("style")) style.Value = ReplaceReferences(WithoutCdata(style.Value));
    }

    private XElement? ReadSvg(int flow)
    {
        if (flow < 1 || flow >= _flows.Count) return null;
        var text = _header.Encoding.GetString(_flows[flow]);
        var start = text.IndexOf("<svg", StringComparison.OrdinalIgnoreCase);
        if (start < 0) return null;
        try
        {
            return BookXml.Parse(text[start..], BookArchiveLimits.Default, "A drawing").Root;
        }
        catch (BookFileException)
        {
            return MarkupReader.ReadPages(text[start..], CancellationToken.None)[0].DescendantsNamed("svg").FirstOrDefault();
        }
    }

    private string AddDrawing(int flow, XElement svg)
    {
        if (_flowPaths.TryGetValue(flow, out var path)) return path;
        path = $"images/drawing{flow:0000}.svg";
        _flowPaths[flow] = path;
        var content = Encoding.UTF8.GetBytes(svg.ToString(SaveOptions.DisableFormatting));
        _flowFiles.Add(new EpubDraftFile(path, "image/svg+xml", () => content));
        return path;
    }

    private string ReplaceReferences(string text) => Reference().Replace(text, match =>
    {
        var number = FromBase32(match.Groups[2].Value);
        if (match.Groups[1].Value.Equals("embed", StringComparison.OrdinalIgnoreCase))
        {
            return _resources.Use(number) is { } resource ? "../" + resource.Path : "";
        }
        if (number < 1 || number >= _flows.Count) return "";
        if (!_flowPaths.TryGetValue(number, out var path))
        {
            path = $"styles/style{number:0000}.css";
            _flowPaths[number] = path;
            _unreadStyles.Enqueue((number, path));
        }
        return "../" + path;
    });

    private void ReadStyles(CancellationToken cancellationToken)
    {
        while (_unreadStyles.TryDequeue(out var style))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var content = Encoding.UTF8.GetBytes(ReplaceReferences(WithoutCdata(_header.Encoding.GetString(_flows[style.Flow]))));
            _flowFiles.Add(new EpubDraftFile(style.Path, "text/css", () => content));
        }
    }

    private static string WithoutCdata(string css) => CdataMarker().Replace(css, "");

    private static int? FlowNumber(string source) =>
        Reference().Match(source) is { Success: true } match && match.Groups[1].Value.Equals("flow", StringComparison.OrdinalIgnoreCase)
            ? FromBase32(match.Groups[2].Value)
            : null;

    internal static int FromBase32(string text)
    {
        long value = 0;
        foreach (var character in text)
        {
            value = value * 32 + (char.IsAsciiDigit(character) ? character - '0' : char.ToUpperInvariant(character) - 'A' + 10);
            if (value > int.MaxValue) return int.MaxValue;
        }
        return (int)value;
    }

    private static BookFileException Damaged() => new(BookFileProblem.Damaged, "The Kindle book's chapters are damaged.");

    [GeneratedRegex("kindle:pos:fid:([0-9A-V]+):off:([0-9A-V]+)", RegexOptions.IgnoreCase)]
    private static partial Regex PositionLink();

    [GeneratedRegex("""kindle:(embed|flow):([0-9A-V]+)(?:\?[^'")\s]*)?""", RegexOptions.IgnoreCase)]
    private static partial Regex Reference();

    [GeneratedRegex("""\sid\s*=\s*['"]([^'"]+)['"]""", RegexOptions.IgnoreCase)]
    private static partial Regex IdAttribute();

    [GeneratedRegex("""\sname\s*=\s*['"]([^'"]+)['"]""", RegexOptions.IgnoreCase)]
    private static partial Regex NameAttribute();

    [GeneratedRegex("""\said\s*=\s*['"]([^'"]+)['"]""", RegexOptions.IgnoreCase)]
    private static partial Regex AidAttribute();

    [GeneratedRegex(@"/\*\s*<!\[CDATA\[\s*\*/|/\*\s*\]\]>\s*\*/|<!\[CDATA\[|\]\]>")]
    private static partial Regex CdataMarker();

    private sealed record Part(string Path, int Start, byte[] Content);
}
