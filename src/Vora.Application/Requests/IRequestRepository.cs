using Vora.Application.Requests.ViewModels;
using Vora.Domain.Entities.Requests;

namespace Vora.Application.Requests;

public interface IRequestRepository
{
    Task<MediaRequest?> GetRequestAsync(string externalId, string type);
    Task<Dictionary<string, MediaRequest>> GetRequestsAsync(IEnumerable<string> externalIds, string type);
    Task<MediaRequest?> GetRequestByIdAsync(Guid id);
    Task AddRequestAsync(MediaRequest request);
    Task UpdateRequestAsync(MediaRequest request);
    Task DeleteRequestAsync(Guid id);
    Task<List<MediaRequestVM>> GetAllRequestsAsync();
    Task<MediaRequestVM?> GetRequestViewAsync(Guid id);
    Task<int> GetPendingCountAsync();
    Task<List<MediaRequest>> GetOpenRequestsAsync();
    Task SaveChangesAsync();

    Task<RequestServerVM?> GetServerAsync(Guid? serverId, string mediaType);
    Task<List<RequestServerVM>> GetAllServersAsync();
    Task<RequestServer> AddServerAsync(RequestServer server);
    Task<RequestServer> UpdateServerAsync(RequestServer server);
    Task DeleteServerAsync(Guid id);
}
