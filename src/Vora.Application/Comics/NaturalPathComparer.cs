namespace Vora.Application.Comics;

public sealed class NaturalPathComparer : IComparer<string>
{
    public static NaturalPathComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        if (x == null || y == null) return string.CompareOrdinal(x, y);

        var (one, other) = (x.Split('/'), y.Split('/'));
        for (var i = 0; i < Math.Min(one.Length, other.Length); i++)
        {
            var order = CompareNames(one[i], other[i]);
            if (order != 0) return order;
        }
        return one.Length != other.Length ? one.Length.CompareTo(other.Length) : string.CompareOrdinal(x, y);
    }

    private static int CompareNames(string x, string y)
    {
        var (i, j) = (0, 0);
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                var order = CompareNumbers(TakeNumber(x, ref i), TakeNumber(y, ref j));
                if (order != 0) return order;
                continue;
            }

            var letters = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
            if (letters != 0) return letters;
            i++;
            j++;
        }
        return (x.Length - i).CompareTo(y.Length - j);
    }

    private static ReadOnlySpan<char> TakeNumber(string name, ref int at)
    {
        var start = at;
        while (at < name.Length && char.IsAsciiDigit(name[at])) at++;
        return name.AsSpan(start, at - start).TrimStart('0');
    }

    private static int CompareNumbers(ReadOnlySpan<char> one, ReadOnlySpan<char> other) =>
        one.Length != other.Length ? one.Length.CompareTo(other.Length) : one.SequenceCompareTo(other);
}
