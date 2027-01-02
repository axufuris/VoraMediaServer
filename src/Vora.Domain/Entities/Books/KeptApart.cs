using Vora.Domain.Enums;

namespace Vora.Domain.Entities.Books;

public class KeptApart
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public KeptApartKind Kind { get; set; }
    public required string MatchKey { get; set; }
    public required string OtherKey { get; set; }
}
