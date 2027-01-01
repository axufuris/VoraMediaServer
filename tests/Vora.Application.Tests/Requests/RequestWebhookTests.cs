using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Integrations;
using Vora.Application.Media;
using Vora.Application.Requests;
using Vora.Application.Requests.Approval;
using Vora.Application.Requests.ViewModels;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Domain.Entities.Requests;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Requests;

public class RequestWebhookTests
{
    private readonly IRequestRepository _requests = Substitute.For<IRequestRepository>();
    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IOutgoingWebhookPublisher _publisher = Substitute.For<IOutgoingWebhookPublisher>();
    private readonly RequestManager _manager;

    public RequestWebhookTests()
    {
        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(IOutgoingWebhookPublisher)).Returns(_publisher);
        _publisher.Wants(Arg.Any<string>()).Returns(true);
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(new ServerSetting());
        var approval = new RequestApprovalManager(settings, _users, _requests, Substitute.For<IReadingApprovalFacts>(), services, NullLogger<RequestApprovalManager>.Instance);
        _manager = new RequestManager(_requests, _media, _users, Substitute.For<IRequestNotificationService>(), Substitute.For<IClientNotifier>(),
            NullLogger<RequestManager>.Instance, services, approval, Substitute.For<IRequestedBookRepository>());
    }

    private static MediaRequestVM View(Guid id, RequestStatus status) => new()
    {
        Id = id,
        ExternalId = "438631",
        ProviderId = "tmdb",
        Title = "Dune",
        Type = "Movie",
        Status = (int)status,
        Requesters = [new MediaRequestUserVM { Profile = new UserProfileSimpleVM { Name = "Sam" } }]
    };

    [Fact]
    public async Task A_new_request_is_told_to_webhooks_with_who_asked()
    {
        var user = new User { Id = Guid.NewGuid(), Email = "sam@example.test", DisplayName = "Sam", CanRequestMedia = true };
        var profile = new UserProfile { Id = Guid.NewGuid(), Name = "Sam", UserId = user.Id };
        _users.GetProfileByIdAsync(profile.Id).Returns(profile);
        _users.GetUserByIdAsync(user.Id).Returns(user);
        _requests.GetAllServersAsync().Returns([new RequestServerVM { Id = Guid.NewGuid(), Name = "Radarr", ProviderId = "radarr", MediaType = "Movie", IsEnabled = true }]);
        Guid? created = null;
        await _requests.AddRequestAsync(Arg.Do<MediaRequest>(r => created = r.Id));
        _requests.GetRequestViewAsync(Arg.Any<Guid>()).Returns(call => View(call.Arg<Guid>(), RequestStatus.Pending));

        await _manager.ProcessWatchlistAdditionAsync("438631", "tmdb", "Dune", "Movie", "poster.jpg", profile.Id, null);

        created.Should().NotBeNull();
        _publisher.Received(1).Publish(OutgoingWebhookEvents.RequestCreated,
            Arg.Is<RequestEventData>(d => d.RequestId == created && d.Title == "Dune" && d.TmdbId == "438631" && d.Status == "Pending" && d.RequestedBy.SequenceEqual(new[] { "Sam" })),
            null);
    }

    [Fact]
    public async Task A_request_that_becomes_available_is_told_with_its_title()
    {
        var request = new MediaRequest { ExternalId = "438631", Type = "Movie", Title = "Dune", Status = RequestStatus.Processing };
        var itemId = Guid.NewGuid();
        _requests.GetRequestAsync("438631", "Movie").Returns(request);
        _requests.GetRequestViewAsync(request.Id).Returns(View(request.Id, RequestStatus.Available));

        await _manager.ResolveRequestAsync("438631", "Movie", itemId);

        _publisher.Received(1).Publish(OutgoingWebhookEvents.RequestAvailable, Arg.Is<RequestEventData>(d => d.Status == "Available"), itemId);
    }

    [Fact]
    public async Task A_webhook_failure_never_breaks_the_request()
    {
        var request = new MediaRequest { ExternalId = "438631", Type = "Movie", Title = "Dune", Status = RequestStatus.Processing };
        _requests.GetRequestAsync("438631", "Movie").Returns(request);
        _requests.GetRequestViewAsync(request.Id).Returns<MediaRequestVM?>(_ => throw new InvalidOperationException("database busy"));

        var resolve = () => _manager.ResolveRequestAsync("438631", "Movie");

        await resolve.Should().NotThrowAsync();
        request.Status.Should().Be(RequestStatus.Available);
    }
}
