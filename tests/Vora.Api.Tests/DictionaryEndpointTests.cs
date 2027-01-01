using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using NSubstitute;
using Vora.Api.Tests.Infra;
using Vora.Application.Dictionary;

namespace Vora.Api.Tests;

public class DictionaryEndpointTests : IClassFixture<VoraApiTestFactory>
{
    private readonly VoraApiTestFactory _factory;
    private readonly IDictionaryManager _dictionary = Substitute.For<IDictionaryManager>();

    public DictionaryEndpointTests(VoraApiTestFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient(bool signedIn = true)
    {
        var client = _factory.SharedServer(stubs => stubs.Replace(_dictionary)).CreateClient();
        if (signedIn) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", JwtTestHelpers.IssueProfileToken(Guid.NewGuid(), Guid.NewGuid(), isAdmin: false));
        return client;
    }

    [Fact]
    public async Task Answers_the_meanings_with_their_credit()
    {
        var token = TestContext.Current.CancellationToken;
        _dictionary.LookUpAsync("whale", "en", Arg.Any<CancellationToken>())
            .Returns(new DictionaryResult(DictionaryOutcome.Found, new DictionaryEntryVM { Word = "whale", CreditText = "From here", Meanings = [new DictionaryMeaningVM { Word = "whale", PartOfSpeech = "Noun" }] }));

        var entry = await CreateClient().GetFromJsonAsync<DictionaryEntryVM>("/api/dictionary?word=whale&language=en", token);

        entry!.CreditText.Should().Be("From here");
        entry.Meanings.Should().ContainSingle().Which.PartOfSpeech.Should().Be("Noun");
    }

    [Theory]
    [InlineData(DictionaryOutcome.NotFound, HttpStatusCode.NotFound)]
    [InlineData(DictionaryOutcome.NotAWord, HttpStatusCode.BadRequest)]
    [InlineData(DictionaryOutcome.Unavailable, HttpStatusCode.ServiceUnavailable)]
    public async Task Says_why_there_is_no_answer(DictionaryOutcome outcome, HttpStatusCode status)
    {
        _dictionary.LookUpAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(new DictionaryResult(outcome));

        (await CreateClient().GetAsync("/api/dictionary?word=x", TestContext.Current.CancellationToken)).StatusCode.Should().Be(status);
    }

    [Fact]
    public async Task Needs_a_signed_in_profile() =>
        (await CreateClient(signedIn: false).GetAsync("/api/dictionary?word=x", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
}
