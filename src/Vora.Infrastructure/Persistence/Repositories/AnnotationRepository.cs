using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vora.Application.Books;
using Vora.Application.Books.ViewModels;
using Vora.Domain.Entities.Users;

namespace Vora.Infrastructure.Persistence.Repositories;

public class AnnotationRepository(VoraDbContext context) : IAnnotationRepository
{
    private static readonly Expression<Func<UserAnnotation, BookAnnotationVM>> Projection = a => new BookAnnotationVM
    {
        Id = a.Id,
        Kind = a.Kind,
        Locator = a.Locator,
        QuotedText = a.QuotedText,
        Note = a.Note,
        Color = a.Color,
        CreatedAt = a.CreatedAt,
        UpdatedAt = a.UpdatedAt
    };

    private static readonly Func<UserAnnotation, BookAnnotationVM> Describe = Projection.Compile();

    public Task<List<BookAnnotationVM>> ListAsync(Guid profileId, Guid bookId, CancellationToken cancellationToken = default) =>
        InBook(profileId, bookId)
            .AsNoTracking()
            .OrderBy(a => a.CreatedAt)
            .ThenBy(a => a.Id)
            .Select(Projection)
            .ToListAsync(cancellationToken);

    public async Task<BookAnnotationVM> AddAsync(UserAnnotation annotation, CancellationToken cancellationToken = default)
    {
        context.UserAnnotations.Add(annotation);
        await context.SaveChangesAsync(cancellationToken);
        return Describe(annotation);
    }

    public async Task<bool> UpdateAsync(Guid profileId, Guid bookId, Guid annotationId, string? note, string? color, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        return await InBook(profileId, bookId)
            .Where(a => a.Id == annotationId)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Note, note).SetProperty(a => a.Color, color).SetProperty(a => a.UpdatedAt, now), cancellationToken) > 0;
    }

    public async Task<bool> RemoveAsync(Guid profileId, Guid bookId, Guid annotationId, CancellationToken cancellationToken = default) =>
        await InBook(profileId, bookId).Where(a => a.Id == annotationId).ExecuteDeleteAsync(cancellationToken) > 0;

    private IQueryable<UserAnnotation> InBook(Guid profileId, Guid bookId) =>
        context.UserAnnotations.Where(a => a.ProfileId == profileId && a.MediaItemId == bookId);
}
