using System.Collections.Frozen;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Vora.Application.Books.Files;
using Vora.Application.Books.Files.Epub;

namespace Vora.Application.Books.Reading.Documents;

internal sealed partial class ReadingDocumentBuilder
{
    private const int PictureWeight = 500;
    private const int DeepestIndent = 12;

    private static readonly FrozenSet<string> Blocks = Names(
        "html body address article aside blockquote caption center dd details div dl dt figcaption figure footer h1 h2 h3 h4 h5 h6 header hgroup li main nav ol p pre section summary table tbody td tfoot th thead tr ul");
    private static readonly FrozenSet<string> Skipped = Names("head style link meta title audio video source rp rt rtc col colgroup map area");
    private static readonly FrozenSet<string> Notes = Names("footnote endnote rearnote doc-footnote doc-endnote");

    private readonly string _path;
    private readonly string _folder;
    private readonly PageStyles _styles;
    private readonly Func<string, ReadingImage?> _picture;
    private readonly CancellationToken _cancellationToken;
    private readonly bool _keepsNotesInPlace;

    private readonly FlowText _text = new();
    private readonly List<XElement> _noteElements = [];
    private readonly List<(string Id, int From, int To)> _marks = [];
    private readonly List<(int Start, int Id)> _sentences = [];
    private readonly SortedSet<string> _scripts = new(StringComparer.Ordinal);
    private List<(int Start, ReadingBlock Block)> _blocks = [];
    private Setting? _setting;
    private string? _language;
    private bool _isRightToLeft;
    private string? _marker;
    private bool _startsPage;
    private bool _hasGap;
    private bool _isInCell;
    private int _total;

    private ReadingDocumentBuilder(string path, PageStyles styles, Func<string, ReadingImage?> picture, bool keepsNotesInPlace, CancellationToken cancellationToken)
    {
        _path = path;
        _folder = EpubPath.Folder(path);
        _styles = styles;
        _picture = picture;
        _keepsNotesInPlace = keepsNotesInPlace;
        _cancellationToken = cancellationToken;
    }

    private sealed record Setting
    {
        public TextFormat Format { get; init; } = TextFormat.Plain;
        public string? TextAlign { get; init; }
        public int HeadingLevel { get; init; }
        public int Quote { get; init; }
        public int Indent { get; init; }
        public bool IsPreformatted { get; init; }
        public bool IsCaption { get; init; }
        public bool HasMarkers { get; init; } = true;
        public string? Language { get; init; }
        public bool IsRightToLeft { get; init; }
    }

    public static ReadingDocument Build(XElement page, string path, PageStyles styles, Func<string, ReadingImage?> picture, CancellationToken cancellationToken)
    {
        var document = new ReadingDocumentBuilder(path, styles, picture, false, cancellationToken).Build(page);
        return document.Blocks.Count == 0 && document.Notes is not null
            ? new ReadingDocumentBuilder(path, styles, picture, true, cancellationToken).Build(page)
            : document;
    }

    private ReadingDocument Build(XElement page)
    {
        var body = page.Element(Xhtml.Name("body"));
        _language = (body is null ? null : Language(body)) ?? Language(page);
        _isRightToLeft = Direction(body, Direction(page, false));
        Visit(page, new Setting { Language = _language, IsRightToLeft = _isRightToLeft });
        Flush();

        var main = _blocks;
        var length = Math.Max(1, _total);
        var anchors = Anchors(main);
        var notes = _noteElements.Select(Note).Where(note => note.Blocks.Count > 0).ToList();
        return new ReadingDocument
        {
            Href = EbookAddresses.Href(_path),
            Language = _language,
            IsRightToLeft = _isRightToLeft,
            Scripts = _scripts.Count == 0 ? null : [.. _scripts],
            Blocks = [.. main.Select(item => item.Block with { At = Math.Round((double)item.Start / length, 5) })],
            Notes = notes.Count == 0 ? null : notes,
            Anchors = anchors.Count == 0 ? null : anchors
        };
    }

    private ReadingNote Note(XElement element)
    {
        _blocks = [];
        _marker = null;
        _startsPage = _hasGap = false;
        var setting = Apply(element, new Setting { Language = _language, IsRightToLeft = _isRightToLeft });
        foreach (var node in element.Nodes()) Visit(node, setting);
        Flush();
        return new ReadingNote(element.Attr("id") ?? "", [.. _blocks.Select(item => item.Block)]);
    }

