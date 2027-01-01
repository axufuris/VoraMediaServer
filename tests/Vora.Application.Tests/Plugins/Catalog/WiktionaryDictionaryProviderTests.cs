using System.Net;
using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.Wiktionary;

namespace Vora.Application.Tests.Plugins.Catalog;

public sealed class WiktionaryDictionaryProviderTests
{
    private const string Ran = """
        {"en":[{"partOfSpeech":"Symbol","language":"Translingual","definitions":[{"definition":"<i>ISO 639-3 code</i>"}]},
               {"partOfSpeech":"Verb","language":"English","definitions":[{"definition":"<span class=\"form-of-definition use-with-mention\">simple <a rel=\"mw:WikiLink\" href=\"/wiki/past\">past</a> of <span class=\"form-of-definition-link\"><i class=\"Latn mention\" lang=\"en\"><a rel=\"mw:WikiLink\" href=\"/wiki/run#English\" title=\"run\">run</a></i></span></span>"}]},
               {"partOfSpeech":"Noun","language":"English","definitions":[{"definition":"Yarns coiled on a spun-yarn winch."}]}],
         "nl":[{"partOfSpeech":"Verb","language":"Dutch","definitions":[{"definition":"A Dutch verb"}]}]}
        """;

    private const string Run = """
        {"en":[{"partOfSpeech":"Verb","language":"English","definitions":[{"definition":""},
                 {"definition":"<!-- a > b -->To move <b>swiftly</b>.\n<ol><li>To move on two feet.</li></ol>","parsedExamples":[{"example":"<i>Run</i>, and you might still catch the train!"}]},
                 {"definition":"To move on two feet."},{"definition":"To move on two feet."}]},
               {"partOfSpeech":"Noun","language":"English","definitions":[{"definition":"Act of running."}]}]}
        """;

    private readonly CatalogTestHost _host = new();
    private readonly WiktionaryDictionaryProvider _provider;
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public WiktionaryDictionaryProviderTests()
    {
        _provider = new WiktionaryDictionaryProvider(_host, _host, _host.Logger<WiktionaryDictionaryProvider>(), _host.Gate());
    }

    private IEnumerable<string> Asked => _host.Requests.Select(request => request.AbsolutePath.Split('/')[^1]);

    [Fact]
    public async Task A_changed_form_is_followed_by_the_meanings_of_its_root()
    {
        _host.Answer("/definition/ran", Ran).Answer("/definition/run", Run);

        var entry = (await _provider.LookUpAsync("ran", "en", Token)).Value!;

        entry.Url.Should().Be("https://en.wiktionary.org/wiki/ran");
        entry.Meanings.Select(meaning => (meaning.Word, meaning.PartOfSpeech)).Should().Equal(("ran", "Verb"), ("run", "Verb"), ("ran", "Noun"));
        entry.Meanings[0].Definitions.Should().Equal(new DictionaryDefinition("simple past of run"));
        entry.Meanings[1].Definitions.Should().Equal(new DictionaryDefinition("To move swiftly.", "Run, and you might still catch the train!"), new DictionaryDefinition("To move on two feet."));
    }

    [Theory]
    [InlineData(null, WiktionaryDictionaryProvider.DefaultContact)]
    [InlineData(" ", WiktionaryDictionaryProvider.DefaultContact)]
    [InlineData("https://example.com/books", "https://example.com/books")]
    [InlineData(" reader@example.com ", "reader@example.com")]
    [InlineData("call me", WiktionaryDictionaryProvider.DefaultContact)]
    [InlineData("https://example.com/) Other/1.0 (", WiktionaryDictionaryProvider.DefaultContact)]
    [InlineData("https://example.com\r\nX-Other: 1", WiktionaryDictionaryProvider.DefaultContact)]
    public async Task Says_who_to_contact_the_way_Wikimedia_asks_for(string? entered, string sent)
    {
        if (entered != null) _host.Settings[WiktionaryDictionaryProvider.ContactKey] = entered;
        _host.Answer("/definition/run", Run);

        await _provider.LookUpAsync("run", "en", Token);

        _host.UserAgents.Should().Equal($"Vora/1.2 ({sent})");
    }

    [Fact]
    public async Task The_contact_is_filled_in_and_a_wrong_one_is_pointed_out()
    {
        _provider.GetSettingDefinitions().Should().ContainSingle().Which.Should().Match<PluginSettingDefinitionDto>(setting => setting.DefaultValue == WiktionaryDictionaryProvider.DefaultContact && !setting.Required);
        _host.Answer("/definition/book", Run);

        (await _provider.TestConnectionAsync(new Dictionary<string, string> { [WiktionaryDictionaryProvider.ContactKey] = "call me" }, Token)).Success.Should().BeFalse();
        _host.Requests.Should().BeEmpty();
        (await _provider.TestConnectionAsync(new Dictionary<string, string>(), Token)).Success.Should().BeTrue();
        _host.UserAgents.Should().Equal($"Vora/1.2 ({WiktionaryDictionaryProvider.DefaultContact})");
    }

    [Fact]
    public async Task A_word_at_the_start_of_a_sentence_is_tried_in_lower_case()
    {
        _host.Answer("/definition/run", Run);

        var entry = (await _provider.LookUpAsync("Run", "en", Token)).Value!;

        entry.Word.Should().Be("run");
        Asked.Should().Equal("Run", "run");
    }

    [Fact]
    public async Task An_owners_mark_is_left_off_when_the_word_is_not_known_with_it()
    {
        _host.Answer("/definition/run", Run).Answer("/definition/run%27s", "{}", HttpStatusCode.NotFound);

        (await _provider.LookUpAsync("run's", "en", Token)).Value!.Word.Should().Be("run");
    }

    [Fact]
    public async Task The_books_language_wins_and_others_are_the_last_resort()
    {
        _host.Answer("/definition/ran", Ran);

        (await _provider.LookUpAsync("ran", "nl", Token)).Value!.Meanings.Should().ContainSingle().Which.Language.Should().Be("Dutch");
        (await _provider.LookUpAsync("ran", "fr", Token)).Value!.Meanings.Select(meaning => meaning.Language).Should().Equal("English", "English", "Dutch");
    }

    [Fact]
    public async Task A_word_nobody_knows_is_not_found()
    {
        (await _provider.LookUpAsync("zzqx", "en", Token)).Status.Should().Be(CatalogStatus.NotFound);
        Asked.Should().Equal("zzqx");
    }

    [Fact]
    public async Task An_outage_is_not_a_missing_word()
    {
        _host.Answer("/definition/", "{}", HttpStatusCode.BadGateway);

        (await _provider.LookUpAsync("whale", "en", Token)).Status.Should().Be(CatalogStatus.Unavailable);
    }

    [Fact]
    public async Task A_form_whose_root_cannot_be_fetched_is_answered_but_not_as_whole()
    {
        _host.Answer("/definition/ran", Ran).Answer("/definition/run", "{}", HttpStatusCode.BadGateway);

        var entry = (await _provider.LookUpAsync("ran", "en", Token)).Value!;

        entry.IsWhole.Should().BeFalse();
        entry.Meanings.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_word_can_hold_any_sign()
    {
        await _provider.LookUpAsync("a/b?c#d", "en", Token);

        _host.Requests[0].AbsoluteUri.Should().Be("https://en.wiktionary.org/api/rest_v1/page/definition/a%2Fb%3Fc%23d");
    }
}
