using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using NSubstitute;
using Vora.Api.Tests.Infra;
using Vora.Application.Books.Editing;

namespace Vora.Api.Tests;

public class ReadingEditEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private readonly IReadingEditManager _edits = Substitute.For<IReadingEditManager>();
    private readonly Guid _id = Guid.NewGuid();
    private readonly Guid _other = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private HttpClient CreateClient(bool isAdmin = true)
    {
        var client = factory.SharedServer(stubs => stubs.Replace(_edits)).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin: isAdmin));
        return client;
    }

    [Fact]
    public async Task Only_an_admin_can_edit_rename_or_merge()
    {
        var client = CreateClient(isAdmin: false);
        HttpResponseMessage[] answers =
        [
            await client.GetAsync($"/api/books/{_id}/edits", Token),
            await client.PutAsJsonAsync($"/api/books/{_id}/edits", new BookEdits { Title = "New" }, Token),
            await client.PutAsJsonAsync($"/api/comics/series/{_id}/edits", new ComicSeriesEdits { Title = "New" }, Token),
            await client.PutAsJsonAsync($"/api/comics/issues/{_id}/edits", new ComicIssueEdits { Title = "New" }, Token),
            await client.GetAsync($"/api/books/series/{_id}/names", Token),
            await client.PutAsJsonAsync($"/api/books/people/{_id}/name", new { name = "New" }, Token),
            await client.PostAsJsonAsync($"/api/comics/series/{_id}/merge", new { mergedId = _other }, Token),
            await client.DeleteAsync($"/api/books/people/{_id}/names/{_other}", Token)
        ];

        answers.Should().OnlyContain(answer => answer.StatusCode == HttpStatusCode.Forbidden);
        _edits.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Details_are_saved_when_there_is_a_title()
    {
        _edits.SaveBookAsync(_id, Arg.Is<BookEdits>(e => e.Title == "New" && e.LockedFields.Contains("Title")), Arg.Any<CancellationToken>()).Returns(true);

        (await CreateClient().PutAsJsonAsync($"/api/books/{_id}/edits", new { title = "New", lockedFields = new[] { "Title" } }, Token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await CreateClient().PutAsJsonAsync($"/api/books/{_id}/edits", new { title = " " }, Token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CreateClient().PutAsJsonAsync($"/api/books/{_other}/edits", new { title = "New" }, Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData(NameChange.Done, HttpStatusCode.NoContent)]
    [InlineData(NameChange.NotFound, HttpStatusCode.NotFound)]
    [InlineData(NameChange.InUse, HttpStatusCode.Conflict)]
    [InlineData(NameChange.NotAllowed, HttpStatusCode.BadRequest)]
    public async Task A_merge_and_a_rename_say_what_happened(NameChange change, HttpStatusCode expected)
    {
        _edits.MergeAsync(NamedKind.ComicSeries, _id, _other, Arg.Any<CancellationToken>()).Returns(change);
        _edits.RenameAsync(NamedKind.Person, _id, "New", Arg.Any<CancellationToken>()).Returns(change);

        (await CreateClient().PostAsJsonAsync($"/api/comics/series/{_id}/merge", new { mergedId = _other }, Token)).StatusCode.Should().Be(expected);
        (await CreateClient().PutAsJsonAsync($"/api/books/people/{_id}/name", new { name = "New" }, Token)).StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task Names_are_listed_and_removed_for_the_right_kind()
    {
        _edits.GetNamesAsync(NamedKind.BookSeries, _id, Arg.Any<CancellationToken>()).Returns(new KnownNamesVM { Id = _id, Name = "The Lights", OtherNames = [new OtherNameVM { Id = _other, Name = "Lights Saga" }] });
        _edits.ForgetNameAsync(NamedKind.BookSeries, _id, _other, Arg.Any<CancellationToken>()).Returns(true);

        var names = await CreateClient().GetFromJsonAsync<KnownNamesVM>($"/api/books/series/{_id}/names", Token);

        names?.OtherNames.Single().Name.Should().Be("Lights Saga");
        (await CreateClient().DeleteAsync($"/api/books/series/{_id}/names/{_other}", Token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await CreateClient().DeleteAsync($"/api/comics/series/{_id}/names/{_other}", Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
