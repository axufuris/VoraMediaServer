using Vora.Application.Books.Files;

namespace Vora.Application.Comics.Archives;

internal sealed class ComicEntryChecks(ComicLimits limits)
{
    private int _count;
    private long _total;

    public void CountOne()
    {
        if (++_count > limits.MaxEntries) throw new BookFileException(BookFileProblem.TooManyEntries, $"The archive holds more than {limits.MaxEntries} files.");
    }

    public string NameOf(string? name)
    {
        var clean = (name ?? string.Empty).Replace('\\', '/').TrimStart('/');
        if (clean.Split('/').Contains("..")) throw new BookFileException(BookFileProblem.UnsafeEntryName, "The archive holds a file whose name points outside it.");
        return clean;
    }

    public void CheckSize(string name, long length, long? packed)
    {
        if (length > limits.MaxPageBytes) throw new BookFileException(BookFileProblem.TooLarge, $"{name} in the archive is larger than Vora allows.");
        if (packed is { } size && length > limits.RatioCheckedFromBytes && length / Math.Max(1, size) > limits.MaxCompressionRatio)
        {
            throw new BookFileException(BookFileProblem.TooCompressed, $"{name} in the archive unpacks to far more than its size, as a zip bomb does.");
        }
        _total += Math.Max(0, length);
        if (_total > limits.MaxTotalBytes) throw new BookFileException(BookFileProblem.TooLarge, "The archive unpacks to more than Vora allows.");
    }
}
