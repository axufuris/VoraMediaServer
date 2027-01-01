using System.Collections.Frozen;
using System.Net;
using System.Xml;
using System.Xml.Linq;
using Vora.Application.Books.Files.Epub;

namespace Vora.Application.Books.Files;

internal sealed class MarkupReader
{
    public const string AnchorTag = "vora-anchor";
    private const string PageBreakTag = "mbp:pagebreak";
    private const int DeepestElement = 200;

    private static readonly FrozenSet<string> Void = Names("area base br col embed hr img input link meta param source track wbr", AnchorTag);
    private static readonly FrozenSet<string> Formatting = Names("a b big code em font i s small strike strong sub sup tt u");
    private static readonly FrozenSet<string> Blocks = Names(
        "address article aside blockquote center dd details dir div dl dt fieldset figcaption figure footer form h1 h2 h3 h4 h5 h6 header hr li main menu nav ol p pre section table ul",
        PageBreakTag);
    private static readonly FrozenSet<string> HeadOnly = Names("base guide link meta style title");
    private static readonly FrozenSet<string> Dropped = Names("script noscript iframe object applet embed");
    private static readonly FrozenSet<string> ParagraphScope = Names("body caption td th table button");
    private static readonly FrozenDictionary<string, (string[] Closes, string[] Scope)> ImpliedEnds =
        new Dictionary<string, (string[], string[])>
        {
            ["li"] = (["li"], ["ul", "ol", "menu", "dir"]),
            ["dt"] = (["dt", "dd"], ["dl"]),
            ["dd"] = (["dt", "dd"], ["dl"]),
            ["tr"] = (["tr"], ["table"]),
            ["td"] = (["td", "th"], ["tr", "table"]),
            ["th"] = (["td", "th"], ["tr", "table"]),
            ["tbody"] = (["tbody", "thead", "tfoot"], ["table"]),
            ["tfoot"] = (["tbody", "thead", "tfoot"], ["table"]),
            ["thead"] = (["tbody", "thead", "tfoot"], ["table"]),
            ["option"] = (["option"], ["select"])
        }.ToFrozenDictionary();
    private static readonly FrozenDictionary<string, string> SvgNames =
        new[]
        {
            "viewBox", "preserveAspectRatio", "linearGradient", "radialGradient", "gradientUnits", "gradientTransform",
            "clipPath", "clipPathUnits", "textPath", "textLength", "patternUnits", "patternTransform", "spreadMethod", "markerWidth", "markerHeight"
        }.ToFrozenDictionary(name => name.ToLowerInvariant());

    private readonly string _text;
    private readonly List<XDocument> _pages = [];
    private readonly List<XElement> _open = [];
    private readonly List<XElement> _pending = [];
    private XElement _html = new(Xhtml.Name("html"));
    private XElement _head = new(Xhtml.Name("head"));
    private XElement _body = new(Xhtml.Name("body"));
    private XElement? _openHead;
    private int _position;
    private int _tooDeep;

    private MarkupReader(string text)
    {
        _text = text;
    }

    public static IReadOnlyList<XDocument> ReadPages(string text, CancellationToken cancellationToken)
    {
        var reader = new MarkupReader(text);
        reader.StartPage();
        while (reader._position < text.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            reader.ReadNext();
        }
        return reader._pages;
    }

    private XElement Current => _openHead ?? _open[^1];

    private static FrozenSet<string> Names(string names, params string[] more) =>
        names.Split(' ').Concat(more).ToFrozenSet(StringComparer.Ordinal);

    private void StartPage()
    {
        _html = new XElement(_html.Name, _html.Attributes());
        _head = new XElement(_head.Name);
        _body = new XElement(_body.Name, _body.Attributes());
        _html.Add(_head, _body);
        _pages.Add(new XDocument(_html));

        var chain = _open.Skip(1).ToList();
        _open.Clear();
        _open.Add(_body);
        foreach (var element in chain) Push(CopyWithoutId(element));
    }

