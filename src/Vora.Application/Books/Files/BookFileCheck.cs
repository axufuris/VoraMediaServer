namespace Vora.Application.Books.Files;

public sealed record BookFileCheck(BookFileFormat Format, bool IsBook, string? Reason)
{
    public static BookFileCheck Accepted(BookFileFormat format) => new(format, true, null);

    public static BookFileCheck Refused(BookFileFormat found, string reason) => new(found, false, reason);
}
