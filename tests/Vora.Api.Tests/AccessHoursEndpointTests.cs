using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Vora.Api.Tests.Infra;
using Vora.Application.Users.AccessHours;
using Vora.Domain.Entities.Users;
using Vora.Infrastructure.Persistence;

namespace Vora.Api.Tests;

public class AccessHoursEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private sealed record Household(Guid AccountId, Guid MainId, Guid KidId);

    private static readonly DayOfWeek AnotherDay = DateTime.UtcNow.AddDays(3).DayOfWeek;

    private static ProfileAccessSchedule Closed() => new() { DayOfWeek = AnotherDay, StartTime = TimeSpan.FromHours(8), EndTime = TimeSpan.FromHours(9) };

    private async Task<Household> SeedAsync(bool adminAccount = false, bool mainHasHours = false, bool kidHasHours = true)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
        var user = new User { Email = $"{Guid.NewGuid():N}@example.com", DisplayName = "Parent", IsAdmin = adminAccount };
        var main = new UserProfile { Name = "Parent", UserId = user.Id, IsAdmin = true };
        var kid = new UserProfile { Name = "Kid", UserId = user.Id };
        if (mainHasHours) main.AccessSchedules.Add(Closed());
        if (kidHasHours) kid.AccessSchedules.Add(Closed());
        db.AddRange(user, main, kid);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await factory.Services.GetRequiredService<IProfileHours>().RefreshAsync(now: true);
        return new Household(user.Id, main.Id, kid.Id);
    }

    private HttpClient As(Guid accountId, Guid profileId, bool isAdmin = false)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(accountId, profileId, isAdmin));
        return client;
    }

    [Theory]
    [InlineData("/api/libraries")]
    [InlineData("/api/playlists")]
    [InlineData("/api/music/likes")]
    public async Task Outside_its_hours_a_profile_is_told_when_it_can_come_back(string route)
    {
        var home = await SeedAsync();
        using var client = As(home.AccountId, home.KidId);

        using var answer = await client.GetAsync(route, TestContext.Current.CancellationToken);

        answer.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var problem = await answer.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        problem.GetProperty("title").GetString().Should().Be("Outside this profile's allowed hours");
        problem.GetProperty("detail").GetString().Should().Be($"Kid can use Vora again on {AnotherDay} at 8:00 AM.");
        problem.GetProperty("code").GetString().Should().Be("outside_allowed_hours");
        problem.GetProperty("opensAt").GetDateTime().Should().BeAfter(DateTime.UtcNow);
    }

    [Theory]
    [InlineData("check", false)]
    [InlineData("progress", false)]
    [InlineData("prepare", true)]
    public async Task Outside_its_hours_a_profile_keeps_its_downloads_and_its_places_but_saves_nothing_new(string route, bool isRefused)
    {
        var home = await SeedAsync();
        using var client = As(home.AccountId, home.KidId);

        using var answer = await client.PostAsJsonAsync($"/api/downloads/{route}", new { items = Array.Empty<object>(), entries = Array.Empty<object>() }, TestContext.Current.CancellationToken);

        (answer.StatusCode == HttpStatusCode.Forbidden).Should().Be(isRefused);
        (await answer.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Contains("outside_allowed_hours", StringComparison.Ordinal).Should().Be(isRefused);
    }

    [Fact]
    public async Task Hours_set_in_one_time_zone_are_read_in_another()
    {
        var home = await SeedAsync(kidHasHours: false);
        using var parent = As(home.AccountId, home.MainId);
        parent.DefaultRequestHeaders.Add("X-Vora-Time-Zone", "America/Phoenix");
        using var save = await parent.PutAsJsonAsync($"/api/users/profiles/{home.KidId}", new { name = "Kid", accessSchedules = new[] { new { dayOfWeek = (int)AnotherDay, startTime = "08:00", endTime = "09:00" } } }, TestContext.Current.CancellationToken);
        save.StatusCode.Should().Be(HttpStatusCode.NoContent);

        async Task<JsonElement> BlockAsync(HttpClient client)
        {
            var account = await client.GetFromJsonAsync<JsonElement>($"/api/users/{home.AccountId}", TestContext.Current.CancellationToken);
            return account.GetProperty("profiles").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Kid").GetProperty("accessSchedules")[0];
        }

        (await BlockAsync(parent)).GetProperty("startTime").GetString().Should().Be("08:00");
        using var elsewhere = As(home.AccountId, home.MainId);
        elsewhere.DefaultRequestHeaders.Add("X-Vora-Time-Zone", "Asia/Tokyo");
        var block = await BlockAsync(elsewhere);
        block.GetProperty("dayOfWeek").GetInt32().Should().Be(((int)AnotherDay + 1) % 7);
        block.GetProperty("startTime").GetString().Should().Be("00:00");
        block.GetProperty("timeZone").GetString().Should().Be("America/Phoenix");

        using var kid = As(home.AccountId, home.KidId);
        kid.DefaultRequestHeaders.Add("X-Vora-Time-Zone", "America/Phoenix");
        using var refused = await kid.GetAsync("/api/libraries", TestContext.Current.CancellationToken);
        (await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("at 8:00 AM");
        var hours = await kid.GetFromJsonAsync<JsonElement>("/api/users/profiles/me/access-hours", TestContext.Current.CancellationToken);
        hours.GetProperty("timeZone").GetString().Should().Be("America/Phoenix");
    }

    [Fact]
    public async Task It_cannot_start_a_film_or_change_its_own_hours()
    {
        var home = await SeedAsync();
        using var client = As(home.AccountId, home.KidId);

        using var start = await client.PostAsJsonAsync("/api/streaming/start", new { mediaId = Guid.NewGuid() }, TestContext.Current.CancellationToken);
        using var edit = await client.PutAsJsonAsync($"/api/users/profiles/{home.KidId}", new { name = "Kid" }, TestContext.Current.CancellationToken);

        start.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        edit.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("/api/books/{0}/progress")]
    [InlineData("/api/comics/issues/{0}/progress")]
    [InlineData("/api/podcasts/episodes/{0}/state")]
    public async Task The_place_in_what_was_open_can_still_be_saved(string route)
    {
        var home = await SeedAsync();
        using var client = As(home.AccountId, home.KidId);

        using var answer = await client.PostAsJsonAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture, route, Guid.NewGuid()), new { }, TestContext.Current.CancellationToken);

        (await answer.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().NotContain("outside_allowed_hours");
        answer.StatusCode.Should().NotBe(HttpStatusCode.Forbidden);
        answer.StatusCode.Should().NotBe(HttpStatusCode.MethodNotAllowed);
    }

    [Fact]
    public async Task It_can_still_switch_to_another_profile()
    {
        var home = await SeedAsync();
        using var client = As(home.AccountId, home.KidId);

        using var profiles = await client.GetAsync($"/api/users/{home.AccountId}", TestContext.Current.CancellationToken);
        using var switched = await client.PostAsJsonAsync($"/api/auth/exchange-profile-token?accountId={home.AccountId}&profileId={home.MainId}", new { }, TestContext.Current.CancellationToken);

        profiles.StatusCode.Should().Be(HttpStatusCode.OK);
        switched.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Profiles_without_hours_notice_nothing()
    {
        var home = await SeedAsync();
        var other = await SeedAsync(kidHasHours: false);
        using var main = As(home.AccountId, home.MainId);
        using var kid = As(other.AccountId, other.KidId);

        (await main.GetAsync("/api/libraries", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await kid.GetAsync("/api/libraries", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        var hours = await kid.GetFromJsonAsync<ProfileHoursVM>("/api/users/profiles/me/access-hours", TestContext.Current.CancellationToken);
        hours.Should().BeEquivalentTo(new { IsLimited = false, IsOpen = true });
    }

    [Fact]
    public async Task Hours_never_shut_out_a_server_admin_but_do_hold_for_the_other_profiles_of_the_account()
    {
        var home = await SeedAsync(adminAccount: true, mainHasHours: true);
        using var admin = As(home.AccountId, home.MainId, isAdmin: true);
        using var kid = As(home.AccountId, home.KidId);

        (await admin.GetAsync("/api/libraries", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.GetAsync("/api/users", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await kid.GetAsync("/api/libraries", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Hours_never_shut_out_the_main_profile_of_an_ordinary_account()
    {
        var home = await SeedAsync(mainHasHours: true);
        using var main = As(home.AccountId, home.MainId);

        (await main.GetAsync("/api/libraries", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Only_a_server_admin_sees_the_notice()
    {
        var home = await SeedAsync(adminAccount: true);
        using var admin = As(home.AccountId, home.MainId, isAdmin: true);
        using var kid = As(home.AccountId, home.MainId);

        (await admin.GetAsync("/api/settings/allowed-hours-notice", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await kid.GetAsync("/api/settings/allowed-hours-notice", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_closed_profile_can_read_its_hours()
    {
        var home = await SeedAsync();
        using var client = As(home.AccountId, home.KidId);

        var hours = await client.GetFromJsonAsync<ProfileHoursVM>("/api/users/profiles/me/access-hours", TestContext.Current.CancellationToken);

        hours.Should().BeEquivalentTo(new { IsLimited = true, IsOpen = false, Message = $"Kid can use Vora again on {AnotherDay} at 8:00 AM." });
        hours?.TimeZone.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task Saving_the_hours_counts_at_once_and_a_time_it_cannot_read_is_refused()
    {
        var home = await SeedAsync(kidHasHours: false);
        using var main = As(home.AccountId, home.MainId);
        using var kid = As(home.AccountId, home.KidId);
        object Hours(string end) => new { name = "Kid", hasAllLibraryAccess = true, accessSchedules = new[] { new { dayOfWeek = (int)AnotherDay, startTime = "08:00", endTime = end } } };

        using var refused = await main.PutAsJsonAsync($"/api/users/profiles/{home.KidId}", Hours("8pm-ish"), TestContext.Current.CancellationToken);
        (await kid.GetAsync("/api/libraries", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        using var saved = await main.PutAsJsonAsync($"/api/users/profiles/{home.KidId}", Hours("20:00"), TestContext.Current.CancellationToken);

        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        saved.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await kid.GetAsync("/api/libraries", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