    private void ReadNext()
    {
        var tag = _text.IndexOf('<', _position);
        if (tag < 0) tag = _text.Length;
        if (tag > _position)
        {
            AddText(_text[_position..tag]);
            _position = tag;
            return;
        }

        if (At("<!--"))
        {
            SkipPast("-->", 4);
        }
        else if (At("<![CDATA["))
        {
            var start = _position + 9;
            SkipPast("]]>", 9);
            AddText(WebUtility.HtmlEncode(_text[start..Math.Max(start, _position - 3)]));
        }
        else if (At("<!") || At("<?"))
        {
            SkipPast(">", 2);
        }
        else if (At("</") && _position + 2 < _text.Length && char.IsAsciiLetter(_text[_position + 2]))
        {
            _position += 2;
            var name = ReadName();
            SkipPast(">", 0);
            EndTag(name);
        }
        else if (_position + 1 < _text.Length && char.IsAsciiLetter(_text[_position + 1]))
        {
            _position++;
            ReadStartTag();
        }
        else
        {
            AddText("&lt;");
            _position++;
        }
    }

    private bool At(string text) => string.CompareOrdinal(_text, _position, text, 0, text.Length) == 0;

    private void SkipPast(string end, int from)
    {
        var found = _text.IndexOf(end, Math.Min(_text.Length, _position + from), StringComparison.Ordinal);
        _position = found < 0 ? _text.Length : found + end.Length;
    }

    private string ReadName()
    {
        var start = _position;
        while (_position < _text.Length && !char.IsWhiteSpace(_text[_position]) && _text[_position] is not ('>' or '/' or '=' or '<')) _position++;
        return _text[start.._position].ToLowerInvariant();
    }

    private void ReadStartTag()
    {
        var name = ReadName();
        var attributes = new List<(string Name, string Value)>();
        var closesItself = false;
        while (_position < _text.Length)
        {
            var next = _text[_position];
            if (next == '>')
            {
                _position++;
                break;
            }
            if (next == '<') break;
            closesItself = next == '/' || closesItself && char.IsWhiteSpace(next);
            if (char.IsWhiteSpace(next) || next is '/' or '=')
            {
                _position++;
                continue;
            }
            var attribute = ReadName();
            attributes.Add((attribute, ReadValue()));
        }

        if (Dropped.Contains(name))
        {
            if (!closesItself && !Void.Contains(name)) SkipElement(name);
            return;
        }
        if (name is "style" or "title" && !closesItself)
        {
            AddHeadText(name, attributes, ReadRawText(name));
            return;
        }
        StartTag(name, attributes, closesItself);
    }

    private string ReadValue()
    {
        var start = _position;
        while (_position < _text.Length && char.IsWhiteSpace(_text[_position])) _position++;
        if (_position >= _text.Length || _text[_position] != '=')
        {
            _position = start;
            return "";
        }

        _position++;
        while (_position < _text.Length && char.IsWhiteSpace(_text[_position])) _position++;
        if (_position >= _text.Length) return "";

        var quote = _text[_position];
        if (quote is '"' or '\'')
        {
            var end = _text.IndexOf(quote, _position + 1);
            if (end < 0) end = _text.Length;
            var value = _text[(_position + 1)..end];
            _position = Math.Min(_text.Length, end + 1);
            return Decode(value);
        }

        start = _position;
        while (_position < _text.Length && !char.IsWhiteSpace(_text[_position]) && _text[_position] != '>') _position++;
        return Decode(_text[start.._position]);
    }

    private string ReadRawText(string name)
    {
        var start = _position;
        var end = _text.IndexOf("</" + name, _position, StringComparison.OrdinalIgnoreCase);
        if (end < 0) end = _text.Length;
        _position = end;
        SkipPast(">", 0);
        return _text[start..end];
    }

    private void SkipElement(string name) => ReadRawText(name);

