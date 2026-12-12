using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Media;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Media;

public class ArtistMusicBrainzIdsTests
{
    private const string GrungeNirvana = "5b11f4ce-a62d-471e-81fc-a69a8278c7da";
    private const string SixtiesNirvana = "9282c8b4-ca0b-4c6b-b7e3-4f7762dfc4d6";

    private readonly IMusicBrainzArtistSearch _search = Substitute.For<IMusicBrainzArtistSearch>();
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());

    private ArtistMusicBrainzIds Ids() => new(new[] { _search }, _cache, NullLogger<ArtistMusicBrainzIds>.Instance);

    private void Answers(string name, params MusicBrainzArtistCandidate[] candidates) =>
        _search.SearchArtistsAsync(name, Arg.Any<CancellationToken>())
            .Returns(new MusicBrainzArtistSearchResult { Answered = true, Candidates = candidates });

    [Fact]
    public void A_high_scoring_exact_name_is_picked_over_a_lower_scoring_namesake()
    {
        ArtistMusicBrainzIds.Pick("Nirvana", new[]
        {
            new MusicBrainzArtistCandidate(GrungeNirvana, "Nirvana", 100),
            new MusicBrainzArtistCandidate(SixtiesNirvana, "Nirvana", 75),
        }).Should().Be(GrungeNirvana);
    }

    [Fact]
    public void Two_equally_likely_namesakes_are_no_match()
    {
        ArtistMusicBrainzIds.Pick("Nirvana", new[]
        {
            new MusicBrainzArtistCandidate(GrungeNirvana, "Nirvana", 100),
            new MusicBrainzArtistCandidate(SixtiesNirvana, "Nirvana", 100),
        }).Should().BeNull();
    }

    [Theory]
    [InlineData("Approaching Nirvana", 100)]
    [InlineData("Nirvana", 89)]
    public void A_different_name_or_a_weak_score_is_no_match(string candidateName, int score)
    {
        ArtistMusicBrainzIds.Pick("Nirvana", new[] { new MusicBrainzArtistCandidate(GrungeNirvana, candidateName, score) }).Should().BeNull();
    }

    [Fact]
    public void Names_match_through_case_and_typography()
    {
        ArtistMusicBrainzIds.Pick("guns n’ roses", new[] { new MusicBrainzArtistCandidate(GrungeNirvana.ToUpperInvariant(), "Guns N' Roses", 100) })
            .Should().Be(GrungeNirvana);
    }

    [Fact]
    public async Task A_known_id_is_used_without_a_search()
    {
        var result = await Ids().ResolveAsync("Nirvana", GrungeNirvana, TestContext.Current.CancellationToken);

        result.Should().Be(ArtistIdResolution.Of(GrungeNirvana));
        await _search.DidNotReceiveWithAnyArgs().SearchArtistsAsync(default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_miss_is_remembered_so_musicbrainz_is_asked_once()
    {
        Answers("Some Local Band");
        var ids = Ids();

        (await ids.ResolveAsync("Some Local Band", null, TestContext.Current.CancellationToken)).Outcome.Should().Be(ArtistIdLookup.NoMatch);
        (await ids.ResolveAsync("some local band", null, TestContext.Current.CancellationToken)).Outcome.Should().Be(ArtistIdLookup.NoMatch);

        await _search.Received(1).SearchArtistsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task No_answer_is_unavailable_and_is_not_remembered_as_a_miss()
    {
        _search.SearchArtistsAsync("Nirvana", Arg.Any<CancellationToken>()).Returns(MusicBrainzArtistSearchResult.NoAnswer);
        var ids = Ids();

        (await ids.ResolveAsync("Nirvana", null, TestContext.Current.CancellationToken)).Outcome.Should().Be(ArtistIdLookup.Unavailable);

        Answers("Nirvana", new MusicBrainzArtistCandidate(GrungeNirvana, "Nirvana", 100));
        (await ids.ResolveAsync("Nirvana", null, TestContext.Current.CancellationToken)).Should().Be(ArtistIdResolution.Of(GrungeNirvana));
    }

    [Fact]
    public async Task Without_a_search_provider_the_lookup_is_unavailable()
    {
        var ids = new ArtistMusicBrainzIds(Array.Empty<IMusicBrainzArtistSearch>(), _cache, NullLogger<ArtistMusicBrainzIds>.Instance);

        (await ids.ResolveAsync("Nirvana", null, TestContext.Current.CancellationToken)).Outcome.Should().Be(ArtistIdLookup.Unavailable);
    }
}
