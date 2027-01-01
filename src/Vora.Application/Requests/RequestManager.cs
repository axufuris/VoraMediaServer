using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using Vora.Application.Analysis;
using Vora.Application.Integrations;
using Vora.Application.Media;
using Vora.Application.Notifications;
using Vora.Application.Requests.Approval;
using Vora.Application.Requests.Dtos;
using Vora.Application.Requests.ViewModels;
using Vora.Application.Users;
using Vora.Domain.Entities.Requests;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Requests;

public interface IRequestManager : IBookArrivals
{
    Task<WatchlistRequestVM?> ProcessWatchlistAdditionAsync(string externalId, string providerId, string title, string type, string posterUrl, Guid profileId, DateOnly? expectedReleaseDate, ReadingRequestDetails? details = null);

    Task<bool> ApproveRequestAsync(Guid requestId, Guid? specificServerId = null, int? overrideProfileId = null, CancellationToken cancellationToken = default);
    Task<RequestSendResult> SendRequestAsync(Guid requestId, Guid? specificServerId = null, int? overrideProfileId = null, CancellationToken cancellationToken = default);
    Task<RequestProgressVM?> GetProgressAsync(Guid requestId, CancellationToken cancellationToken = default);
    Task<List<RequestServerVM>> GetAllServersAsync();
    List<RequestProviderVM> GetProviders();
    Task<RequestServer> AddServerAsync(SaveRequestServerDto dto);
    Task UpdateServerAsync(Guid id, SaveRequestServerDto dto);
    Task DeleteServerAsync(Guid id);
    Task<List<MediaRequestVM>> GetAllRequestsAsync();
    Task<int> GetPendingCountAsync();
    Task<IEnumerable<ProviderOptionDto>> GetProviderOptionsAsync(string providerId, string optionType, string host, int port, bool useSsl, string urlBase, string apiKey, CancellationToken cancellationToken = default);
    Task DeleteRequestAsync(Guid id);
    Task ResolveRequestAsync(string externalId, string type, Guid? mediaItemId = null);
    Task<int> ReconcileOpenRequestsAsync(CancellationToken cancellationToken = default);
    Task<RequestStatus?> GetRequestStatusAsync(string externalId, string type, MediaViewer? viewer = null);
    Task<bool> CanRequestAsync(Guid accountId);
}

public class RequestManager : IRequestManager
{
    private readonly IRequestRepository _requestRepo;
    private readonly IMediaRepository _mediaRepo;
    private readonly IUserRepository _userRepo;
    private readonly IRequestNotificationService _notificationService;
    private readonly IClientNotifier _clients;
    private readonly ILogger<RequestManager> _logger;
    private readonly IServiceProvider _serviceProvider;
    private readonly IRequestApprovalManager _approval;
    private readonly IRequestedBookRepository _books;

    public RequestManager(
        IRequestRepository requestRepo,
        IMediaRepository mediaRepo,
        IUserRepository userRepo,
        IRequestNotificationService notificationService,
        IClientNotifier clients,
        ILogger<RequestManager> logger,
        IServiceProvider serviceProvider,
        IRequestApprovalManager approval,
        IRequestedBookRepository books)
    {
        _requestRepo = requestRepo;
        _mediaRepo = mediaRepo;
        _userRepo = userRepo;
        _notificationService = notificationService;
        _clients = clients;
        _logger = logger;
        _serviceProvider = serviceProvider;
        _approval = approval;
        _books = books;
    }