    private void AddHeadText(string name, List<(string Name, string Value)> attributes, string text)
    {
        var element = Create(name, attributes);
        element.Add(Xhtml.Clean(name == "title" ? Decode(text) : text));
        _head.Add(element);
    }

    private void StartTag(string name, List<(string Name, string Value)> attributes, bool closesItself)
    {
        switch (name)
        {
            case "html":
                SetMissing(_html, attributes);
                return;
            case "head":
                _openHead = _head;
                return;
            case "body":
                _openHead = null;
                SetMissing(_body, attributes);
                return;
            case "guide" or "reference":
                return;
            case PageBreakTag:
                BreakPage();
                return;
        }

        if (HeadOnly.Contains(name))
        {
            _head.Add(Create(name, attributes));
            return;
        }
        if (name.Contains(':') && !name.StartsWith("svg:", StringComparison.Ordinal)) return;

        _openHead = null;
        if (name == AnchorTag)
        {
            Current.Add(Create("span", attributes));
            return;
        }

        if (Blocks.Contains(name)) CloseUpTo(["p"], ParagraphScope.Contains);
        if (ImpliedEnds.TryGetValue(name, out var implied)) CloseUpTo(implied.Closes, implied.Scope.Contains);
        if (name == "a")
        {
            _pending.RemoveAll(element => element.Name.LocalName == "a");
            EndFormatting("a");
        }
        if (!Blocks.Contains(name) && !ImpliedEnds.ContainsKey(name)) ReopenPending();

        var created = Create(name, attributes);
        if (Void.Contains(name) || closesItself && !Formatting.Contains(name) && !Blocks.Contains(name))
        {
            Current.Add(created);
        }
        else if (closesItself)
        {
            if (created.HasAttributes) Current.Add(created);
        }
        else
        {
            Push(created);
        }
    }

    private void Push(XElement element)
    {
        if (_open.Count >= DeepestElement)
        {
            _tooDeep++;
            return;
        }
        Current.Add(element);
        _open.Add(element);
    }

    private void EndTag(string name)
    {
        if (name == "head")
        {
            _openHead = null;
            return;
        }
        if (name is "html" or "body" or "guide" or "reference" || Void.Contains(name)) return;
        if (_tooDeep > 0)
        {
            _tooDeep--;
            return;
        }

        if (Formatting.Contains(name))
        {
            var waiting = _pending.FindLastIndex(element => element.Name.LocalName == name);
            if (waiting >= 0) _pending.RemoveAt(waiting);
            else EndFormatting(name);
            return;
        }
        var isInline = !Blocks.Contains(name) && !ImpliedEnds.ContainsKey(name);
        var isTable = name is "table" or "tbody" or "thead" or "tfoot" or "tr" or "td" or "th";
        CloseUpTo([name], scope => isInline && Blocks.Contains(scope) || !isTable && scope is ("td" or "th"));
    }

    private void EndFormatting(string name)
    {
        var index = _open.FindLastIndex(element => element.Name.LocalName == name);
        if (index < 1 || _open.Skip(index + 1).Any(element => element.Name.LocalName is "td" or "th" or "table")) return;

        var formatting = _open[index];
        var block = _open.FindIndex(index + 1, element => Blocks.Contains(element.Name.LocalName));
        if (block < 0)
        {
            var inner = _open.Skip(index + 1).ToList();
            _open.RemoveRange(index, _open.Count - index);
            foreach (var element in inner) Postpone(element);
            return;
        }

        var outer = _open[block];
        outer.Remove();
        formatting.AddAfterSelf(outer);
        var wrapped = CopyWithoutId(formatting);
        var children = outer.Nodes().ToList();
        outer.RemoveNodes();
        wrapped.Add(children);
        outer.Add(wrapped);
        if (!formatting.Nodes().Any() && formatting.Attribute("id") is null) formatting.Remove();
        _open.RemoveRange(index, block - index);
        if (_open[^1] == outer) return;
        _open.Insert(_open.IndexOf(outer) + 1, wrapped);
    }

