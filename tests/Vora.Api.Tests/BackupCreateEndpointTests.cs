using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Vora.Api.Tests.Infra;
using Vora.Application.Backups;
using Vora.Application.Backups.ViewModels;

namespace Vora.Api.Tests;

public class BackupCreateEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private readonly IBackupManager _backups = Substitute.For<IBackupManager>();

    private WebApplicationFactory<Program> Host() => factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
    {
        services.RemoveAll<IBackupManager>();
        services.AddSingleton(_backups);
    }));

    private static HttpClient AdminClient(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin: true));
        return client;
    }

    [Fact]
    public async Task A_backup_is_made_with_no_body_an_empty_reason_or_a_reason_of_its_own()
    {
        _backups.CreateBackupAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new BackupSummaryVM { FileName = "vora-backup.zip" });
        using var host = Host();
        using var client = AdminClient(host);

        using var bare = await client.PostAsync("/api/admin/backups", null, TestContext.Current.CancellationToken);
        using var blank = await client.PostAsync("/api/admin/backups", new StringContent("{\"reason\":\" \"}", System.Text.Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);
        using var named = await client.PostAsync("/api/admin/backups", new StringContent("{\"reason\":\"before the upgrade\"}", System.Text.Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

        bare.StatusCode.Should().Be(HttpStatusCode.OK);
        blank.StatusCode.Should().Be(HttpStatusCode.OK);
        named.StatusCode.Should().Be(HttpStatusCode.OK);
        Received.InOrder(() =>
        {
            _backups.CreateBackupAsync("manual", Arg.Any<CancellationToken>());
            _backups.CreateBackupAsync("manual", Arg.Any<CancellationToken>());
            _backups.CreateBackupAsync("before the upgrade", Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task A_body_that_is_not_json_makes_no_backup()
    {
        using var host = Host();
        using var client = AdminClient(host);

        using var response = await client.PostAsync("/api/admin/backups", new StringContent("before the upgrade", System.Text.Encoding.UTF8, "text/plain"), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await _backups.DidNotReceive().CreateBackupAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
}