    private async Task PublishRequestEventAsync(string eventName, Guid requestId, Guid? mediaItemId)
    {
        var publisher = _serviceProvider.GetService<IOutgoingWebhookPublisher>();
        if (publisher == null || !publisher.Wants(eventName)) return;
        try
        {
            var request = await _requestRepo.GetRequestViewAsync(requestId);
            if (request == null) return;
            publisher.Publish(eventName, RequestFacts.EventData(request), mediaItemId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't tell webhooks about request {RequestId}.", requestId);
        }
    }

    private async Task NotifyQueueChangedAsync()
    {
        try
        {
            await _clients.NotifyRequestQueueChangedAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't tell the admins that the request queue changed.");
        }
    }

    public async Task<WatchlistRequestVM?> ProcessWatchlistAdditionAsync(string externalId, string providerId, string title, string type, string posterUrl, Guid profileId, DateOnly? expectedReleaseDate, ReadingRequestDetails? details = null)
    {
        type = RequestTypes.Canonical(type);
        var alreadyInLibrary = RequestTypes.IsReading(type)
            ? await FindArrivedAsync(type, externalId, title, details ?? new ReadingRequestDetails()) != null
            : await _mediaRepo.MediaExistsByExternalIdAsync(externalId, type);
        if (alreadyInLibrary) return null;

        var profile = await _userRepo.GetProfileByIdAsync(profileId);
        if (profile == null) return null;

        var user = await _userRepo.GetUserByIdAsync(profile.UserId);
        if (user == null || !user.CanRequestMedia) return null;
        if (RequestTypes.IsReading(type) && !ReadingRequestLimits.MayRequest(user, profile)) return null;

        var policy = await _approval.ForAccountAsync(user);
        if (policy.Mode == RequestApprovalMode.Disabled) return null;

        var activeServers = await _requestRepo.GetAllServersAsync();
        var hasValidServer = activeServers.Any(s =>
            RequestTypes.Serves(s.MediaType, type) &&
            s.IsEnabled);

        if (!hasValidServer)
        {
            return null;
        }

        var existingRequest = await _requestRepo.GetRequestAsync(externalId, type);

        if (existingRequest != null)
        {
            if (!existingRequest.Requesters.Any(r => r.ProfileId == profileId))
            {
                existingRequest.Requesters.Add(new MediaRequestUser { ProfileId = profileId });
                await _requestRepo.UpdateRequestAsync(existingRequest);
            }

            if (existingRequest.Status != RequestStatus.Pending) return Outcome(existingRequest.Status, existingRequest.AutoApproved);

            var decisionForExisting = await _approval.DecideAsync(policy, externalId, existingRequest.ProviderId, type, user.Id, profileId);
            if (!decisionForExisting.Approve) return Outcome(existingRequest.Status, false);

            Record(existingRequest, decisionForExisting);
            await _requestRepo.UpdateRequestAsync(existingRequest);
            var sent = await SendNowAsync(existingRequest);
            return Outcome(sent ? RequestStatus.Processing : existingRequest.Status, true, !sent);
        }

        var decision = await _approval.DecideAsync(policy, externalId, providerId, type, user.Id, profileId);

        var newRequest = new MediaRequest
        {
            ExternalId = externalId,
            ProviderId = providerId,
            Title = title,
            Type = type,
            PosterUrl = posterUrl,
            Status = RequestStatus.Pending,
            ExpectedReleaseDate = expectedReleaseDate,
            DetailsJson = RequestTypes.IsReading(type) ? details?.ToJson() : null
        };
        Record(newRequest, decision);
        newRequest.Requesters.Add(new MediaRequestUser { ProfileId = profileId });

        await _requestRepo.AddRequestAsync(newRequest);
        await NotifyQueueChangedAsync();
        await PublishRequestEventAsync(OutgoingWebhookEvents.RequestCreated, newRequest.Id, null);

        if (decision.Approve)
        {
            var sent = await SendNowAsync(newRequest);
            return Outcome(sent ? RequestStatus.Processing : newRequest.Status, true, !sent);
        }

        await MarkSentIfAServerHasItAsync(newRequest, CancellationToken.None);
        return Outcome(newRequest.Status, false);
    }

    private async Task<bool> SendNowAsync(MediaRequest request)
    {
        var result = await SendRequestAsync(request.Id);
        if (!result.IsSent && RequestTypes.IsReading(request.Type)) await TellAdminsAsync(request, result.Message);
        return result.IsSent;
    }

    private async Task TellAdminsAsync(MediaRequest request, string? reason)
    {
        if (_serviceProvider.GetService<IAdminNotificationManager>() is not { } notices) return;
        try
        {
            await notices.RaiseAsync(
                AdminNotificationSeverity.Warning,
                "A request couldn't be sent",
                $"\"{request.Title}\" is waiting under Requests. {reason}".TrimEnd(),
                JsonSerializer.Serialize(new { requestId = request.Id }),
                deduplicateByContext: true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't tell the admins that the request for \"{Title}\" wasn't sent.", request.Title);
        }
    }

    private async Task<(bool IsThere, Guid? MediaItemId)> ArrivedAsync(MediaRequest request, CancellationToken cancellationToken)
    {
        if (RequestTypes.IsReading(request.Type))
        {
            var found = await FindArrivedAsync(request, cancellationToken);
            return (found != null, found);
        }
        return (await _mediaRepo.MediaExistsByExternalIdAsync(request.ExternalId, request.Type), null);
    }

    private Task<Guid?> FindArrivedAsync(MediaRequest request, CancellationToken cancellationToken) =>
        FindArrivedAsync(request.Type, request.ExternalId, request.Title, ReadingRequestDetails.Read(request.DetailsJson), cancellationToken);

    private Task<Guid?> FindArrivedAsync(string type, string externalId, string title, ReadingRequestDetails details, CancellationToken cancellationToken = default) =>
        _books.FindOnShelfAsync(type, externalId, title, details, cancellationToken);

    public async Task ArrivedAsync(Guid libraryId, IReadOnlyCollection<Guid> bookIds, CancellationToken cancellationToken = default)
    {
        if (bookIds.Count == 0) return;
        try
        {
            var open = (await _requestRepo.GetOpenRequestsAsync()).Where(request => RequestTypes.IsReading(request.Type)).ToList();
            if (open.Count == 0) return;

            var arrived = await _books.GetAsync(bookIds, cancellationToken);
            foreach (var request in open)
            {
                var mayBeDone = arrived.Count == 0 ? !RequestTypes.IsBook(request.Type) : RequestedBook.Of(request) is { } wanted && arrived.Any(wanted.Is);
                if (mayBeDone && await FindArrivedAsync(request, cancellationToken) is { } found) await MarkAvailableAsync(request, found, notifyRequesters: true);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Couldn't match the new books of library {LibraryId} to requests.", libraryId);
        }
    }

    private static void Record(MediaRequest request, RequestApprovalDecision decision)
    {
        request.AutoApproved = decision.Approve;
        request.ApprovalReasons = decision.Reasons.ToList();
        request.ApprovalNotes = decision.Messages.ToList();
        request.MissingEpisodes = decision.MissingEpisodes;
        request.MissingSeasons = decision.MissingSeasons;
    }

    private static WatchlistRequestVM Outcome(RequestStatus status, bool autoApproved, bool couldNotSend = false) =>
        new() { RequestStatus = status, AutoApproved = autoApproved, CouldNotSend = couldNotSend };

    public async Task<bool> ApproveRequestAsync(Guid requestId, Guid? specificServerId = null, int? overrideProfileId = null, CancellationToken cancellationToken = default) =>
        (await SendRequestAsync(requestId, specificServerId, overrideProfileId, cancellationToken)).IsSent;

    public async Task<RequestSendResult> SendRequestAsync(Guid requestId, Guid? specificServerId = null, int? overrideProfileId = null, CancellationToken cancellationToken = default)
    {
        var request = await _requestRepo.GetRequestByIdAsync(requestId);
        if (request == null || request.Status == RequestStatus.Available) return new RequestSendResult(false);

        var (isThere, mediaItemId) = await ArrivedAsync(request, cancellationToken);
        if (isThere)
        {
            await MarkAvailableAsync(request, mediaItemId, notifyRequesters: true);
            return new RequestSendResult(true);
        }

        var serverToUse = await _requestRepo.GetServerAsync(specificServerId, request.Type);
        if (serverToUse == null || !serverToUse.IsEnabled) return await NotSentAsync(request, "No default request server takes this kind of request.");

        var allPlugins = _serviceProvider.GetServices<IVoraPlugin>();
        var plugin = allPlugins.OfType<IRequestProvider>().FirstOrDefault(p => p.Id == serverToUse.ProviderId);

        if (plugin == null) throw new InvalidOperationException($"Request plugin '{serverToUse.ProviderId}' is not loaded in the system.");
        if (!plugin.SupportedMediaTypes.Contains(request.Type)) return new RequestSendResult(false);

        var settingsJson = serverToUse.ProviderSettingsJson;
        if (overrideProfileId.HasValue && !string.IsNullOrWhiteSpace(settingsJson))
        {
            try
            {
                var dict = JsonSerializer.Deserialize<Dictionary<string, object>>(settingsJson);
                if (dict != null)
                {
                    dict["qualityProfileId"] = overrideProfileId.Value;
                    settingsJson = JsonSerializer.Serialize(dict);
                }
            }
            catch { }
        }

        var result = plugin is IReadingRequestProvider reading
            ? await SendReadingRequestAsync(reading, serverToUse, request, settingsJson, cancellationToken)
            : new RequestSendResult(await plugin.SubmitRequestAsync(
                request.ExternalId,
                request.Title,
                serverToUse.Hostname,
                serverToUse.Port,
                serverToUse.UseSsl,
                serverToUse.UrlBase,
                serverToUse.ApiKey,
                settingsJson,
                cancellationToken));

        if (!result.IsSent) return await NotSentAsync(request, result.Message);

        ForgetFailure(request);
        request.Status = RequestStatus.Processing;
        request.AssignedServerId = serverToUse.Id;
        request.UpdatedAt = DateTime.UtcNow;
        await _requestRepo.UpdateRequestAsync(request);
        await NotifyQueueChangedAsync();
        await PublishRequestEventAsync(OutgoingWebhookEvents.RequestApproved, request.Id, null);
        return result;
    }

    private async Task<RequestSendResult> SendReadingRequestAsync(IReadingRequestProvider plugin, RequestServerVM server, MediaRequest request, string settingsJson, CancellationToken cancellationToken)
    {
        var parts = await plugin.RequestAsync(Connection(server), ReadingRequestFor(request), settingsJson, cancellationToken);
        var refused = parts.Where(part => !part.IsAccepted).ToList();
        foreach (var part in refused)
            _logger.LogWarning("{Server} didn't take the request for \"{Title}\": {Reason}", server.Name, request.Title, part.Message);

        return parts.Any(part => part.IsAccepted)
            ? new RequestSendResult(true)
            : new RequestSendResult(false, refused.Select(part => part.Message).FirstOrDefault(message => !string.IsNullOrWhiteSpace(message)) ?? $"{server.Name} didn't take the request.");
    }

    private async Task<RequestSendResult> NotSentAsync(MediaRequest request, string? message)
    {
        if (!RequestTypes.IsReading(request.Type) || message == null) return new RequestSendResult(false, message);

        ForgetFailure(request);
        request.ApprovalReasons = [.. request.ApprovalReasons, RequestApprovalReasons.CouldNotSend];
        request.ApprovalNotes = [.. request.ApprovalNotes, message];
        request.UpdatedAt = DateTime.UtcNow;
        await _requestRepo.UpdateRequestAsync(request);
        await NotifyQueueChangedAsync();
        return new RequestSendResult(false, message);
    }

    private static void ForgetFailure(MediaRequest request)
    {
        var index = request.ApprovalReasons.IndexOf(RequestApprovalReasons.CouldNotSend);
        if (index < 0) return;
        request.ApprovalReasons = request.ApprovalReasons.Where((_, i) => i != index).ToList();
        request.ApprovalNotes = request.ApprovalNotes.Where((_, i) => i != index).ToList();
    }

    private static RequestServerConnection Connection(RequestServerVM server) =>
        RequestServerConnection.To(server.Hostname, server.Port, server.UseSsl, server.UrlBase, server.ApiKey);

    private static ReadingRequest ReadingRequestFor(MediaRequest request)
    {
        var details = ReadingRequestDetails.Read(request.DetailsJson);
        if (!RequestTypes.IsBook(request.Type))
        {
            var (runId, number) = ComicIssueRequest.Read(request.ExternalId);
            return new ReadingRequest { Id = runId, IssueNumbers = number == null ? [] : [number] };
        }
        return new ReadingRequest { Id = request.ExternalId, Formats = details.FormatsFor(request.Type), OnlyTheseFormats = details.OnlyAskedFormats };
    }

    public async Task<RequestProgressVM?> GetProgressAsync(Guid requestId, CancellationToken cancellationToken = default)
    {
        var request = await _requestRepo.GetRequestByIdAsync(requestId);
        if (request?.Status != RequestStatus.Processing || request.AssignedServerId is not Guid serverId) return null;

        var server = await _requestRepo.GetServerAsync(serverId, request.Type);
        if (server == null) return null;
        var plugin = _serviceProvider.GetServices<IVoraPlugin>().OfType<IReadingRequestProvider>().FirstOrDefault(p => p.Id == server.ProviderId);
        if (plugin == null) return null;

        var answer = await plugin.GetStateAsync(Connection(server), ReadingRequestFor(request), cancellationToken);
        if (answer.Value == null) return new RequestProgressVM { Stage = RequestStage.Requested, Message = answer.Message };
        var furthestBehind = answer.Value.OrderByDescending(part => part.Stage == RequestStage.NeedsAttention).ThenBy(part => part.Stage).FirstOrDefault();
        return furthestBehind == null ? null : RequestProgressVM.From(furthestBehind);
    }

    public async Task<List<RequestServerVM>> GetAllServersAsync() => await _requestRepo.GetAllServersAsync();

    public List<RequestProviderVM> GetProviders() =>
        _serviceProvider.GetServices<IVoraPlugin>()
            .OfType<IRequestProvider>()
            .Select(p => new RequestProviderVM { Id = p.Id, Name = p.Name, MediaTypes = p.SupportedMediaTypes, DefaultPort = p.DefaultPort })
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public async Task<RequestServer> AddServerAsync(SaveRequestServerDto dto)
    {
        var server = new RequestServer
        {
            Name = dto.Name,
            ProviderId = dto.ProviderId,
            MediaType = dto.MediaType,
            Hostname = dto.Hostname,
            Port = dto.Port,
            UseSsl = dto.UseSsl,
            ApiKey = dto.ApiKey,
            UrlBase = dto.UrlBase,
            IsDefault = dto.IsDefault,
            Is4K = dto.Is4K,
            ProvidesReleaseCalendar = dto.ProvidesReleaseCalendar,
            ProviderSettingsJson = dto.ProviderSettingsJson,
            IsEnabled = dto.IsEnabled
        };

        await _requestRepo.AddServerAsync(server);
        return server;
    }

    public async Task UpdateServerAsync(Guid id, SaveRequestServerDto dto)
    {
        var server = new RequestServer
        {
            Id = id,
            Name = dto.Name,
            ProviderId = dto.ProviderId,
            MediaType = dto.MediaType,
            Hostname = dto.Hostname,
            Port = dto.Port,
            UseSsl = dto.UseSsl,
            ApiKey = dto.ApiKey,
            UrlBase = dto.UrlBase,
            IsDefault = dto.IsDefault,
            Is4K = dto.Is4K,
            ProvidesReleaseCalendar = dto.ProvidesReleaseCalendar,
            ProviderSettingsJson = dto.ProviderSettingsJson,
            IsEnabled = dto.IsEnabled
        };

        await _requestRepo.UpdateServerAsync(server);
    }

    public async Task DeleteServerAsync(Guid id) => await _requestRepo.DeleteServerAsync(id);

    public async Task<List<MediaRequestVM>> GetAllRequestsAsync() => await _requestRepo.GetAllRequestsAsync();

    public async Task<int> GetPendingCountAsync() => await _requestRepo.GetPendingCountAsync();

    public async Task<IEnumerable<ProviderOptionDto>> GetProviderOptionsAsync(string providerId, string optionType, string host, int port, bool useSsl, string urlBase, string apiKey, CancellationToken cancellationToken = default)
    {
        var allPlugins = _serviceProvider.GetServices<IVoraPlugin>();
        var plugin = allPlugins.OfType<IRequestProvider>().FirstOrDefault(p => p.Id == providerId);

        if (plugin == null)
        {
            throw new InvalidOperationException($"Request plugin '{providerId}' is not loaded in the system.");
        }

        if (optionType.Equals("qualityProfiles", StringComparison.OrdinalIgnoreCase))
        {
            return await plugin.GetQualityProfilesAsync(host, port, useSsl, urlBase, apiKey, cancellationToken);
        }
        else if (optionType.Equals("rootFolders", StringComparison.OrdinalIgnoreCase))
        {
            return await plugin.GetRootFoldersAsync(host, port, useSsl, urlBase, apiKey, cancellationToken);
        }

        return new List<ProviderOptionDto>();
    }

    public async Task DeleteRequestAsync(Guid id)
    {
        await _requestRepo.DeleteRequestAsync(id);
        await NotifyQueueChangedAsync();
    }

    public async Task ResolveRequestAsync(string externalId, string type, Guid? mediaItemId = null)
    {
        if (string.IsNullOrWhiteSpace(externalId)) return;

        var request = await _requestRepo.GetRequestAsync(externalId, type);
        if (request == null || !IsOpen(request.Status)) return;

        await MarkAvailableAsync(request, mediaItemId, notifyRequesters: true);
    }

    public async Task<int> ReconcileOpenRequestsAsync(CancellationToken cancellationToken = default)
    {
        var changed = 0;
        foreach (var request in await _requestRepo.GetOpenRequestsAsync())
        {
            cancellationToken.ThrowIfCancellationRequested();

            var (isThere, mediaItemId) = await ArrivedAsync(request, cancellationToken);
            if (isThere)
            {
                await MarkAvailableAsync(request, mediaItemId, notifyRequesters: mediaItemId != null);
                changed++;
            }
            else if (request.Status == RequestStatus.Pending && await MarkSentIfAServerHasItAsync(request, cancellationToken))
            {
                changed++;
            }
        }
        return changed;
    }

    private static bool IsOpen(RequestStatus status) =>
        status is RequestStatus.Pending or RequestStatus.Approved or RequestStatus.Processing;

    private async Task MarkAvailableAsync(MediaRequest request, Guid? mediaItemId, bool notifyRequesters)
    {
        request.Status = RequestStatus.Available;
        request.UpdatedAt = DateTime.UtcNow;
        await _requestRepo.UpdateRequestAsync(request);
        await NotifyQueueChangedAsync();
        await PublishRequestEventAsync(OutgoingWebhookEvents.RequestAvailable, request.Id, mediaItemId);

        if (notifyRequesters)
        {
            await _notificationService.NotifyRequestAvailableAsync(request, mediaItemId);
        }
    }

    private async Task<bool> MarkSentIfAServerHasItAsync(MediaRequest request, CancellationToken cancellationToken)
    {
        var plugins = (_serviceProvider.GetService<IEnumerable<IVoraPlugin>>() ?? []).OfType<IRequestProvider>().ToList();
        var servers = RequestTypes.ServersFor(await _requestRepo.GetAllServersAsync(), request.Type);

        foreach (var server in servers)
        {
            var plugin = plugins.FirstOrDefault(p => p.Id == server.ProviderId);
            if (plugin == null || !plugin.SupportedMediaTypes.Contains(request.Type)) continue;

            bool hasTitle;
            try
            {
                hasTitle = plugin is IReadingRequestProvider reading
                    ? await HasReadingTitleAsync(reading, server, request, cancellationToken)
                    : await plugin.HasTitleAsync(request.ExternalId, server.Hostname, server.Port, server.UseSsl, server.UrlBase, server.ApiKey, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Couldn't ask {Server} whether it already has \"{Title}\".", server.Name, request.Title);
                continue;
            }

            if (!hasTitle) continue;

            ForgetFailure(request);
            request.Status = RequestStatus.Processing;
            request.AssignedServerId = server.Id;
            request.UpdatedAt = DateTime.UtcNow;
            await _requestRepo.UpdateRequestAsync(request);
            await NotifyQueueChangedAsync();
            _logger.LogInformation("{Server} already has \"{Title}\"; the request is marked as sent.", server.Name, request.Title);
            return true;
        }
        return false;
    }

    private static async Task<bool> HasReadingTitleAsync(IReadingRequestProvider plugin, RequestServerVM server, MediaRequest request, CancellationToken cancellationToken)
    {
        var answer = await plugin.GetStateAsync(Connection(server), ReadingRequestFor(request), cancellationToken);
        if (answer.Value == null) throw new InvalidOperationException(answer.Message);
        return answer.Value.Any(part => part.Stage != RequestStage.NotRequested);
    }

    public async Task<RequestStatus?> GetRequestStatusAsync(string externalId, string type, MediaViewer? viewer = null)
    {
        viewer ??= MediaViewer.Everyone;
        if (!viewer.CanRequest) return null;

        var request = await _requestRepo.GetRequestAsync(externalId, type);
        if (request?.Status != RequestStatus.Available || !viewer.Access.IsRestricted()) return request?.Status;

        var reachable = await _mediaRepo.GetExistingExternalIdsAsync([externalId], type, viewer.Access);
        return reachable.Count > 0 ? request.Status : null;
    }

    public async Task<bool> CanRequestAsync(Guid accountId)
    {
        var user = await _userRepo.GetUserByIdAsync(accountId);
        if (user == null || !user.CanRequestMedia) return false;

        var policy = await _approval.ForAccountAsync(user);
        return policy.Mode != RequestApprovalMode.Disabled;
    }
}