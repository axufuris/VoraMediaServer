using System.Collections.Frozen;
using System.Globalization;
using System.Text;

namespace Vora.Application.Books.Reading;

internal sealed class StyleCleaner
{
    private static readonly FrozenSet<string> AddressFunctions =
        new[] { "url", "src", "image", "image-set", "-webkit-image-set", "url-prefix" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> Namespaces = new[]
    {
        "http://www.w3.org/1999/xhtml", "http://www.w3.org/2000/svg", "http://www.w3.org/1998/Math/MathML", "http://www.idpf.org/2007/ops"
    }.ToFrozenSet(StringComparer.Ordinal);

    private readonly string _text;
    private readonly Func<string, string?> _resolve;
    private readonly StringBuilder _output = new();
    private readonly Stack<string> _functions = new();
    private string _rule = "";
    private int _position;

    private StyleCleaner(string text, Func<string, string?> resolve)
    {
        _text = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\f', '\n').Replace('\0', '\uFFFD');
        _resolve = resolve;
    }

    public static string Clean(string text, Func<string, string?> resolve)
    {
        var cleaner = new StyleCleaner(text, resolve);
        while (cleaner._position < cleaner._text.Length) cleaner.ReadNext();
        return cleaner._output.ToString();
    }

    private void ReadNext()
    {
        var next = _text[_position];
        if (next == '/' && Peek(1) == '*')
        {
            var end = _text.IndexOf("*/", _position + 2, StringComparison.Ordinal);
            _position = end < 0 ? _text.Length : end + 2;
            _output.Append(' ');
        }
        else if (next is '"' or '\'')
        {
            if (ReadString() is { } value) WriteString(CleanString(value));
        }
        else if (next == '@' && StartsName(_position + 1))
        {
            _position++;
            _rule = ReadName().ToLowerInvariant();
            if (_rule == "charset")
            {
                var end = _text.IndexOf(';', _position);
                _position = end < 0 ? _text.Length : end + 1;
                _rule = "";
                return;
            }
            _output.Append('@').Append(Escaped(_rule));
        }
        else if (StartsName(_position))
        {
            ReadNameOrFunction();
        }
        else
        {
            if (next == '(') _functions.Push("");
            else if (next == ')' && _functions.Count > 0) _functions.Pop();
            else if (next is ';' or '{' or '}')
            {
                _rule = "";
                _functions.Clear();
            }
            _output.Append(next == '<' ? "\\3c " : next == '\\' ? "" : next.ToString());
            _position++;
        }
    }

    private void ReadNameOrFunction()
    {
        var start = _position;
        var name = ReadName();
        if (Peek(0) != '(')
        {
            _output.Append(_text, start, _position - start);
            return;
        }

        _position++;
        if (!name.Equals("url", StringComparison.OrdinalIgnoreCase))
        {
            var isFilledIn = _functions.Any(AddressFunctions.Contains) && name.ToLowerInvariant() is "var" or "attr" or "env";
            _functions.Push(name);
            _output.Append(isFilledIn ? "none" : Escaped(name)).Append('(');
            return;
        }

        SkipSpace();
        var address = Peek(0) is '"' or '\'' ? ReadString() : ReadBareAddress();
        while (_position < _text.Length && _text[_position] != ')')
        {
            if (_text[_position] == '\\') _position++;
            _position++;
        }
        _position = Math.Min(_text.Length, _position + 1);
        _output.Append("url(");
        WriteString(_rule == "namespace" ? CleanNamespace(address ?? "") : _resolve(address ?? "") ?? "");
        _output.Append(')');
    }

    private string CleanString(string value)
    {
        if (_rule == "namespace") return CleanNamespace(value);
        if (_rule == "import" || _functions.Any(AddressFunctions.Contains)) return _resolve(value) ?? "";
        return value;
    }

    private static string CleanNamespace(string value) => Namespaces.Contains(value) ? value : "";

    private string? ReadString()
    {
        var quote = _text[_position++];
        var value = new StringBuilder();
        while (_position < _text.Length)
        {
            var next = _text[_position];
            if (next == quote)
            {
                _position++;
                return value.ToString();
            }
            if (next == '\n') return null;
            if (next == '\\' && Peek(1) == '\n')
            {
                _position += 2;
            }
            else if (next == '\\' && _position + 1 < _text.Length)
            {
                value.Append(ReadEscape());
            }
            else
            {
                if (next != '\\') value.Append(next);
                _position++;
            }
        }
        return value.ToString();
    }

    private string ReadBareAddress()
    {
        var value = new StringBuilder();
        while (_position < _text.Length && _text[_position] != ')' && !char.IsWhiteSpace(_text[_position]))
        {
            if (_text[_position] == '\\' && _position + 1 < _text.Length && Peek(1) != '\n') value.Append(ReadEscape());
            else value.Append(_text[_position++]);
        }
        return value.ToString();
    }

    private bool StartsName(int position)
    {
        if (position >= _text.Length) return false;
        var character = _text[position];
        return IsNameCharacter(character) || character == '\\' && position + 1 < _text.Length && _text[position + 1] != '\n';
    }

    private string ReadName()
    {
        var name = new StringBuilder();
        while (StartsName(_position))
        {
            if (_text[_position] == '\\') name.Append(ReadEscape());
            else name.Append(_text[_position++]);
        }
        return name.ToString();
    }

    private string ReadEscape()
    {
        _position++;
        var start = _position;
        while (_position < _text.Length && _position - start < 6 && char.IsAsciiHexDigit(_text[_position])) _position++;
        if (_position == start)
        {
            var length = char.IsHighSurrogate(_text[_position]) && char.IsLowSurrogate(Peek(1)) ? 2 : 1;
            _position += length;
            return _text.Substring(start, length);
        }

        var code = int.Parse(_text.AsSpan(start, _position - start), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        if (_position < _text.Length && _text[_position] is ' ' or '\t' or '\n') _position++;
        return code is 0 or > 0x10FFFF or >= 0xD800 and <= 0xDFFF ? "\uFFFD" : char.ConvertFromUtf32(code);
    }

    private void WriteString(string value)
    {
        _output.Append('"');
        foreach (var character in value)
        {
            if (character is '"' or '\\' or '<' or '>' || char.IsControl(character)) _output.Append('\\').Append(((int)character).ToString("x", CultureInfo.InvariantCulture)).Append(' ');
            else _output.Append(character);
        }
        _output.Append('"');
    }

    private static string Escaped(string name) =>
        string.Concat(name.Select(character => IsNameCharacter(character) ? character.ToString() : $"\\{(int)character:x} "));

    private void SkipSpace()
    {
        while (_position < _text.Length && _text[_position] is ' ' or '\t' or '\n') _position++;
    }

    private char Peek(int ahead) => _position + ahead < _text.Length ? _text[_position + ahead] : '\0';

    private static bool IsNameCharacter(char character) => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' || character >= '\u0080';
}
