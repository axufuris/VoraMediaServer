using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Media;

namespace Vora.Domain.Entities.Users;

public class ProfileFavorite
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ProfileId { get; set; }
    public virtual UserProfile? Profile { get; set; }

    public Guid? MediaItemId { get; set; }
    public virtual MediaItem? MediaItem { get; set; }

    public Guid? BookSeriesId { get; set; }
    public virtual BookSeries? BookSeries { get; set; }

    public Guid? ActorId { get; set; }
    public virtual Actor? Actor { get; set; }

    public DateTime AddedAt { get; set; } = DateTime.UtcNow;
}
