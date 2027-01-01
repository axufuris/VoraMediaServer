using System.Text;
using System.Xml.Linq;
using Vora.Application.Books.Files;
using Vora.Application.Books.Files.Epub;

namespace Vora.Application.Books.Reading.Documents;

internal sealed class PageStyles
{
    private const int MostRules = 2_000;
    private const int MostParts = 8;

    private readonly Dictionary<string, List<Rule>> _rules = new(StringComparer.Ordinal);
    private readonly Dictionary<XElement, Look> _byElement = [];
    private readonly Dictionary<(int Parent, string Own), Look> _looks = [];
    private int _count;

    private sealed record Look(int Number, IReadOnlyDictionary<string, string> Values);

    private sealed record Part(string? Element, string? Id, IReadOnlyList<string> Classes, bool IsChild);

    private sealed record Rule(IReadOnlyList<Part> Parts, int Weight, int Order, IReadOnlyDictionary<string, string> Values);

    public void Add(string css)
    {
        var text = WithoutComments(css);
        var position = 0;
        while (position < text.Length && _count < MostRules)
        {
            var open = Find(text, position, '{', ';');
            if (open < 0) return;
            if (text[open] == ';')
            {
                position = open + 1;
                continue;
            }

            var close = MatchingEnd(text, open);
            var selector = text[position..open].Trim();
            if (!selector.StartsWith('@')) AddRule(selector, text[(open + 1)..close]);
            position = close + 1;
        }
    }

    public IReadOnlyDictionary<string, string> Of(XElement element) => LookOf(element).Values;

    private Look LookOf(XElement element)
    {
        if (_byElement.TryGetValue(element, out var look)) return look;
        var key = (element.Parent is { } parent ? LookOf(parent).Number : -1, $"{element.Name.LocalName}|{element.Attr("id")}|{element.Attr("class")}|{element.Attr("style")}");
        if (!_looks.TryGetValue(key, out look)) _looks[key] = look = new Look(_looks.Count, Read(element));
        return _byElement[element] = look;
    }

