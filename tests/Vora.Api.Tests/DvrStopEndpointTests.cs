using System.Net;
using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vora.Api.Tests.Infra;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;

namespace Vora.Api.Tests;

public sealed class DvrStopEndpointTests : IClassFixture<VoraApiTestFactory>
{
    private readonly VoraApiTestFactory _factory;

    public DvrStopEndpointTests(VoraApiTestFactory factory) => _factory = factory;

    private async Task<(Guid SessionId, Guid OwnerAccountId)> SeedRecordingAsync()
    {
        var ownerAccountId = Guid.NewGuid();
        var playlist = new IptvPlaylist { Id = Guid.NewGuid(), Name = "Cable" };
        var channel = new IptvChannel { Id = Guid.NewGuid(), ExternalChannelId = "news", Name = "News", StreamUrl = "https://example.test/news", PlaylistId = playlist.Id };
        var schedule = new IptvRecordingSchedule { Id = Guid.NewGuid(), Title = "Evening News", UserId = ownerAccountId, ProfileId = Guid.NewGuid(), ChannelId = channel.Id };
        var session = new IptvRecordingSession
        {
            Id = Guid.NewGuid(),
            Title = "Evening News",
            Status = IptvRecordingSessionStatus.Recording,
            StartTime = DateTime.UtcNow.AddMinutes(-5),
            EndTime = DateTime.UtcNow.AddMinutes(55),
            ScheduleId = schedule.Id
        };

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
        db.AddRange(playlist, channel, schedule, session);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return (session.Id, ownerAccountId);
    }

    private HttpClient ClientFor(Guid accountId)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", JwtTestHelpers.IssueProfileToken(accountId, Guid.NewGuid(), false));
        return client;
    }

    private async Task<IptvRecordingSessionStatus?> StatusOfAsync(Guid sessionId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
        var session = await db.Set<IptvRecordingSession>().AsNoTracking().SingleOrDefaultAsync(s => s.Id == sessionId, TestContext.Current.CancellationToken);
        return session?.Status;
    }

    [Fact]
    public async Task The_account_that_set_the_recording_can_stop_it()
    {
        var (sessionId, owner) = await SeedRecordingAsync();

        var response = await ClientFor(owner).PostAsync($"/api/iptv/dvr/sessions/{sessionId}/stop", null, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Another_account_cannot_stop_it()
    {
        var (sessionId, _) = await SeedRecordingAsync();

        var response = await ClientFor(Guid.NewGuid()).PostAsync($"/api/iptv/dvr/sessions/{sessionId}/stop", null, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await StatusOfAsync(sessionId)).Should().Be(IptvRecordingSessionStatus.Recording);
    }
}
