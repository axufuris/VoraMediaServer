using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vora.Api.Tests.Infra;
using Vora.Domain.Entities.Streaming;
using Vora.Infrastructure.Persistence;

namespace Vora.Api.Tests;

public class StreamSessionOwnershipTests : IClassFixture<VoraApiTestFactory>
{
    private readonly VoraApiTestFactory _factory;

    public StreamSessionOwnershipTests(VoraApiTestFactory factory)
    {
        _factory = factory;
    }

    private HttpClient ClientFor(Guid accountId)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(accountId, Guid.NewGuid()));
        return client;
    }

    private async Task<StreamSession> SeedSessionAsync(Guid accountId, DateTime? endedAt = null)
    {
        var session = new StreamSession
        {
            MediaItemId = Guid.NewGuid(),
            MediaPartId = Guid.NewGuid(),
            UserId = accountId,
            UserProfileId = Guid.NewGuid(),
            ClientDeviceId = Guid.NewGuid(),
            Strategy = "DirectPlay",
            VideoStrategy = "DirectPlay",
            AudioStrategy = "DirectPlay",
            SubtitleStrategy = "None",
            StartedAt = DateTime.UtcNow.AddMinutes(-20),
            LastPingAt = DateTime.UtcNow.AddMinutes(-12),
            EndedAt = endedAt,
            CurrentPosition = 600
        };
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
        db.StreamSessions.Add(session);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return session;
    }

    private async Task<StreamSession> ReadAsync(Guid id)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
        return await db.StreamSessions.AsNoTracking().SingleAsync(s => s.Id == id, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_ping_for_another_accounts_session_is_not_found_and_changes_nothing()
    {
        var swept = await SeedSessionAsync(Guid.NewGuid(), endedAt: DateTime.UtcNow.AddMinutes(-12));
        using var stranger = ClientFor(Guid.NewGuid());

        using var response = await stranger.PutAsJsonAsync($"/api/streaming/sessions/{swept.Id}/ping", new { currentPosition = 1800, duration = 3600, isPaused = false }, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var after = await ReadAsync(swept.Id);
        after.EndedAt.Should().Be(swept.EndedAt);
        after.CurrentPosition.Should().Be(600);
    }

    [Fact]
    public async Task A_ping_for_a_session_that_does_not_exist_is_not_found()
    {
        using var client = ClientFor(Guid.NewGuid());

        using var response = await client.PutAsJsonAsync($"/api/streaming/sessions/{Guid.NewGuid()}/ping", new { currentPosition = 10, duration = 3600, isPaused = false }, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Stopping_another_accounts_session_leaves_it_playing()
    {
        var playing = await SeedSessionAsync(Guid.NewGuid());
        using var stranger = ClientFor(Guid.NewGuid());

        using var response = await stranger.DeleteAsync($"/api/streaming/sessions/{playing.Id}", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ReadAsync(playing.Id)).EndedAt.Should().BeNull();
    }
}