    private Dictionary<string, string> Read(XElement element)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rule in Candidates(element).Where(rule => Matches(rule.Parts, element)).Distinct().OrderBy(rule => rule.Weight).ThenBy(rule => rule.Order))
        {
            foreach (var (name, value) in rule.Values) values[name] = value;
        }
        foreach (var (name, value) in Declarations(element.Attr("style") ?? "")) values[name] = value;
        return values;
    }

    private IEnumerable<Rule> Candidates(XElement element)
    {
        IEnumerable<string> keys = [element.Name.LocalName, "*", .. ClassesOf(element).Select(name => "." + name)];
        if (element.Attr("id") is { } id) keys = keys.Append("#" + id);
        return keys.SelectMany(key => _rules.TryGetValue(key, out var rules) ? rules : []);
    }

    private static bool Matches(IReadOnlyList<Part> parts, XElement element)
    {
        if (!Matches(parts[^1], element)) return false;
        var at = element.Parent;
        for (var index = parts.Count - 2; index >= 0; index--)
        {
            var mustBeParent = parts[index + 1].IsChild;
            while (at is not null && !Matches(parts[index], at))
            {
                if (mustBeParent) return false;
                at = at.Parent;
            }
            if (at is null) return false;
            at = at.Parent;
        }
        return true;
    }

    private static bool Matches(Part part, XElement element) =>
        (part.Element is null || part.Element == element.Name.LocalName)
        && (part.Id is null || part.Id == element.Attr("id"))
        && (part.Classes.Count == 0 || part.Classes.All(ClassesOf(element).Contains));

    private static string[] ClassesOf(XElement element) =>
        element.Attr("class")?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];

    private void AddRule(string selectors, string body)
    {
        var values = Declarations(body);
        if (values.Count == 0) return;
        foreach (var selector in selectors.Split(','))
        {
            if (_count >= MostRules || Parts(selector) is not { } parts) continue;
            var last = parts[^1];
            var key = last.Id is not null ? "#" + last.Id : last.Classes.Count > 0 ? "." + last.Classes[0] : last.Element ?? "*";
            if (!_rules.TryGetValue(key, out var rules)) _rules[key] = rules = [];
            var weight = parts.Sum(part => (part.Id is null ? 0 : 10_000) + part.Classes.Count * 100 + (part.Element is null ? 0 : 1));
            rules.Add(new Rule(parts, weight, _count++, values));
        }
    }

    private static List<Part>? Parts(string selector)
    {
        var parts = new List<Part>();
        var isChild = false;
        foreach (var word in selector.Replace(">", " > ").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (word == ">")
            {
                isChild = true;
                continue;
            }
            if (parts.Count >= MostParts || ReadPart(word, isChild) is not { } part) return null;
            parts.Add(part);
            isChild = false;
        }
        return parts.Count == 0 || isChild ? null : parts;
    }

    private static Part? ReadPart(string word, bool isChild)
    {
        string? element = null;
        string? id = null;
        var classes = new List<string>();
        var position = 0;
        while (position < word.Length)
        {
            var kind = word[position];
            if (kind is '.' or '#') position++;
            else if (kind == '*' && position == 0)
            {
                position++;
                continue;
            }
            else if (position > 0) return null;

            var start = position;
            while (position < word.Length && (char.IsLetterOrDigit(word[position]) || word[position] is '-' or '_')) position++;
            if (position == start) return null;
            var name = word[start..position];
            if (kind == '.') classes.Add(name);
            else if (kind == '#') id = name;
            else element = name.ToLowerInvariant();
        }
        return new Part(element, id, classes, isChild);
    }

    private static Dictionary<string, string> Declarations(string body)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var declaration in body.Split(';'))
        {
            var colon = declaration.IndexOf(':');
            if (colon < 0) continue;
            var name = declaration[..colon].Trim().ToLowerInvariant();
            if (name is "list-style") name = "list-style-type";
            else if (name is "text-decoration-line") name = "text-decoration";
            else if (name is "break-before") name = "page-break-before";
            if (name is not ("font-style" or "font-weight" or "font-variant" or "font-family" or "text-align" or "text-decoration" or "text-transform" or "vertical-align" or "display" or "visibility"
                or "white-space" or "list-style-type" or "page-break-before" or "direction")) continue;
            values[name] = declaration[(colon + 1)..].Replace("!important", "", StringComparison.OrdinalIgnoreCase).Trim().ToLowerInvariant();
        }
        return values;
    }

    private static string WithoutComments(string css)
    {
        var clean = new StringBuilder(css.Length);
        var position = 0;
        while (true)
        {
            var start = css.IndexOf("/*", position, StringComparison.Ordinal);
            if (start < 0) return clean.Append(css, position, css.Length - position).ToString();
            clean.Append(css, position, start - position).Append(' ');
            var end = css.IndexOf("*/", start + 2, StringComparison.Ordinal);
            if (end < 0) return clean.ToString();
            position = end + 2;
        }
    }

    private static int Find(string text, int position, char first, char second)
    {
        for (; position < text.Length; position++)
        {
            if (text[position] == first || text[position] == second) return position;
            if (text[position] is '"' or '\'') position = EndOfString(text, position);
        }
        return -1;
    }

    private static int MatchingEnd(string text, int open)
    {
        var depth = 0;
        for (var position = open; position < text.Length; position++)
        {
            if (text[position] is '"' or '\'') position = EndOfString(text, position);
            else if (text[position] == '{') depth++;
            else if (text[position] == '}' && --depth == 0) return position;
        }
        return text.Length;
    }

    private static int EndOfString(string text, int start)
    {
        var end = text.IndexOf(text[start], start + 1);
        return end < 0 ? text.Length : end;
    }
}
