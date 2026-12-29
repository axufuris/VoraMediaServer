using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Vora.Application.Analysis;
using Vora.Application.Collections;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Application.Metadata.Local;
using Vora.Application.Posters;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using ArtworkKind = Vora.Domain.Enums.ArtworkKind;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresFixMatchTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private const string OldShowId = "111";
    private const string NewShowId = "222";
    private static readonly DateTime Refreshed = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly MediaAccessFilter Kids = new() { AllowedTvRatings = ["TV-Y", "TV-G", "TV-PG"] };

    [Fact]
    public async Task A_fix_match_to_another_show_forgets_the_old_one_and_keeps_its_rating_in_one_context()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seeded = await SeedAsync(cancellationToken);
        var newShow = new MetadataResult
        {
            Title = "Dark",
            TvdbId = NewShowId,
            Overview = "A missing child sets four families on a hunt.",
            Cast = [new CastMemberResult { TvdbId = 7_200_001, Name = "Louis Hofmann", CharacterName = "Jonas" }],
            Seasons = [new SeasonResult { Id = 6001, SeasonNumber = 1, Name = "Season 1" }]
        };

        await using (var db = database.NewContext())
        {
            var applied = await Manager(db, newShow).ApplyMatchAsync(seeded.Show.Id, ExternalIdSet.From(null, null, NewShowId), cancellationToken);
            applied.Outcome.Should().Be(MatchOutcome.Forgotten);
        }

        await using var after = database.NewContext();
        var show = await after.Set<TvShow>().AsNoTracking().SingleAsync(s => s.Id == seeded.Show.Id, cancellationToken);
        var season = await after.Set<Season>().AsNoTracking().SingleAsync(s => s.Id == seeded.Season.Id, cancellationToken);
        var episode = await after.Set<Episode>().AsNoTracking().SingleAsync(e => e.Id == seeded.Episode.Id, cancellationToken);
        show.Title.Should().Be("Dark");
        show.TvdbId.Should().Be(NewShowId);
        show.LockedFields.Should().Contain(MediaMatchManager.MatchLock);
        show.ContentRating.Should().Be("TV-MA");
        season.TvdbId.Should().Be("6001");
        episode.TvdbId.Should().BeNull();
        episode.ContentRating.Should().BeNull();
        episode.Overview.Should().BeNull();
        episode.OnlineMarkersCheckedAt.Should().BeNull();
        episode.MarkersAnalyzedAt.Should().BeNull();
        episode.LastMetadataRefresh.Should().BeNull();
        var ours = seeded.Ids;
        (await after.Set<MediaArtwork>().Where(a => ours.Contains(a.MediaItemId)).Select(a => a.Url).ToListAsync(cancellationToken))
            .Should().Equal("/api/artwork/custom/upload-1.jpg");
        (await after.MediaCastMembers.CountAsync(c => c.MediaItemId == episode.Id, cancellationToken)).Should().Be(0);
        (await after.Set<MediaVideo>().CountAsync(v => v.MediaItemId == episode.Id, cancellationToken)).Should().Be(0);
        (await after.Set<MediaItemMarker>().CountAsync(m => m.MediaItemId == episode.Id, cancellationToken)).Should().Be(0);
        (await after.MediaItems.CountAsync(m => m.Id == episode.Id && m.Genres.Any(), cancellationToken)).Should().Be(0);
        (await after.MediaCastMembers.Where(c => c.MediaItemId == show.Id).Select(c => c.Actor.Name).ToListAsync(cancellationToken)).Should().Equal("Louis Hofmann");
        (await after.MediaItems.Where(m => ours.Contains(m.Id)).Where(MediaAccessRules.Visible(Kids)).CountAsync(cancellationToken)).Should().Be(0);
    }

    [Fact]
    public async Task A_fix_match_whose_save_fails_keeps_the_old_match_and_leaves_every_title_for_the_next_refresh_to_fill()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seeded = await SeedAsync(cancellationToken);
        var refused = new MetadataResult
        {
            Title = "Dark",
            TvdbId = NewShowId,
            Status = new string('x', 40),
            Seasons = [new SeasonResult { Id = 6001, SeasonNumber = 1, Name = "Season 1" }]
        };

        await using (var db = database.NewContext())
        {
            var apply = () => Manager(db, refused).ApplyMatchAsync(seeded.Show.Id, ExternalIdSet.From(null, null, NewShowId), cancellationToken);
            await apply.Should().ThrowAsync<DbUpdateException>();
        }

        await using var after = database.NewContext();
        var show = await after.Set<TvShow>().AsNoTracking().SingleAsync(s => s.Id == seeded.Show.Id, cancellationToken);
        var season = await after.Set<Season>().AsNoTracking().SingleAsync(s => s.Id == seeded.Season.Id, cancellationToken);
        var episode = await after.Set<Episode>().AsNoTracking().SingleAsync(e => e.Id == seeded.Episode.Id, cancellationToken);
        show.Title.Should().Be("Dark Matter");
        show.TvdbId.Should().Be(OldShowId);
        show.LockedFields.Should().NotContain(MediaMatchManager.MatchLock);
        show.ContentRating.Should().Be("TV-MA");
        season.TvdbId.Should().Be("5001");
        episode.TvdbId.Should().Be("9001");
        episode.ContentRating.Should().Be("TV-MA");
        episode.Title.Should().Be("The Old Show's Episode");
        episode.OnlineMarkersCheckedAt.Should().BeNull();
        episode.MarkersAnalyzedAt.Should().BeNull();
        var ours = seeded.Ids;
        (await after.MediaItems.Where(m => ours.Contains(m.Id) && m.LastMetadataRefresh == null).Select(m => m.Id).ToListAsync(cancellationToken))
            .Should().BeEquivalentTo(ours);
        (await new MediaRepository(NullLogger<MediaRepository>.Instance, after).GetMediaIdsMissingMetadataAsync(seeded.Library.Id))
            .Should().BeEquivalentTo(ours);
        (await after.Set<MediaArtwork>().Where(a => ours.Contains(a.MediaItemId)).Select(a => a.Url).ToListAsync(cancellationToken))
            .Should().Equal("/api/artwork/custom/upload-1.jpg");
        (await after.MediaItems.Where(m => ours.Contains(m.Id)).Where(MediaAccessRules.Visible(Kids)).CountAsync(cancellationToken)).Should().Be(0);
    }

    private async Task<Seeded> SeedAsync(CancellationToken cancellationToken)
    {
        var library = new MediaLibrary { Name = "Shows", Type = LibraryType.TvShow, FolderPaths = ["/tv"], MetadataProviderId = "tvdb_metadata", ArtworkProviderId = "tvdb_artwork" };
        var actor = new Actor { Name = "Old Show Guest" };
        var genre = new Genre { Name = "Old Show Sci-Fi" };
        var show = new TvShow { Title = "Dark Matter", LibraryId = library.Id, TvdbId = OldShowId, ContentRating = "TV-MA", LastMetadataRefresh = Refreshed };
        var season = new Season { Title = "Season 1", SeasonNumber = 1, TvShowId = show.Id, LibraryId = library.Id, TvdbId = "5001", PosterUrl = "https://artworks.thetvdb.com/old-season.jpg", LastMetadataRefresh = Refreshed };
        var episode = new Episode
        {
            Title = "The Old Show's Episode", EpisodeNumber = 1, SeasonId = season.Id, LibraryId = library.Id, TvdbId = "9001", ContentRating = "TV-MA",
            Overview = "What the old show said.", LastMetadataRefresh = Refreshed, OnlineMarkersCheckedAt = Refreshed, MarkersAnalyzedAt = Refreshed
        };
        episode.Genres.Add(genre);
        var part = new MediaPart { FilePath = "/tv/Dark/Season 01/Dark - S01E01 - Secrets.mkv", MediaItemId = episode.Id };
        await using var seed = database.NewContext();
        seed.AddRange(library, actor, genre, show, season, episode, part);
        seed.Add(new MediaCastMember { ActorId = actor.Id, MediaItemId = episode.Id, CharacterName = "Guest" });
        seed.Add(new MediaVideo { MediaItemId = episode.Id, VideoKey = $"trailer-{episode.Id:N}", Name = "Trailer", Site = "YouTube", Type = "Trailer" });
        seed.Add(new MediaItemMarker { MediaItemId = episode.Id, Type = MarkerType.Intro, End = TimeSpan.FromSeconds(60), Origin = MarkerOrigin.Online });
        seed.Add(new MediaArtwork { MediaItemId = show.Id, Url = "https://artworks.thetvdb.com/old-backdrop.jpg", Kind = ArtworkKind.Backdrop, ProviderId = "tvdb_artwork" });
        seed.Add(new MediaArtwork { MediaItemId = season.Id, Url = "https://artworks.thetvdb.com/old-season.jpg", Kind = ArtworkKind.Poster, ProviderId = "tvdb_artwork" });
        seed.Add(new MediaArtwork { MediaItemId = episode.Id, Url = "https://artworks.thetvdb.com/old-still.jpg", Kind = ArtworkKind.Backdrop, ProviderId = "tvdb_artwork" });
        seed.Add(new MediaArtwork { MediaItemId = show.Id, Url = "/api/artwork/custom/upload-1.jpg", Kind = ArtworkKind.Poster, ProviderId = "upload", IsUserUploaded = true });
        await seed.SaveChangesAsync(cancellationToken);
        return new Seeded(library, show, season, episode);
    }

    private static MetadataManager Manager(VoraDbContext db, MetadataResult newShow)
    {
        var repository = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        var artwork = new MediaArtworkRepository(db);
        var actors = new ActorRepository(db);
        var fetch = new MetadataFetchService([new FakeTvdb(newShow)], [], [], Substitute.For<ILocalMediaReader>(), Substitute.For<IVideoFrameArtworkService>(), Substitute.For<ISystemSettingsRepository>());
        var mapping = new MetadataMappingService(
            repository, artwork, actors, Substitute.For<ICollectionRepository>(), new ReferenceRepository(db), new ReferenceWriteGate(),
            Substitute.For<IPluginSettingsProvider>(), fetch);
        return new MetadataManager(
            repository, actors, Substitute.For<IServiceScopeFactory>(), Substitute.For<IClientNotifier>(), fetch, mapping,
            Substitute.For<ISystemSettingsRepository>(), [], new NullTaskProgressReporter(), Substitute.For<ILocalMetadataChangeFinder>(),
            Substitute.For<ISeasonRatingsRefresher>(), Substitute.For<IOverlaySweepService>(), artwork, NullLogger<MetadataManager>.Instance);
    }

    private sealed record Seeded(MediaLibrary Library, TvShow Show, Season Season, Episode Episode)
    {
        public List<Guid> Ids => [Show.Id, Season.Id, Episode.Id];
    }

    private sealed class FakeTvdb(MetadataResult newShow) : IMetadataProvider
    {
        public string Id => "tvdb_metadata";
        public string Name => "TVDB";
        public string Version => "1.0.0";
        public string Description => "Answers for the new show";
        public bool IsSystemPlugin => true;
        public string Type => "Metadata";
        public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => [];

        public Task<MetadataResult?> FetchTvShowMetadataByIdAsync(string id, string source, CancellationToken cancellationToken = default) =>
            Task.FromResult(id == NewShowId ? newShow : null);
        public Task<MetadataResult?> FetchTvShowMetadataAsync(string query, int? year = null, CancellationToken cancellationToken = default) => Task.FromResult<MetadataResult?>(null);
        public Task<MetadataResult?> FetchEpisodeMetadataAsync(string showTmdbId, int seasonNumber, int episodeNumber, CancellationToken cancellationToken = default) => Task.FromResult<MetadataResult?>(null);
        public Task<MetadataResult?> FetchMovieMetadataAsync(string query, int? year = null, CancellationToken cancellationToken = default) => Task.FromResult<MetadataResult?>(null);
        public Task<MetadataResult?> FetchMovieMetadataByIdAsync(string id, string source, CancellationToken cancellationToken = default) => Task.FromResult<MetadataResult?>(null);
        public Task<ActorMetadataResult?> FetchActorMetadataAsync(int personId, CancellationToken cancellationToken = default) => Task.FromResult<ActorMetadataResult?>(null);
    }
}
