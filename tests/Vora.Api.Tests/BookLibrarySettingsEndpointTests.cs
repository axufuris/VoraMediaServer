using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Vora.Api.Tests.Infra;
using Vora.Application.Libraries;

namespace Vora.Api.Tests;

public class BookLibrarySettingsEndpointTests : IClassFixture<VoraApiTestFactory>
{
    private readonly ILibraryManager _libraries = Substitute.For<ILibraryManager>();
    private readonly WebApplicationFactory<Program> _factory;

    public BookLibrarySettingsEndpointTests(VoraApiTestFactory factory)
    {
        _factory = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ILibraryManager>();
            services.AddSingleton(_libraries);
        }));
    }

    private async Task<HttpStatusCode> PostAsync(string path, object body, bool isAdmin)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin: isAdmin));
        var response = await client.PostAsJsonAsync(path, body, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    [Theory]
    [InlineData("/api/libraries/book-names/preview")]
    [InlineData("/api/libraries/shared-folders")]
    [InlineData("/api/libraries/8d0f7c55-6a0e-4b57-9d0f-0c6b1f6f3a11/left-out-folders")]
    public async Task Only_admins_reach_the_folder_tools(string path)
    {
        (await PostAsync(path, new { type = "Ebook", folderPaths = new[] { "/media/books" }, folderPath = "/media/books/x" }, isAdmin: false)).Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData(true, HttpStatusCode.NoContent)]
    [InlineData(false, HttpStatusCode.NotFound)]
    public async Task Leaving_a_folder_out_says_whether_the_library_was_found(bool found, HttpStatusCode expected)
    {
        var id = Guid.NewGuid();
        _libraries.LeaveOutFolderAsync(id, "/media/music/books").Returns(found);

        (await PostAsync($"/api/libraries/{id}/left-out-folders", new { folderPath = "/media/music/books" }, isAdmin: true)).Should().Be(expected);
    }

    [Fact]
    public async Task A_folder_outside_the_library_is_a_bad_request()
    {
        var id = Guid.NewGuid();
        _libraries.LeaveOutFolderAsync(id, "/elsewhere").Returns<bool>(_ => throw new ArgumentException("That folder isn't inside one of the library's folders."));

        (await PostAsync($"/api/libraries/{id}/left-out-folders", new { folderPath = "/elsewhere" }, isAdmin: true)).Should().Be(HttpStatusCode.BadRequest);
    }
}
