using Vora.Application.Books.ViewModels;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Books;

public interface IAnnotationRepository
{
    Task<List<BookAnnotationVM>> ListAsync(Guid profileId, Guid bookId, CancellationToken cancellationToken = default);
    Task<BookAnnotationVM> AddAsync(UserAnnotation annotation, CancellationToken cancellationToken = default);
    Task<bool> UpdateAsync(Guid profileId, Guid bookId, Guid annotationId, string? note, string? color, CancellationToken cancellationToken = default);
    Task<bool> RemoveAsync(Guid profileId, Guid bookId, Guid annotationId, CancellationToken cancellationToken = default);
}
