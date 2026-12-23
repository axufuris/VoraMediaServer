using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vora.Api.Tests.Infra;
using Vora.Domain.Entities.Users;
using Vora.Infrastructure.Persistence;

namespace Vora.Api.Tests;

public class ProfileManagementPermissionTests : IClassFixture<VoraApiTestFactory>
{
    private readonly VoraApiTestFactory _factory;

    public ProfileManagementPermissionTests(VoraApiTestFactory factory)
    {
        _factory = factory;
    }

    private sealed record Household(Guid AccountId, Guid MainId, Guid ChildId, Guid SiblingId);

    private async Task<Household> SeedAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
        var user = new User { Email = $"{Guid.NewGuid():N}@example.com", DisplayName = "Parent" };
        var main = new UserProfile { Name = "Parent", UserId = user.Id, IsAdmin = true };
        var child = Restricted(user.Id, "Kid");
        var sibling = Restricted(user.Id, "Sibling");
        db.AddRange(user, main, child, sibling);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return new Household(user.Id, main.Id, child.Id, sibling.Id);
    }

    private static UserProfile Restricted(Guid accountId, string name) => new()
    {
        Name = name,
        UserId = accountId,
        HasAllLibraryAccess = false,
        BlockUnratedContent = true,
        AllowedMovieRatings = ["G"],
        AllowedTvRatings = ["TV-Y"],
        CanRecordLiveTv = false
    };

    private HttpClient ProfileClient(Guid accountId, Guid profileId)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(accountId, profileId, hasAllLibraryAccess: false, hasAllRatings: false));
        return client;
    }

    private HttpClient AccountClient(Guid accountId)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueAccountToken(accountId));
        return client;
    }

    private static object Unrestricted(string name) => new
    {
        name,
        hasAllLibraryAccess = true,
        blockUnratedContent = false,
        allowedMovieRatings = Array.Empty<string>(),
        allowedTvRatings = Array.Empty<string>(),
        allowedMusicRatings = Array.Empty<string>(),
        canRecordLiveTv = true
    };

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, Guid profileId, object body) =>
        client.PutAsJsonAsync($"/api/users/profiles/{profileId}", body, TestContext.Current.CancellationToken);

    private async Task<UserProfile?> LoadAsync(Guid profileId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
        return await db.Set<UserProfile>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == profileId, TestContext.Current.CancellationToken);
    }

    private static void ShouldStillBeRestricted(UserProfile? profile)
    {
        profile.Should().NotBeNull();
        profile!.HasAllLibraryAccess.Should().BeFalse();
        profile.BlockUnratedContent.Should().BeTrue();
        profile.AllowedMovieRatings.Should().Equal("G");
        profile.AllowedTvRatings.Should().Equal("TV-Y");
        profile.CanRecordLiveTv.Should().BeFalse();
    }

    [Fact]
    public async Task A_child_profile_renaming_itself_keeps_its_parental_controls()
    {
        var home = await SeedAsync();
        using var client = ProfileClient(home.AccountId, home.ChildId);

        using var response = await PutAsync(client, home.ChildId, Unrestricted("Big Kid"));

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var child = await LoadAsync(home.ChildId);
        child!.Name.Should().Be("Big Kid");
        ShouldStillBeRestricted(child);
    }

    [Fact]
    public async Task A_child_profile_cannot_edit_another_profile_on_the_account()
    {
        var home = await SeedAsync();
        using var client = ProfileClient(home.AccountId, home.ChildId);

        using var response = await PutAsync(client, home.SiblingId, Unrestricted("Sibling"));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        ShouldStillBeRestricted(await LoadAsync(home.SiblingId));
    }

    [Fact]
    public async Task A_child_profile_cannot_create_a_profile()
    {
        var home = await SeedAsync();
        using var client = ProfileClient(home.AccountId, home.ChildId);

        using var response = await client.PostAsJsonAsync($"/api/users/{home.AccountId}/profiles", Unrestricted("Free"), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_child_profile_cannot_delete_a_profile()
    {
        var home = await SeedAsync();
        using var client = ProfileClient(home.AccountId, home.ChildId);

        using var response = await client.DeleteAsync($"/api/users/profiles/{home.SiblingId}", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await LoadAsync(home.SiblingId)).Should().NotBeNull();
    }

    [Fact]
    public async Task A_child_profile_cannot_switch_ai_playlists_for_another_profile()
    {
        var home = await SeedAsync();
        using var client = ProfileClient(home.AccountId, home.ChildId);

        using var response = await client.PutAsJsonAsync($"/api/users/profiles/{home.SiblingId}/ai-playlists", new { enabled = true }, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_main_profile_can_lift_a_childs_parental_controls()
    {
        var home = await SeedAsync();
        using var client = ProfileClient(home.AccountId, home.MainId);

        using var response = await PutAsync(client, home.ChildId, Unrestricted("Kid"));

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var child = await LoadAsync(home.ChildId);
        child!.HasAllLibraryAccess.Should().BeTrue();
        child.AllowedMovieRatings.Should().BeEmpty();
        child.CanRecordLiveTv.Should().BeTrue();
    }

    [Fact]
    public async Task The_main_profile_can_create_and_delete_profiles()
    {
        var home = await SeedAsync();
        using var client = ProfileClient(home.AccountId, home.MainId);

        using var created = await client.PostAsJsonAsync($"/api/users/{home.AccountId}/profiles", new { name = "Guest" }, TestContext.Current.CancellationToken);
        using var deleted = await client.DeleteAsync($"/api/users/profiles/{home.SiblingId}", TestContext.Current.CancellationToken);

        created.StatusCode.Should().Be(HttpStatusCode.Created);
        deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await LoadAsync(home.SiblingId)).Should().BeNull();
    }

    [Fact]
    public async Task The_account_sign_in_can_still_manage_profiles()
    {
        var home = await SeedAsync();
        using var client = AccountClient(home.AccountId);

        using var response = await PutAsync(client, home.ChildId, Unrestricted("Kid"));

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await LoadAsync(home.ChildId))!.HasAllLibraryAccess.Should().BeTrue();
    }

    [Fact]
    public async Task Another_accounts_details_and_history_are_refused()
    {
        var home = await SeedAsync();
        var other = await SeedAsync();
        using var client = ProfileClient(home.AccountId, home.MainId);

        using var account = await client.GetAsync($"/api/users/{other.AccountId}", TestContext.Current.CancellationToken);
        using var history = await client.GetAsync($"/api/users/{other.AccountId}/play-history?page=1&pageSize=10", TestContext.Current.CancellationToken);

        account.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        history.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
