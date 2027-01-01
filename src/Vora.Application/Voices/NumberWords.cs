using System.Globalization;

namespace Vora.Application.Voices;

public static class NumberWords
{
    private static readonly string[] Small =
    [
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen",
        "sixteen", "seventeen", "eighteen", "nineteen"
    ];
    private static readonly string[] Tens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];
    private static readonly (long Size, string Name)[] Large = [(1_000_000_000_000, "trillion"), (1_000_000_000, "billion"), (1_000_000, "million"), (1_000, "thousand")];
    private static readonly Dictionary<string, string> Ordinals = new()
    {
        ["one"] = "first", ["two"] = "second", ["three"] = "third", ["five"] = "fifth", ["eight"] = "eighth", ["nine"] = "ninth", ["twelve"] = "twelfth"
    };
    private static readonly Dictionary<char, (string One, string Many, string Cent, string Cents)> Money = new()
    {
        ['$'] = ("dollar", "dollars", "cent", "cents"), ['£'] = ("pound", "pounds", "penny", "pence"), ['€'] = ("euro", "euros", "cent", "cents")
    };

    public static string Say(string written)
    {
        var text = written.Replace(",", "", StringComparison.Ordinal);
        if (text.Length > 1 && Money.TryGetValue(text[0], out var money)) return SayMoney(text[1..], money);
        if (text.EndsWith('%')) return $"{Say(text[..^1])} percent";

        var digits = text.TakeWhile(c => char.IsAsciiDigit(c) || c == '.').Count();
        var (number, ending) = (text[..digits].TrimEnd('.'), text[digits..].TrimStart('\'', '’'));
        if (number.Split('.') is [var whole, var part]) return $"{(whole.Length == 0 ? "" : Whole(whole) + " ")}point {Digits(part)}";
        if (ending is "st" or "nd" or "rd" or "th") return long.TryParse(number, CultureInfo.InvariantCulture, out var place) ? Ordinal(place) : Digits(number);
        var isYear = number.Length == 4 && !written.Contains(',') && number[0] is '1' or '2' && number.Length == 4 && number[1..3] != "00";
        var said = isYear ? Year(int.Parse(number, CultureInfo.InvariantCulture)) : Whole(number);
        return ending == "s" ? Many(said) : said;
    }

    private static string SayMoney(string amount, (string One, string Many, string Cent, string Cents) money)
    {
        var parts = amount.Split('.');
        var said = parts[0].Length == 0 ? "" : $"{Whole(parts[0])} {(parts[0] == "1" ? money.One : money.Many)}";
        if (parts.Length != 2 || !int.TryParse(parts[1].PadRight(2, '0'), CultureInfo.InvariantCulture, out var cents) || cents == 0 || parts[1].Length > 2) return said;
        var change = $"{Cardinal(cents)} {(cents == 1 ? money.Cent : money.Cents)}";
        return said.Length == 0 || parts[0] == "0" ? change : $"{said} and {change}";
    }

    private static string Whole(string digits) =>
        digits.Length > 15 || (digits.Length > 1 && digits[0] == '0') ? Digits(digits) : Cardinal(long.Parse(digits, CultureInfo.InvariantCulture));

    private static string Digits(string digits) => string.Join(' ', digits.Where(char.IsAsciiDigit).Select(digit => Small[digit - '0']));

    private static string Year(int year)
    {
        int first = year / 100, second = year % 100;
        return second switch
        {
            0 => $"{Cardinal(first)} hundred",
            < 10 => $"{Cardinal(first)} oh {Cardinal(second)}",
            _ => $"{Cardinal(first)} {Cardinal(second)}"
        };
    }

    private static string Cardinal(long number)
    {
        foreach (var (size, name) in Large)
        {
            if (number >= size) return $"{Cardinal(number / size)} {name}{(number % size == 0 ? "" : " " + Cardinal(number % size))}";
        }
        if (number >= 100) return $"{Small[number / 100]} hundred{(number % 100 == 0 ? "" : " " + Cardinal(number % 100))}";
        if (number >= 20) return $"{Tens[number / 10]}{(number % 10 == 0 ? "" : " " + Small[number % 10])}";
        return Small[number];
    }

    private static string Ordinal(long number)
    {
        var words = Cardinal(number).Split(' ');
        var last = words[^1];
        words[^1] = Ordinals.TryGetValue(last, out var ordinal) ? ordinal : last.EndsWith('y') ? last[..^1] + "ieth" : last + "th";
        return string.Join(' ', words);
    }

    private static string Many(string said) => said.EndsWith('y') ? said[..^1] + "ies" : said.EndsWith('x') ? said + "es" : said + "s";
}
