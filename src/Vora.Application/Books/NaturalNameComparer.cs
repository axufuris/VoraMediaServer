namespace Vora.Application.Books;

public sealed class NaturalNameComparer : IComparer<string>
{
    public static readonly NaturalNameComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (x is null || y is null) return string.CompareOrdinal(x, y);

        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                var left = Number(x, ref i);
                var right = Number(y, ref j);
                var byLength = left.Length.CompareTo(right.Length);
                if (byLength != 0) return byLength;
                var byDigits = string.CompareOrdinal(left, right);
                if (byDigits != 0) return byDigits;
                continue;
            }

            var byLetter = char.ToUpperInvariant(x[i++]).CompareTo(char.ToUpperInvariant(y[j++]));
            if (byLetter != 0) return byLetter;
        }

        var byRemainder = (x.Length - i).CompareTo(y.Length - j);
        return byRemainder != 0 ? byRemainder : string.CompareOrdinal(x, y);
    }

    private static string Number(string text, ref int position)
    {
        var start = position;
        while (position < text.Length && char.IsAsciiDigit(text[position])) position++;
        return text[start..position].TrimStart('0');
    }
}
