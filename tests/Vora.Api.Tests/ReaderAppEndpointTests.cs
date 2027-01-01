using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Vora.Api.Tests.Infra;
using Vora.Application.Books;
using Vora.Application.Books.ViewModels;
using Vora.Application.Comics;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Media;
using Vora.Application.ReaderApps;
using Vora.Application.Settings;
using Vora.Application.Users.AccessHours;
using Vora.Domain.Entities.ReaderApps;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Infrastructure.Persistence;

namespace Vora.Api.Tests;

public sealed class ReaderAppEndpointTests : IClassFixture<VoraApiTestFactory>, IDisposable
{
    private const string Secret = "abcde-fghjk-mnpqr-stuvw";
    private const string Document = "0123456789abcdef0123456789abcdef";

    private readonly VoraApiTestFactory _factory;
    private readonly IReaderAppRepository _repository = Substitute.For<IReaderAppRepository>();
    private readonly IBookRepository _books = Substitute.For<IBookRepository>();
    private readonly IComicRepository _comics = Substitute.For<IComicRepository>();
    private readonly IComicReader _comicReader = Substitute.For<IComicReader>();
    private readonly IReaderAppFiles _files = Substitute.For<IReaderAppFiles>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly ServerSetting _setting = new() { EnableReaderApps = true };
    private readonly User _account = new() { Id = Guid.NewGuid(), Email = "a@example.test", DisplayName = "Sam", HasAllLibraryAccess = true, CanDownloadBookFiles = true };
    private readonly UserProfile _profile;
    private readonly string _path = Path.GetTempFileName();

    public ReaderAppEndpointTests(VoraApiTestFactory factory)
    {
        _factory = factory;
        _profile = new UserProfile { Id = Guid.NewGuid(), Name = "Sam", UserId = _account.Id, User = _account };
        _settings.GetSettingsAsync().Returns(_setting);
        _repository.GetKeyByHashAsync(ReaderAppKeyFormat.HashOfDigest(ReaderAppKeyFormat.DigestOf(Secret)), Arg.Any<CancellationToken>())
            .Returns(new ReaderAppKey { ProfileId = _profile.Id, Profile = _profile, Name = "Kobo" });
        _repository.GetKeysAsync(default, default).ReturnsForAnyArgs([]);
        _repository.GetItemsAsync([], default).ReturnsForAnyArgs([]);
        _books.ListAsync(new BookListQuery(), default, MediaAccessFilter.Everything, default).ReturnsForAnyArgs(new BookPageVM());
        _comics.ListSeriesAsync(new ComicSeriesQuery(), default, MediaAccessFilter.Everything, default).ReturnsForAnyArgs(new ComicSeriesPageVM());
    }

    public void Dispose() => File.Delete(_path);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private HttpClient CreateClient() => Server().CreateClient();

    private WebApplicationFactory<Program> Server() => _factory.SharedServer(stubs => stubs
        .Replace(_repository).Replace(_books).Replace(_comics).Replace(_comicReader).Replace(_files).Replace(_settings));

