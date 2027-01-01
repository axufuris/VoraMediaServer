using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Vora.Application.Dictionary;
using Vora.Application.Settings;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Dictionary;

public sealed class DictionaryManagerTests
{
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static IDictionaryProvider Provider(string id, CatalogAnswer<DictionaryEntry> answer)
    {
        var provider = Substitute.For<IDictionaryProvider>();
        provider.Id.Returns(id);
        provider.Name.Returns(id);
        provider.Credit.Returns(new CatalogCredit($"From {id}", "https://example.com"));
        provider.IsConfiguredAsync(Arg.Any<CancellationToken>()).Returns(true);
        provider.LookUpAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(answer);
        return provider;
    }

    private static CatalogAnswer<DictionaryEntry> Whale =>
        CatalogAnswer<DictionaryEntry>.Found(new DictionaryEntry("whale", [new DictionaryMeaning("whale", "English", "Noun", [new DictionaryDefinition("A large cetacean.")])]));

    private DictionaryManager Manager(params IDictionaryProvider[] providers) => new(providers, _settings, new DictionaryCache(), NullLogger<DictionaryManager>.Instance);

    [Fact]
    public async Task The_next_dictionary_is_asked_when_one_lacks_the_word_or_is_away()
    {
        var broken = Provider("broken", Whale);
        broken.LookUpAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException());

        var result = await Manager(Provider("small", CatalogAnswer<DictionaryEntry>.NotFound()), broken, Provider("big", Whale)).LookUpAsync("“whale,”", "en-GB", Token);

        result.Outcome.Should().Be(DictionaryOutcome.Found);
        result.Entry!.CreditText.Should().Be("From big");
        result.Entry.Meanings.Single().Definitions.Single().Text.Should().Be("A large cetacean.");
    }

    [Fact]
    public async Task An_answer_is_kept_but_an_outage_is_not()
    {
        var provider = Provider("one", CatalogAnswer<DictionaryEntry>.Unavailable(CatalogProblem.Unreachable));
        var manager = Manager(provider);
        (await manager.LookUpAsync("whale", "en", Token)).Outcome.Should().Be(DictionaryOutcome.Unavailable);

        provider.LookUpAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(CatalogAnswer<DictionaryEntry>.NotFound());
        (await manager.LookUpAsync("whale", "en", Token)).Outcome.Should().Be(DictionaryOutcome.NotFound);
        (await manager.LookUpAsync("whale", "en", Token)).Outcome.Should().Be(DictionaryOutcome.NotFound);

        await provider.Received(2).LookUpAsync("whale", "en", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_dictionary_that_is_switched_off_is_never_asked()
    {
        var provider = Provider("one", Whale);
        _settings.GetPluginSettingAsync("one", "is_enabled").Returns("false");
        var manager = Manager(provider);

        (await manager.IsAvailableAsync(Token)).Should().BeFalse();
        (await manager.LookUpAsync("whale", "en", Token)).Outcome.Should().Be(DictionaryOutcome.Unavailable);
        await provider.DidNotReceiveWithAnyArgs().LookUpAsync(default!, default!, Token);
    }

    [Fact]
    public void The_cache_forgets_the_oldest_word_first()
    {
        var cache = new DictionaryCache();
        for (var i = 0; i <= DictionaryCache.MostEntries; i++) cache.Keep("one", $"w{i}", "en", null);

        cache.TryGet("one", "w0", "en", out _).Should().BeFalse();
        cache.TryGet("one", "w1", "en", out _).Should().BeTrue();
    }

    [Theory]
    [InlineData("whale", "whale")]
    [InlineData(" “Whale,” ", "Whale")]
    [InlineData("rabbit’s", "rabbit's")]
    [InlineData("‘dogs’", "dogs")]
    [InlineData("won\u00ADder\u00ADland", "wonderland")]
    [InlineData("by\n and  by", "by and by")]
    [InlineData("café…", "café")]
    [InlineData("--", null)]
    [InlineData("", null)]
    [InlineData("one two three four five", null)]
    public void A_selection_is_cleaned(string text, string? word) => DictionaryWords.Clean(text).Should().Be(word);

    [Theory]
    [InlineData(null, "en")]
    [InlineData("en-GB", "en")]
    [InlineData("FR", "fr")]
    [InlineData("ger", "de")]
    [InlineData("cy", "cy")]
    public void The_language_becomes_two_letters(string? language, string code) => DictionaryWords.LanguageCode(language).Should().Be(code);
}
