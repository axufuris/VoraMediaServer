using Vora.Application.Actors.ViewModels;
using Vora.Application.Media;

namespace Vora.Application.Actors;

public interface IActorManager
{
    Task<ActorVM?> GetActorProfileAsync(Guid id, MediaAccessFilter access);
}

public class ActorManager(IActorRepository repository, IMediaAccessGuard accessGuard) : IActorManager
{
    public async Task<ActorVM?> GetActorProfileAsync(Guid id, MediaAccessFilter access)
    {
        var actor = await repository.GetProjectedByIdAsync(id, ActorVM.Projection);
        if (actor == null || !access.IsRestricted()) return actor;
        var openable = await accessGuard.OpenableAsync(actor.Filmography.Select(r => r.Id), access);
        actor.Filmography = actor.Filmography.Where(r => openable.Contains(r.Id)).ToList();
        return actor;
    }
}
