using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using NSubstitute;
using Vora.Api.Tests.Infra;
using Vora.Application.Books.Translation;
using Vora.Application.Media;

namespace Vora.Api.Tests;

public class BookTranslationEndpointTests(VoraApiTestFactory factory) : IClassFixture<VoraApiTestFactory>
{
    private readonly IBookTranslator _translator = Substitute.For<IBookTranslator>();

    [Theory]
    [InlineData(TranslationOutcome.Translated, HttpStatusCode.OK)]
    [InlineData(TranslationOutcome.NotFound, HttpStatusCode.NotFound)]
    [InlineData(TranslationOutcome.NotAllowed, HttpStatusCode.BadRequest)]
    [InlineData(TranslationOutcome.Unavailable, HttpStatusCode.ServiceUnavailable)]
    public async Task Answers_the_translation_or_why_there_is_none(TranslationOutcome outcome, HttpStatusCode status)
    {
        var token = TestContext.Current.CancellationToken;
        var profile = Guid.NewGuid();
        var book = Guid.NewGuid();
        _translator.TranslateAsync(profile, book, "whale", "fr", Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(new TranslationResult(outcome, "baleine"));
        var client = factory.SharedServer(stubs => stubs.Replace(_translator)).CreateClient();
        using var anonymous = await client.PostAsJsonAsync($"/api/books/{book}/translation", new { text = "whale", to = "fr" }, token);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), profile, isAdmin: false));

        using var answer = await client.PostAsJsonAsync($"/api/books/{book}/translation", new { text = "whale", to = "fr" }, token);

        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        answer.StatusCode.Should().Be(status);
        if (outcome != TranslationOutcome.NotFound) (await answer.Content.ReadAsStringAsync(token)).Should().Contain("baleine");
    }

    [Fact]
    public async Task Says_whether_it_is_offered()
    {
        _translator.GetOptionsAsync(Arg.Any<CancellationToken>()).Returns(new TranslationOptionsVM { IsAvailable = true, LongestText = 9 });
        var client = factory.SharedServer(stubs => stubs.Replace(_translator)).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin: false));

        (await client.GetFromJsonAsync<TranslationOptionsVM>("/api/books/translation", TestContext.Current.CancellationToken))!.LongestText.Should().Be(9);
    }
}