    private void CloseUpTo(string[] names, Func<string, bool> isScope)
    {
        for (var index = _open.Count - 1; index > 0; index--)
        {
            var name = _open[index].Name.LocalName;
            if (names.Contains(name))
            {
                var closed = _open.Skip(index + 1).ToList();
                _open.RemoveRange(index, _open.Count - index);
                foreach (var element in closed) Postpone(element);
                return;
            }
            if (isScope(name)) return;
        }
    }

    private void Postpone(XElement element)
    {
        var name = element.Name.LocalName;
        if (!Formatting.Contains(name) || name == "a" && element.Attribute("href") is null && element.Attribute("filepos") is null) return;
        var copy = CopyWithoutId(element);
        if (!_pending.Any(waiting => XNode.DeepEquals(waiting, copy))) _pending.Add(copy);
    }

    private void ReopenPending()
    {
        if (_pending.Count == 0) return;
        var waiting = _pending.ToList();
        _pending.Clear();
        foreach (var element in waiting) Push(element);
    }

    private void BreakPage()
    {
        CloseUpTo(["p"], ParagraphScope.Contains);
        if (_body.Value.AsSpan().Trim().Length > 0 || _body.Descendants().Any(element => element.Name.LocalName is "img" or "svg" or "hr"))
        {
            StartPage();
        }
    }

    private void AddText(string text)
    {
        text = Xhtml.Clean(Decode(text));
        if (text.Length == 0) return;
        if (_openHead is not null)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            _openHead = null;
        }
        if (!string.IsNullOrWhiteSpace(text)) ReopenPending();
        Current.Add(new XText(text));
    }

    private XElement Create(string name, List<(string Name, string Value)> attributes)
    {
        var ns = Current.Name.Namespace;
        if (name.StartsWith("svg:", StringComparison.Ordinal)) name = name[4..];
        if (name == "svg") ns = Xhtml.Svg;
        else if (name == "math") ns = Xhtml.MathMl;
        else if (ns == Xhtml.Svg && Current.Name.LocalName == "foreignobject" || ns != Xhtml.Svg && ns != Xhtml.MathMl) ns = Xhtml.Html;
        if (ns == Xhtml.Svg) name = SvgNames.GetValueOrDefault(name, name);

        var element = new XElement(ns + Safe(name));
        SetMissing(element, attributes);
        return element;
    }

    private static void SetMissing(XElement element, List<(string Name, string Value)> attributes)
    {
        foreach (var (name, value) in attributes)
        {
            XName? target = name switch
            {
                "xml:lang" => XNamespace.Xml + "lang",
                "epub:type" => Xhtml.Ops + "type",
                "xlink:href" => Xhtml.XLink + "href",
                _ when name.Contains(':') || name.StartsWith("on", StringComparison.Ordinal) || name is "xmlns" or "" => null,
                _ => Safe(element.Name.Namespace == Xhtml.Svg ? SvgNames.GetValueOrDefault(name, name) : name)
            };
            if (target is not null && element.Attribute(target) is null) element.SetAttributeValue(target, Xhtml.Clean(value));
        }
    }

    private static string Safe(string name)
    {
        try
        {
            return XmlConvert.VerifyNCName(name);
        }
        catch (XmlException)
        {
            return XmlConvert.EncodeLocalName(name) ?? "span";
        }
    }

    private static XElement CopyWithoutId(XElement element)
    {
        var copy = new XElement(element.Name, element.Attributes());
        copy.SetAttributeValue("id", null);
        return copy;
    }

    private static string Decode(string text)
    {
        if (!text.Contains('&') && !text.AsSpan().ContainsAnyInRange('\u0080', '\u009F')) return text;
        return string.Concat(WebUtility.HtmlDecode(text).Select(character => character is >= '\u0080' and <= '\u009F'
            ? BookXml.Windows1252.GetString([(byte)character])
            : character.ToString()));
    }
}
