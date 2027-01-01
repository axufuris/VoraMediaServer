namespace Vora.Domain.Entities.Actors;

public class PersonName
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ActorId { get; set; }
    public virtual Actor Actor { get; set; } = null!;
    public required string Name { get; set; }
    public required string MatchKey { get; set; }
}