    private HttpClient App(string secret = Secret)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("anyone:" + secret)));
        return client;
    }

    private HttpClient Koreader()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("x-auth-user", "anyone");
        client.DefaultRequestHeaders.Add("x-auth-key", ReaderAppKeyFormat.DigestOf(Secret));
        return client;
    }

    private HttpClient Viewer()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(_account.Id, _profile.Id));
        return client;
    }

    [Theory]
    [InlineData("/opds")]
    [InlineData("/koreader/syncs/progress/" + Document)]
    public async Task A_reading_app_is_held_to_the_profiles_allowed_hours(string address)
    {
        var anotherDay = DateTime.UtcNow.AddDays(3).DayOfWeek;
        var server = Server();
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
            _profile.AccessSchedules.Add(new ProfileAccessSchedule { DayOfWeek = anotherDay, StartTime = TimeSpan.FromHours(8), EndTime = TimeSpan.FromHours(9) });
            db.AddRange(_account, _profile);
            await db.SaveChangesAsync(Token);
        }
        await server.Services.GetRequiredService<IProfileHours>().RefreshAsync(now: true);

        using var answer = await App().GetAsync(address, Token);

        answer.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await answer.Content.ReadAsStringAsync(Token)).Should().Contain($"Sam can use Vora again on {anotherDay} at 8:00 AM.");
    }

    [Theory]
    [InlineData("/opds")]
    [InlineData("/opds/v2")]
    [InlineData("/koreader/users/auth")]
    [InlineData("/koreader/syncs/progress/" + Document)]
    public async Task Nothing_answers_until_an_admin_turns_reading_apps_on(string address)
    {
        _setting.EnableReaderApps = false;

        using var app = await App().GetAsync(address, Token);
        using var stranger = await CreateClient().GetAsync(address, Token);
        using var keys = await Viewer().GetAsync("/api/reader-apps", Token);

        new[] { app.StatusCode, stranger.StatusCode, keys.StatusCode }.Should().OnlyContain(status => status == HttpStatusCode.NotFound);
        await _repository.DidNotReceiveWithAnyArgs().GetKeyByHashAsync(default!, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_catalog_asks_for_a_key_and_takes_one_as_the_password()
    {
        using var stranger = await CreateClient().GetAsync("/opds", Token);
        using var wrong = await App("wrong-wrong").GetAsync("/opds", Token);
        using var signedInViewer = await Viewer().GetAsync("/opds", Token);
        using var right = await App().GetAsync("/opds", Token);

        stranger.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        stranger.Headers.WwwAuthenticate.Should().ContainSingle().Which.Scheme.Should().Be("Basic");
        wrong.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        signedInViewer.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        right.StatusCode.Should().Be(HttpStatusCode.OK);
        right.Content.Headers.ContentType?.MediaType.Should().Be("application/atom+xml");
    }

    [Fact]
    public async Task A_key_opens_nothing_but_the_reading_apps_addresses()
    {
        using var api = await App().GetAsync("/api/reader-apps", Token);
        using var books = await App().GetAsync("/api/books", Token);

        api.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        books.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_disabled_account_loses_its_keys()
    {
        _account.DisabledAt = DateTime.UtcNow;

        using var response = await App().GetAsync("/opds", Token);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Guessing_keys_is_stopped()
    {
        var client = App("wrong-wrong");
        for (var attempt = 0; attempt < Vora.Api.Authentication.AddressAttempts.PermitLimit; attempt++) (await client.GetAsync("/opds", Token)).Dispose();

        using var response = await client.GetAsync("/opds", Token);

        response.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Theory]
    [InlineData("/opds")]
    [InlineData("/opds/v2")]
    public async Task The_catalog_keeps_to_the_profiles_rating_limit_and_libraries(string root)
    {
        var library = Guid.NewGuid();
        _account.HasAllLibraryAccess = false;
        _account.AllowedLibraryIds = [library];
        _profile.AllowedBookRatings = ["Kids"];
        _profile.BlockUnratedContent = true;

        using var response = await App().GetAsync(root + "/books", Token);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await _books.Received(1).ListAsync(Arg.Any<BookListQuery>(), _profile.Id,
            Arg.Is<MediaAccessFilter>(access => access.AllowedBookRatings.Contains("Kids") && access.BlockUnratedContent && !access.HasAllLibraryAccess && access.AllowedLibraryIds.Contains(library)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Files_need_the_download_permission()
    {
        var (item, file) = (Guid.NewGuid(), Guid.NewGuid());
        await File.WriteAllTextAsync(_path, "book", Token);
        _repository.GetFileAsync(item, file, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(new ReaderAppItemFile(file, _path, "epub", 4));

        using var allowed = await App().GetAsync($"/opds/files/{item}/{file}", Token);
        _account.CanDownloadBookFiles = false;
        using var refused = await App().GetAsync($"/opds/files/{item}/{file}", Token);
        using var shelf = await App().GetAsync("/opds/books", Token);

        allowed.StatusCode.Should().Be(HttpStatusCode.OK);
        allowed.Content.Headers.ContentType?.MediaType.Should().Be("application/epub+zip");
        allowed.Content.Headers.ContentDisposition?.FileName?.Trim('"').Should().Be(Path.GetFileName(_path));
        await _files.Received(1).RecogniseAsync(file, _path, Arg.Any<CancellationToken>());
        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        shelf.StatusCode.Should().Be(HttpStatusCode.OK);
        await _books.DidNotReceiveWithAnyArgs().ListAsync(default!, default, default!, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task KOReader_can_sign_in_but_not_make_an_account()
    {
        using var signIn = await Koreader().GetAsync("/koreader/users/auth", Token);
        using var register = await CreateClient().PostAsJsonAsync("/koreader/users/create", new { username = "sam", password = "x" }, Token);

        signIn.StatusCode.Should().Be(HttpStatusCode.OK);
        (await signIn.Content.ReadAsStringAsync(Token)).Should().Be("""{"authorized":"OK"}""");
        register.StatusCode.Should().Be(HttpStatusCode.PaymentRequired);
        (await register.Content.ReadAsStringAsync(Token)).Should().Contain("settings in Vora");
    }

    [Fact]
    public async Task A_place_is_kept_for_a_book_Vora_does_not_know()
    {
        using var nothing = await Koreader().GetAsync("/koreader/syncs/progress/" + Document, Token);
        using var content = new StringContent($$"""{"document":"{{Document}}","progress":"12","percentage":0.25,"device":"Kobo","device_id":"AB","metadata":{"title":"x"} }""", Encoding.UTF8, "application/json");
        using var saved = await Koreader().PutAsync("/koreader/syncs/progress", content, Token);
        using var malformed = await Koreader().PutAsJsonAsync("/koreader/syncs/progress", new { document = "../x", progress = "1", percentage = 0.1, device = "Kobo" }, Token);

        (await nothing.Content.ReadAsStringAsync(Token)).Should().Be("{}");
        saved.StatusCode.Should().Be(HttpStatusCode.OK);
        (await saved.Content.ReadAsStringAsync(Token)).Should().Contain(Document).And.Contain("timestamp");
        malformed.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await _repository.Received(1).SavePlaceAsync(
            Arg.Is<ReaderAppPlace>(p => p.ProfileId == _profile.Id && p.Document == Document && p.Progress == "12" && p.DeviceId == "AB"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_profile_makes_a_key_and_sees_it_once()
    {
        using var made = await Viewer().PostAsJsonAsync("/api/reader-apps/keys", new { name = " Kobo " }, Token);
        using var unnamed = await Viewer().PostAsJsonAsync("/api/reader-apps/keys", new { name = " " }, Token);
        var created = await made.Content.ReadFromJsonAsync<CreatedReaderAppKeyVM>(Token);

        unnamed.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        created?.Key.Name.Should().Be("Kobo");
        await _repository.Received(1).AddKeyAsync(
            Arg.Is<ReaderAppKey>(k => k.ProfileId == _profile.Id && k.KeyHash == ReaderAppKeyFormat.HashOfDigest(ReaderAppKeyFormat.DigestOf(created!.Secret))), Arg.Any<CancellationToken>());
    }
}
