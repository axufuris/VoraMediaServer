namespace Vora.Application.Books.Files;

public enum BookFileProblem
{
    NotABook,
    Damaged,
    Unsupported,
    Protected,
    TooManyEntries,
    TooLarge,
    TooCompressed,
    UnsafeEntryName,
    UnsafeXml
}

public sealed class BookFileException(BookFileProblem problem, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public BookFileProblem Problem { get; } = problem;
}