    private List<ReadingAnchor> Anchors(List<(int Start, ReadingBlock Block)> blocks)
    {
        var anchors = new List<ReadingAnchor>();
        if (blocks.Count == 0) return anchors;
        foreach (var (id, from, to) in _marks.DistinctBy(mark => mark.Id).OrderBy(mark => mark.From))
        {
            var block = Math.Max(0, LastAtOrBefore(blocks, item => item.Start, from));
            var end = block + 1 < blocks.Count ? blocks[block + 1].Start : int.MaxValue;
            var first = LastAtOrBefore(_sentences, item => item.Start, from);
            var hasSentence = first >= 0 && _sentences[first].Start >= blocks[block].Start && _sentences[first].Start < end;
            var last = to > from ? LastAtOrBefore(_sentences, item => item.Start, to - 1) : first;
            anchors.Add(new ReadingAnchor(id, block)
            {
                Sentence = hasSentence ? _sentences[first].Id : null,
                LastSentence = hasSentence && last > first ? _sentences[last].Id : null
            });
        }
        return anchors;
    }

    private static int LastAtOrBefore<T>(List<T> items, Func<T, int> start, int offset)
    {
        var low = 0;
        var high = items.Count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (start(items[middle]) <= offset) low = middle + 1;
            else high = middle;
        }
        return low - 1;
    }

    private void Visit(XNode node, Setting setting)
    {
        if (node is XText text)
        {
            AddText(text.Value, setting);
            return;
        }
        if (node is not XElement element) return;

        _cancellationToken.ThrowIfCancellationRequested();
        var name = element.Name.LocalName;
        if (element.Name.Namespace == Xhtml.Svg)
        {
            VisitDrawing(element, setting);
            return;
        }
        if (element.Name.Namespace == Xhtml.MathMl)
        {
            AddText(element.Attr("alttext") ?? element.Text() ?? "", setting);
            return;
        }
        if (Skipped.Contains(name) || element.Attribute("hidden") is not null) return;

        var values = _styles.Of(element);
        if (values.GetValueOrDefault("display") == "none" || values.GetValueOrDefault("visibility") == "hidden") return;
        if (!_keepsNotesInPlace && IsHiddenNote(element))
        {
            _noteElements.Add(element);
            return;
        }

        var isBlock = Blocks.Contains(name) || values.GetValueOrDefault("display") is "block" or "list-item" or "table";
        if (isBlock) Flush();
        if (values.GetValueOrDefault("page-break-before") is "always" or "page" or "left" or "right" && _total > 0) _startsPage = true;
        var from = Place;
        if (Is(element, "pagebreak", "doc-pagebreak")) Mark(element, from);
        else
        {
            VisitInside(element, name, Apply(element, setting));
            Mark(element, from);
        }
        if (isBlock) Flush();
    }

    private void VisitInside(XElement element, string name, Setting setting)
    {
        switch (name)
        {
            case "br":
                _setting ??= setting;
                _text.AddLine(setting.Format);
                return;
            case "hr":
                Flush();
                if (!_isInCell) Emit(new ReadingBlock { Kind = ReadingBlockKind.Rule }, 1);
                return;
            case "img":
                AddPicture(element.Attr("src"), element.Attr("alt"), setting);
                return;
            case "ruby":
                VisitRuby(element, setting);
                return;
            case "ol" or "ul":
                VisitList(element, name == "ol", setting);
                return;
            case "table" when !_isInCell && SimpleRows(element) is { } rows:
                VisitTable(element, rows, setting);
                return;
            default:
                foreach (var node in element.Nodes()) Visit(node, setting);
                return;
        }
    }

    private void VisitList(XElement list, bool isOrdered, Setting setting)
    {
        var items = list.Elements().Count(item => item.Name.LocalName == "li");
        var isReversed = list.Attribute("reversed") is not null;
        var number = Number(list.Attr("start")) ?? (isReversed ? items : 1);
        foreach (var node in list.Nodes())
        {
            if (node is not XElement { Name.LocalName: "li" } item)
            {
                Visit(node, setting);
                continue;
            }

            number = Number(item.Attr("value")) ?? number;
            Flush();
            if (setting.HasMarkers && _styles.Of(item).GetValueOrDefault("list-style-type")?.Contains("none") != true)
            {
                _marker = isOrdered ? Ordinal(number, item.Attr("type") ?? list.Attr("type") ?? _styles.Of(list).GetValueOrDefault("list-style-type")) + "." : "•";
            }
            Visit(item, setting);
            _marker = null;
            number += isReversed ? -1 : 1;
        }
    }

    private void VisitRuby(XElement ruby, Setting setting)
    {
        var words = "";
        foreach (var node in ruby.Nodes())
        {
            switch (node)
            {
                case XText text:
                    words += text.Value.Trim();
                    break;
                case XElement { Name.LocalName: "rt" or "rtc" } reading:
                    if (words.Length > 0)
                    {
                        _setting ??= setting;
                        WritingScripts.Add(words, _scripts);
                        _text.AddRuby(words, reading.Value.Trim(), setting.Format);
                    }
                    words = "";
                    break;
                case XElement { Name.LocalName: not "rp" } word:
                    words += word.Value.Trim();
                    break;
            }
        }
        AddText(words, setting);
    }

    private void VisitDrawing(XElement drawing, Setting setting)
    {
        var pictures = drawing.DescendantsAndSelf(Xhtml.Svg + "image").Where(image => image.Attr("href") is not null).ToList();
        var label = (drawing.Element(Xhtml.Svg + "title") ?? drawing.Element(Xhtml.Svg + "desc"))?.Text() ?? drawing.Attr("aria-label");
        var from = Place;
        foreach (var picture in pictures) AddPicture(picture.Attr("href"), label, setting);
        if (pictures.Count == 0) AddPicture(null, label ?? drawing.Text(), setting);
        Mark(drawing, from);
    }

    private void VisitTable(XElement table, List<XElement> rows, Setting setting)
    {
        foreach (var caption in table.Elements(Xhtml.Name("caption"))) Visit(caption, setting);
        var start = _total;
        var cells = new List<IReadOnlyList<ReadingCell>>();
        _isInCell = true;
        foreach (var row in rows)
        {
            var from = Place;
            var line = new List<ReadingCell>();
            foreach (var element in CellsOf(row))
            {
                var cellFrom = Place;
                var cellSetting = Apply(element, Apply(row, setting));
                foreach (var node in element.Nodes()) Visit(node, cellSetting);
                Mark(element, cellFrom);
                line.Add(new ReadingCell(TakeSentences())
                {
                    IsHeader = element.Name.LocalName == "th",
                    Columns = Span(element.Attr("colspan")),
                    Rows = Span(element.Attr("rowspan")),
                    Align = Alignment(cellSetting)
                });
            }
            Mark(row, from);
            cells.Add(line);
        }
        _isInCell = false;
        if (cells.Any(row => row.Any(cell => cell.Sentences.Count > 0))) Add(start, new ReadingBlock { Kind = ReadingBlockKind.Table, Rows = cells, Quote = setting.Quote, Indent = setting.Indent });
    }

    private static List<XElement>? SimpleRows(XElement table)
    {
        if (table.Descendants().Any(element => element.Name.LocalName is "table" or "img" or "image")) return null;
        var rows = table.Descendants(Xhtml.Name("tr")).ToList();
        return rows.Any(row => CellsOf(row).Skip(1).Any()) ? rows : null;
    }

    private static IEnumerable<XElement> CellsOf(XElement row) => row.Elements().Where(cell => cell.Name.LocalName is "td" or "th");

    private void AddText(string text, Setting setting)
    {
        var before = _text.Length;
        _text.Add(text, setting.Format, setting.IsPreformatted);
        if (_text.Length == before) return;
        _setting ??= setting;
        WritingScripts.Add(text, _scripts);
    }

    private void AddPicture(string? address, string? label, Setting setting)
    {
        var alt = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
        var image = address is null || EbookAddresses.IsInlinePicture(address) || EpubPath.Resolve(_folder, address) is not { } path ? null : _picture(path);
        if (image is null && alt is null) return;
        _setting ??= setting;
        _text.AddPicture((image ?? new ReadingImage()) with { Alt = alt }, setting.Format);
    }

    private void Flush()
    {
        var setting = _setting;
        if (_isInCell)
        {
            _text.EndLine();
            return;
        }
        _setting = null;
        if (setting is null || _text.Length == 0)
        {
            _text.Clear();
            return;
        }

        if (!_text.HasWords)
        {
            var pictures = _text.Pictures.ToList();
            if (pictures.Count == 0) _hasGap = true;
            _text.Clear();
            foreach (var picture in pictures) Emit(Placed(new ReadingBlock { Kind = ReadingBlockKind.Image, Image = picture }, setting), PictureWeight);
            return;
        }

        var start = _total;
        var kind = setting.HeadingLevel > 0 ? ReadingBlockKind.Heading : setting.IsPreformatted ? ReadingBlockKind.Preformatted : ReadingBlockKind.Paragraph;
        Add(start, Placed(new ReadingBlock { Kind = kind, Level = setting.HeadingLevel, Sentences = TakeSentences() }, setting));
    }

    private ReadingBlock Placed(ReadingBlock block, Setting setting) => block with
    {
        Quote = setting.Quote,
        Indent = setting.Indent,
        IsCaption = setting.IsCaption,
        Align = Alignment(setting),
        Language = setting.Language == _language ? null : setting.Language,
        IsRightToLeft = setting.IsRightToLeft == _isRightToLeft ? null : setting.IsRightToLeft
    };

    private void Emit(ReadingBlock block, int weight)
    {
        Add(_total, block);
        _total += weight;
    }

    private void Add(int start, ReadingBlock block)
    {
        _blocks.Add((start, block with { Marker = _marker, StartsPage = _startsPage, HasGapBefore = _hasGap && _blocks.Count > 0 }));
        _marker = null;
        _startsPage = _hasGap = false;
    }

    private List<ReadingSentence> TakeSentences()
    {
        var sentences = new List<ReadingSentence>();
        if (_text.HasWords || _text.HasPictures)
        {
            foreach (var (start, runs) in _text.Sentences())
            {
                sentences.Add(new ReadingSentence(_sentences.Count, runs));
                _sentences.Add((_total + start, _sentences.Count));
            }
        }
        _total += _text.Length + 1;
        _text.Clear();
        _setting = null;
        return sentences;
    }

    private int Place => _total + _text.Length;

    private void Mark(XElement element, int from)
    {
        if (element.Attr("id") is { Length: > 0 } id) _marks.Add((id, from, Place));
    }

    private Setting Apply(XElement element, Setting setting)
    {
        var name = element.Name.LocalName;
        var format = setting.Format;
        setting = name switch
        {
            "h1" or "h2" or "h3" or "h4" or "h5" or "h6" => setting with { HeadingLevel = name[1] - '0' },
            "blockquote" => setting with { Quote = Math.Min(DeepestIndent, setting.Quote + 1) },
            "ol" or "ul" or "dd" => setting with { Indent = Math.Min(DeepestIndent, setting.Indent + 1), HasMarkers = true },
            "pre" => setting with { IsPreformatted = true },
            "figcaption" or "caption" => setting with { IsCaption = true },
            "center" => setting with { TextAlign = "center" },
            _ => setting
        };
        format = name switch
        {
            "b" or "strong" or "th" or "dt" => format with { Bold = true },
            "i" or "em" or "cite" or "dfn" or "var" or "address" => format with { Italic = true },
            "u" or "ins" => format with { Underline = true },
            "s" or "strike" or "del" => format with { Strike = true },
            "code" or "kbd" or "samp" or "tt" or "pre" => format with { Mono = true },
            "sup" => format with { Raise = ReadingRaise.Superscript },
            "sub" => format with { Raise = ReadingRaise.Subscript },
            "a" => Linked(element, format),
            _ => format
        };

        if (element.Attr("align")?.Trim().ToLowerInvariant() is { Length: > 0 } align && name is not ("img" or "table")) setting = setting with { TextAlign = align };
        foreach (var (property, value) in _styles.Of(element))
        {
            switch (property)
            {
                case "font-style":
                    format = format with { Italic = value is "italic" || value.StartsWith("oblique", StringComparison.Ordinal) || value == "inherit" && format.Italic };
                    break;
                case "font-weight" when value != "inherit":
                    format = format with { Bold = value is "bold" or "bolder" || Number(value) >= 600 };
                    break;
                case "font-variant" or "text-transform" when value != "inherit":
                    format = format with { Capitals = value.Contains("small-caps", StringComparison.Ordinal) || value == "uppercase" || format.Capitals && !value.Contains("normal") && value != "none" };
                    break;
                case "font-family":
                    format = format with { Mono = value.Contains("monospace", StringComparison.Ordinal) };
                    break;
                case "text-decoration":
                    format = format with { Underline = format.Underline || value.Contains("underline", StringComparison.Ordinal), Strike = format.Strike || value.Contains("line-through", StringComparison.Ordinal) };
                    break;
                case "vertical-align":
                    format = format with { Raise = value switch { "super" => ReadingRaise.Superscript, "sub" => ReadingRaise.Subscript, "baseline" => ReadingRaise.None, _ => format.Raise } };
                    break;
                case "text-align" when value != "inherit":
                    setting = setting with { TextAlign = value };
                    break;
                case "white-space":
                    setting = setting with { IsPreformatted = value is "pre" or "pre-wrap" or "pre-line" or "break-spaces" };
                    break;
                case "list-style-type":
                    setting = setting with { HasMarkers = !value.Contains("none", StringComparison.Ordinal) };
                    break;
            }
        }

        if (setting.HeadingLevel > 0) format = format with { Bold = false };
        return setting with { Format = format, Language = Language(element) ?? setting.Language, IsRightToLeft = Direction(element, setting.IsRightToLeft) };
    }

    private TextFormat Linked(XElement link, TextFormat format)
    {
        if (link.Attr(PageCleaner.WebLinkAttribute) is { } web) return format with { Web = web };
        if (link.Attr("href") is not { Length: > 0 } address) return format;
        var target = address.StartsWith('#') ? _path : EpubPath.Resolve(_folder, address);
        if (target is null) return format;
        var fragment = EpubPath.Fragment(address);
        var isRaised = format.Raise == ReadingRaise.Superscript || link.Descendants().Any(element => element.Name.LocalName == "sup") || _styles.Of(link).GetValueOrDefault("vertical-align") == "super";
        var isNote = Is(link, "noteref", "doc-noteref") || fragment is not null && isRaised && NoteMark().IsMatch(link.Value.Trim());
        return format with { Href = EbookAddresses.Href(target, fragment), IsNote = isNote };
    }

    private ReadingAlignment Alignment(Setting setting) => setting.TextAlign switch
    {
        "center" or "-webkit-center" => ReadingAlignment.Center,
        "end" => ReadingAlignment.End,
        "right" when !setting.IsRightToLeft => ReadingAlignment.End,
        "left" when setting.IsRightToLeft => ReadingAlignment.End,
        _ => ReadingAlignment.Start
    };

    private static bool IsHiddenNote(XElement element) =>
        element.Name.LocalName == "aside"
        && element.Attr("id") is { Length: > 0 }
        && Kinds(element).Any(Notes.Contains);

    private static bool Is(XElement element, string type, string role) => Kinds(element).Any(kind => kind == type || kind == role);

    private static IEnumerable<string> Kinds(XElement element) =>
        $"{element.Attribute(Xhtml.Ops + "type")?.Value} {element.Attribute("role")?.Value}".Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static string? Language(XElement element) =>
        (element.Attribute(XNamespace.Xml + "lang") ?? element.Attribute("lang"))?.Value.Trim() is { Length: > 0 } language ? language : null;

    private bool Direction(XElement? element, bool inherited) =>
        element is null ? inherited : (element.Attribute("dir")?.Value.Trim().ToLowerInvariant() ?? _styles.Of(element).GetValueOrDefault("direction")) switch
        {
            "rtl" => true,
            "ltr" => false,
            _ => inherited
        };

    private static int? Number(string? text) => int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static int Span(string? text) => Number(text) is { } span and > 1 and <= 1000 ? span : 0;

    private static string Ordinal(int number, string? type) => type switch
    {
        "a" or "lower-alpha" or "lower-latin" when number > 0 => Letters(number).ToLowerInvariant(),
        "A" or "upper-alpha" or "upper-latin" when number > 0 => Letters(number),
        "i" or "lower-roman" when number is > 0 and < 4000 => Roman(number).ToLowerInvariant(),
        "I" or "upper-roman" when number is > 0 and < 4000 => Roman(number),
        _ => number.ToString(CultureInfo.InvariantCulture)
    };

    private static string Letters(int number)
    {
        var letters = "";
        for (; number > 0; number = (number - 1) / 26) letters = (char)('A' + (number - 1) % 26) + letters;
        return letters;
    }

    private static string Roman(int number)
    {
        var roman = "";
        foreach (var (value, text) in new[] { (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I") })
        {
            for (; number >= value; number -= value) roman += text;
        }
        return roman;
    }

    private static FrozenSet<string> Names(string names) => names.Split(' ').ToFrozenSet(StringComparer.Ordinal);

    [GeneratedRegex(@"^[\[(]?(?:\d{1,4}|[*†‡§¶]{1,4}|[a-zA-Z]|[ivxl]{1,6})[\])]?$")]
    private static partial Regex NoteMark();
}
