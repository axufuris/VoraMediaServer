using System.Text.RegularExpressions;
using Vora.Application.Books.Files;
using Vora.Application.Comics.Pdf;

namespace Vora.Application.Books.Scanning;

public static partial class PdfDetails
{
    public static BookMetadata From(PdfFacts facts, BookPathDetails path, string fileStem)
    {
        var named = path.Title ?? fileStem;
        if (facts.Title is not { } title || !(Agree(title, named) || (path.Author == null && SaysNothing().IsMatch(named)))) return BookMetadata.Empty;
        return BookMetadata.Empty with
        {
            Title = title,
            Creators = path.Author == null && facts.Author is { } author && IsAName(author)
                ? BookNames.SplitPeople(author).Select(name => new BookContributor(name, null, [])).ToList()
                : []
        };
    }

    private static bool Agree(string title, string named)
    {
        var (own, file) = (BookNames.Key(title), BookNames.Key(named));
        return file.Length > 0 && own.StartsWith(file, StringComparison.Ordinal);
    }

    private static bool IsAName(string author) => author.Trim().Contains(' ') && !author.Any(char.IsDigit);

    [GeneratedRegex(@"^[\d\W_]*$|^(?:scan|document|doc|book|file|untitled|download|ebook)?[\s_-]*\d*$", RegexOptions.IgnoreCase)]
    private static partial Regex SaysNothing();
}
