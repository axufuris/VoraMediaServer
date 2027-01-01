using Vora.Application.Books.ViewModels;
using Vora.Application.FileSystem;
using Vora.Application.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Books;

public sealed record NewAnnotation(AnnotationKind Kind, string? Locator, string? QuotedText, string? Note, string? Color);

public sealed record NotesFile(string Name, string Text);

public interface IAnnotationManager
{
    Task<List<BookAnnotationVM>?> ListAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<NotesFile?> ExportAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<BookAnnotationVM?> AddAsync(Guid profileId, Guid bookId, NewAnnotation annotation, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<bool> UpdateAsync(Guid profileId, Guid bookId, Guid annotationId, string? note, string? color, CancellationToken cancellationToken = default);
    Task<bool> RemoveAsync(Guid profileId, Guid bookId, Guid annotationId, CancellationToken cancellationToken = default);
}

public sealed class AnnotationManager(IBookRepository books, IAnnotationRepository annotations) : IAnnotationManager
{
    public const int LongestQuote = 4000;
    private const int MostNameBytes = 150;
    public const string FirstColor = "Yellow";
    public static readonly IReadOnlyList<string> Colors = [FirstColor, "Green", "Blue", "Pink", "Purple"];

    public static string? ProblemWith(NewAnnotation annotation)
    {
        if (!Enum.IsDefined(annotation.Kind)) return "Pick Bookmark, Highlight or Note.";
        if (!EbookRules.IsLocator(annotation.Locator)) return "The place in the book is missing or too long.";
        if (annotation.QuotedText is { Length: > LongestQuote }) return $"Mark at most {LongestQuote} characters.";
        if (annotation.Kind == AnnotationKind.Highlight && string.IsNullOrWhiteSpace(annotation.QuotedText)) return "A highlight needs the marked text.";
        return ProblemWith(annotation.Color);
    }

    public static string? ProblemWith(string? color) =>
        color == null || Colors.Contains(color) ? null : $"Pick one of these colors: {string.Join(", ", Colors)}.";

    public async Task<List<BookAnnotationVM>?> ListAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        await IsEbookAsync(bookId, access, cancellationToken) ? await annotations.ListAsync(profileId, bookId, cancellationToken) : null;

    public async Task<NotesFile?> ExportAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (await books.GetDetailsAsync(bookId, profileId, access, cancellationToken) is not { Format: BookFormat.EBook } book) return null;

        var authors = book.People.Where(person => person.IsAuthor).Select(person => person.Name).ToList();
        var text = AnnotationMarkdown.Write(book.Title, authors, await annotations.ListAsync(profileId, bookId, cancellationToken));
        return new NotesFile($"{SafeFileName.Make(book.Title, MostNameBytes)} - notes.md", text);
    }

    public async Task<BookAnnotationVM?> AddAsync(Guid profileId, Guid bookId, NewAnnotation annotation, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (!await IsEbookAsync(bookId, access, cancellationToken)) return null;

        return await annotations.AddAsync(new UserAnnotation
        {
            ProfileId = profileId,
            MediaItemId = bookId,
            Kind = annotation.Kind,
            Locator = annotation.Locator,
            QuotedText = annotation.QuotedText?.Trim() is { Length: > 0 } quote ? quote : null,
            Note = ReadingManager.Note(annotation.Note),
            Color = annotation.Color ?? (annotation.Kind == AnnotationKind.Highlight ? FirstColor : null)
        }, cancellationToken);
    }

    public Task<bool> UpdateAsync(Guid profileId, Guid bookId, Guid annotationId, string? note, string? color, CancellationToken cancellationToken = default) =>
        annotations.UpdateAsync(profileId, bookId, annotationId, ReadingManager.Note(note), color, cancellationToken);

    public Task<bool> RemoveAsync(Guid profileId, Guid bookId, Guid annotationId, CancellationToken cancellationToken = default) =>
        annotations.RemoveAsync(profileId, bookId, annotationId, cancellationToken);

    private async Task<bool> IsEbookAsync(Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken) =>
        await books.GetFactsAsync(bookId, access, cancellationToken) is { Format: BookFormat.EBook };
}
