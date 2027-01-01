namespace Vora.Application.Books.ReadAlong;

internal static class WordMatcher
{
    public const int NoMatch = -1;

    private const int SmallTable = 400_000;
    private const int LargestTable = 16_000_000;
    private const int Same = 4;
    private const int Alike = 1;
    private const int Different = -3;
    private const int Skipped = -1;

    private static readonly int[] PhraseLengths = [8, 5, 3];

    public static int[] Match(IReadOnlyList<string> written, IReadOnlyList<string> spoken, CancellationToken cancellationToken = default)
    {
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        int[] Numbered(IReadOnlyList<string> words) => words.Select(word => numbers.TryGetValue(word, out var number) ? number : numbers[word] = numbers.Count).ToArray();

        var run = new Run(written, spoken, Numbered(written), Numbered(spoken), cancellationToken);
        run.Match(0, written.Count, 0, spoken.Count, 0);
        return run.Matches;
    }

    private sealed class Run(IReadOnlyList<string> written, IReadOnlyList<string> spoken, int[] left, int[] right, CancellationToken cancellationToken)
    {
        public int[] Matches { get; } = Enumerable.Repeat(NoMatch, written.Count).ToArray();

        public void Match(int leftFrom, int leftTo, int rightFrom, int rightTo, int level)
        {
            cancellationToken.ThrowIfCancellationRequested();
            while (leftFrom < leftTo && rightFrom < rightTo && left[leftFrom] == right[rightFrom]) Matches[leftFrom++] = rightFrom++;
            while (leftFrom < leftTo && rightFrom < rightTo && left[leftTo - 1] == right[rightTo - 1]) Matches[--leftTo] = --rightTo;
            if (leftFrom == leftTo || rightFrom == rightTo) return;

            var table = (long)(leftTo - leftFrom + 1) * (rightTo - rightFrom + 1);
            for (; table > SmallTable && level < PhraseLengths.Length; level++)
            {
                var anchors = Anchors(leftFrom, leftTo, rightFrom, rightTo, PhraseLengths[level]);
                if (anchors.Count == 0) continue;
                var (fromLeft, fromRight) = (leftFrom, rightFrom);
                foreach (var (atLeft, atRight) in anchors)
                {
                    Match(fromLeft, atLeft, fromRight, atRight, level);
                    Matches[atLeft] = atRight;
                    (fromLeft, fromRight) = (atLeft + 1, atRight + 1);
                }
                Match(fromLeft, leftTo, fromRight, rightTo, level);
                return;
            }
            if (table <= LargestTable) Compare(leftFrom, leftTo, rightFrom, rightTo);
        }

        private List<(int Left, int Right)> Anchors(int leftFrom, int leftTo, int rightFrom, int rightTo, int length)
        {
            var here = Once(left, leftFrom, leftTo, length);
            if (here.Count == 0) return [];
            var there = Once(right, rightFrom, rightTo, length);
            var pairs = new List<(int Left, int Right)>();
            foreach (var (phrase, at) in here)
            {
                if (at < 0 || !there.TryGetValue(phrase, out var match) || match < 0) continue;
                var same = true;
                for (var offset = 0; offset < length && same; offset++) same = left[at + offset] == right[match + offset];
                if (same) pairs.Add((at, match));
            }
            pairs.Sort();
            return InOrder(pairs);
        }

        private static Dictionary<ulong, int> Once(int[] words, int from, int to, int length)
        {
            var found = new Dictionary<ulong, int>();
            for (var at = from; at + length <= to; at++)
            {
                var phrase = 14695981039346656037UL;
                for (var offset = 0; offset < length; offset++) phrase = (phrase ^ (uint)words[at + offset]) * 1099511628211UL;
                if (!found.TryAdd(phrase, at)) found[phrase] = -1;
            }
            return found;
        }

        private static List<(int Left, int Right)> InOrder(List<(int Left, int Right)> pairs)
        {
            var tails = new List<int>();
            var before = new int[pairs.Count];
            for (var index = 0; index < pairs.Count; index++)
            {
                var (low, high) = (0, tails.Count);
                while (low < high)
                {
                    var middle = (low + high) / 2;
                    if (pairs[tails[middle]].Right < pairs[index].Right) low = middle + 1;
                    else high = middle;
                }
                before[index] = low == 0 ? -1 : tails[low - 1];
                if (low == tails.Count) tails.Add(index);
                else tails[low] = index;
            }

            var chosen = new List<(int, int)>();
            for (var index = tails.Count == 0 ? -1 : tails[^1]; index >= 0; index = before[index]) chosen.Add(pairs[index]);
            chosen.Reverse();
            return chosen;
        }

        private void Compare(int leftFrom, int leftTo, int rightFrom, int rightTo)
        {
            var (rows, columns) = (leftTo - leftFrom, rightTo - rightFrom);
            var moves = new byte[(rows + 1) * (columns + 1)];
            var above = new int[columns + 1];
            var current = new int[columns + 1];
            for (var row = 1; row <= rows; row++)
            {
                current[0] = 0;
                for (var column = 1; column <= columns; column++)
                {
                    var (i, j) = (leftFrom + row - 1, rightFrom + column - 1);
                    var score = left[i] == right[j] ? Same : AreAlike(written[i], spoken[j]) ? Alike : Different;
                    var best = above[column - 1] + score;
                    byte move = 1;
                    if (above[column] + (column == columns ? 0 : Skipped) is var down && down > best) (best, move) = (down, 2);
                    if (current[column - 1] + (row == rows ? 0 : Skipped) is var across && across > best) (best, move) = (across, 3);
                    current[column] = best;
                    moves[row * (columns + 1) + column] = score > 0 && move == 1 ? (byte)4 : move;
                }
                (above, current) = (current, above);
            }

            for (var (row, column) = (rows, columns); row > 0 && column > 0;)
            {
                switch (moves[row * (columns + 1) + column])
                {
                    case 4:
                        Matches[leftFrom + --row] = rightFrom + --column;
                        break;
                    case 1:
                        row--;
                        column--;
                        break;
                    case 2:
                        row--;
                        break;
                    default:
                        column--;
                        break;
                }
            }
        }
    }

    internal static bool AreAlike(string one, string other)
    {
        var allowed = Math.Max(one.Length, other.Length) / 4;
        if (allowed == 0 || Math.Abs(one.Length - other.Length) > allowed || one[0] != other[0] && one[^1] != other[^1]) return false;

        var above = Enumerable.Range(0, other.Length + 1).ToArray();
        for (var row = 1; row <= one.Length; row++)
        {
            var corner = above[0];
            above[0] = row;
            var least = row;
            for (var column = 1; column <= other.Length; column++)
            {
                var next = Math.Min(Math.Min(above[column], above[column - 1]) + 1, corner + (one[row - 1] == other[column - 1] ? 0 : 1));
                corner = above[column];
                above[column] = next;
                least = Math.Min(least, next);
            }
            if (least > allowed) return false;
        }
        return above[^1] <= allowed;
    }
}
