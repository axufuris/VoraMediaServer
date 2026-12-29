using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Actors;
using Vora.Application.Analysis;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Domain.Entities.Actors;
using Vora.Plugins.Dtos;

namespace Vora.Application.Tests.Metadata;

public class MetadataManagerTests
{
    // NOTE: most Trigger*MediaItem* paths read item-type via anonymous-type
    // projections (`GetProjectedAsync(id, m => new { m.Id, Type = m.GetType().Name })`),
    // which NSubstitute can't stub across assemblies. Tests focus on the actor-refresh
    // path which goes through normal interfaces, and on the library-level routing.

    private readonly IMediaRepository _media;
    private readonly IActorRepository _actors;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IClientNotifier _notifier;
    private readonly IMetadataFetchService _fetch;
    private readonly IMetadataMappingService _mapping;
    private readonly Vora.Application.Metadata.Local.ILocalMetadataChangeFinder _localChanges = Substitute.For<Vora.Application.Metadata.Local.ILocalMetadataChangeFinder>();
    private readonly ISeasonRatingsRefresher _seasonRatings = Substitute.For<ISeasonRatingsRefresher>();
    private readonly Vora.Application.Posters.IOverlaySweepService _overlaySweep = Substitute.For<Vora.Application.Posters.IOverlaySweepService>();
    private readonly Vora.Application.Artwork.IMediaArtworkRepository _artwork = Substitute.For<Vora.Application.Artwork.IMediaArtworkRepository>();
    private readonly MetadataManager _manager;

    public MetadataManagerTests()
    {
        _media = Substitute.For<IMediaRepository>();
        _actors = Substitute.For<IActorRepository>();
        _scopeFactory = Substitute.For<IServiceScopeFactory>();
        _notifier = Substitute.For<IClientNotifier>();
        _fetch = Substitute.For<IMetadataFetchService>();
        _mapping = Substitute.For<IMetadataMappingService>();

        _media.GetDisplayTitlesByIdsAsync(Arg.Any<IReadOnlyCollection<Guid>>())
            .Returns(new Dictionary<Guid, string>());

        var settingsRepo = Substitute.For<Vora.Application.Settings.ISystemSettingsRepository>();
        settingsRepo.GetSettingsAsync().Returns(new Vora.Domain.Entities.Settings.ServerSetting());

        _manager = new MetadataManager(
            _media, _actors, _scopeFactory, _notifier, _fetch, _mapping,
            settingsRepo, Array.Empty<Vora.Plugins.Interfaces.IMetadataProvider>(),
            new Vora.Plugins.Interfaces.NullTaskProgressReporter(),
            _localChanges,
            _seasonRatings,
            _overlaySweep,
            _artwork,
            Substitute.For<Vora.Application.Metadata.Local.ILocalMediaReader>(),
            NullLogger<MetadataManager>.Instance);
    }

    private static Actor MakeActor(Guid id, int tmdbId = 1, bool isCustom = false, string name = "Anonymous") => new()
    {
        Id = id,
        Name = name,
        TmdbId = tmdbId,
        IsCustom = isCustom
    };

    [Fact]
    public async Task TriggerActorMetadataRefreshAsync_skips_custom_actors()
    {
        var customId = Guid.NewGuid();
        _actors.GetActorIdsMissingMetadataAsync(Arg.Any<int>()).Returns(new[] { customId });
        _actors.GetActorByIdAsync(customId).Returns(MakeActor(customId, isCustom: true));

        await _manager.TriggerActorMetadataRefreshAsync(TestContext.Current.CancellationToken);

        await _fetch.DidNotReceiveWithAnyArgs().GetActorMetadataAsync(default, default);
        await _actors.DidNotReceiveWithAnyArgs().UpdateActorAsync(Arg.Any<Actor>());
    }

    [Fact]
    public async Task TriggerActorMetadataRefreshAsync_skips_when_actor_missing()
    {
        var id = Guid.NewGuid();
        _actors.GetActorIdsMissingMetadataAsync(Arg.Any<int>()).Returns(new[] { id });
        _actors.GetActorByIdAsync(id).Returns((Actor?)null);

        await _manager.TriggerActorMetadataRefreshAsync(TestContext.Current.CancellationToken);

        await _fetch.DidNotReceiveWithAnyArgs().GetActorMetadataAsync(default, default);
    }

    [Fact]
    public async Task TriggerActorMetadataRefreshAsync_skips_when_provider_returns_null()
    {
        var id = Guid.NewGuid();
        _actors.GetActorIdsMissingMetadataAsync(Arg.Any<int>()).Returns(new[] { id });
        _actors.GetActorByIdAsync(id).Returns(MakeActor(id));
        _fetch.GetActorMetadataAsync(Arg.Any<int>(), Arg.Any<int>()).Returns((ActorMetadataResult?)null);

        await _manager.TriggerActorMetadataRefreshAsync(TestContext.Current.CancellationToken);

        await _actors.DidNotReceiveWithAnyArgs().UpdateActorAsync(Arg.Any<Actor>());
    }

    [Fact]
    public async Task TriggerActorMetadataRefreshAsync_applies_metadata_when_present()
    {
        var id = Guid.NewGuid();
        var actor = MakeActor(id, tmdbId: 42);
        _actors.GetActorIdsMissingMetadataAsync(Arg.Any<int>()).Returns(new[] { id });
        _actors.GetActorByIdAsync(id).Returns(actor);
        _fetch.GetActorMetadataAsync(42, Arg.Any<int>()).Returns(new ActorMetadataResult
        {
            Biography = "bio",
            Birthday = new DateOnly(1970, 1, 1),
            Deathday = null,
            PlaceOfBirth = "Earth",
            ImdbId = "nm0000001",
            HomePage = "https://example.com"
        });

        await _manager.TriggerActorMetadataRefreshAsync(TestContext.Current.CancellationToken);

        actor.Biography.Should().Be("bio");
        actor.Birthday.Should().Be(new DateOnly(1970, 1, 1));
        actor.PlaceOfBirth.Should().Be("Earth");
        actor.ImdbId.Should().Be("nm0000001");
        actor.HomePage.Should().Be("https://example.com");
        await _actors.Received(1).UpdateActorAsync(actor);
    }

    [Fact]
    public async Task TriggerActorMetadataRefreshAsync_continues_on_per_actor_exception()
    {
        var goodId = Guid.NewGuid();
        var badId = Guid.NewGuid();

        _actors.GetActorIdsMissingMetadataAsync(Arg.Any<int>()).Returns(new[] { badId, goodId });
        _actors.GetActorByIdAsync(badId).Returns<Actor?>(_ => throw new InvalidOperationException("transient"));
        _actors.GetActorByIdAsync(goodId).Returns(MakeActor(goodId, tmdbId: 7));
        _fetch.GetActorMetadataAsync(7, Arg.Any<int>()).Returns(new ActorMetadataResult { Biography = "ok" });

        await _manager.TriggerActorMetadataRefreshAsync(TestContext.Current.CancellationToken);

        // The good actor should still get processed despite the bad one throwing.
        await _actors.Received(1).UpdateActorAsync(Arg.Is<Actor>(a => a.Id == goodId));
    }

    [Fact]
    public async Task TriggerLibraryArtworkRefreshAsync_notifies_library_updated_at_end_even_when_no_items()
    {
        var libId = Guid.NewGuid();
        _media.GetAllProjectedAsync(Arg.Any<System.Linq.Expressions.Expression<Func<Vora.Domain.Entities.Media.MediaItem, Guid>>>(),
            libraryId: libId)
            .Returns(Array.Empty<Guid>());

        await _manager.TriggerLibraryArtworkRefreshAsync(libId, cancellationToken: TestContext.Current.CancellationToken);

        await _notifier.Received().NotifyLibraryUpdatedAsync(libId);
    }

    [Fact]
    public async Task RefreshMetadataAsync_reenriches_enriched_show_when_a_season_lacks_a_poster()
    {
        var showId = Guid.NewGuid();
        var show = new Vora.Domain.Entities.Media.TvShow
        {
            Id = showId,
            Title = "Marvel's Agent Carter",
            PosterUrl = "poster.jpg",
            LastMetadataRefresh = new DateTime(2026, 1, 1),
            Seasons =
            {
                new Vora.Domain.Entities.Media.Season { Title = "Season 1", SeasonNumber = 1, PosterUrl = "s1.jpg" },
                new Vora.Domain.Entities.Media.Season { Title = "Season 2", SeasonNumber = 2, PosterUrl = null }
            }
        };
        _media.GetForMetadataSyncAsync(showId).Returns(show);
        _fetch.GetTextMetadataAsync(show).Returns(((MetadataResult?)null, string.Empty, string.Empty));

        await _manager.RefreshMetadataAsync(showId);

        await _fetch.Received(1).GetTextMetadataAsync(show);
    }

    [Fact]
    public async Task RefreshMetadataAsync_skips_enriched_show_when_every_season_has_a_poster()
    {
        var showId = Guid.NewGuid();
        var show = new Vora.Domain.Entities.Media.TvShow
        {
            Id = showId,
            Title = "Marvel's Agents of S.H.I.E.L.D.",
            PosterUrl = "poster.jpg",
            LastMetadataRefresh = new DateTime(2026, 1, 1),
            Seasons =
            {
                new Vora.Domain.Entities.Media.Season { Title = "Season 1", SeasonNumber = 1, PosterUrl = "s1.jpg" },
                new Vora.Domain.Entities.Media.Season { Title = "Season 2", SeasonNumber = 2, PosterUrl = "s2.jpg" }
            }
        };
        _media.GetForMetadataSyncAsync(showId).Returns(show);

        await _manager.RefreshMetadataAsync(showId);

        await _fetch.DidNotReceiveWithAnyArgs().GetTextMetadataAsync(default!);
    }

    [Fact]
    public async Task RefreshMetadataAsync_ignores_missing_seasons_without_posters()
    {
        var showId = Guid.NewGuid();
        var show = new Vora.Domain.Entities.Media.TvShow
        {
            Id = showId,
            Title = "Show With A Trashed Season",
            PosterUrl = "poster.jpg",
            LastMetadataRefresh = new DateTime(2026, 1, 1),
            Seasons =
            {
                new Vora.Domain.Entities.Media.Season { Title = "Season 1", SeasonNumber = 1, PosterUrl = "s1.jpg" },
                new Vora.Domain.Entities.Media.Season { Title = "Season 2", SeasonNumber = 2, PosterUrl = null, MissingSince = new DateTime(2026, 1, 2) }
            }
        };
        _media.GetForMetadataSyncAsync(showId).Returns(show);

        await _manager.RefreshMetadataAsync(showId);

        await _fetch.DidNotReceiveWithAnyArgs().GetTextMetadataAsync(default!);
    }

    [Fact]
    public async Task TriggerLibraryRatingsRefreshAsync_calls_repository_for_each_id_and_notifies()
    {
        var libId = Guid.NewGuid();
        var idA = Guid.NewGuid();
        var idB = Guid.NewGuid();
        // Non-force ratings refresh targets only items still missing a rating.
        _media.GetMediaIdsMissingRatingsAsync(libId, Arg.Any<IReadOnlyDictionary<string, string>?>(), Arg.Any<IReadOnlySet<string>?>()).Returns(new[] { idA, idB });
        // GetForRatingsRefreshAsync returns null for both → RefreshRatingsAsync no-ops
        _media.GetForRatingsRefreshAsync(Arg.Any<Guid>()).Returns((Vora.Domain.Entities.Media.MediaItem?)null);

        await _manager.TriggerLibraryRatingsRefreshAsync(libId, cancellationToken: TestContext.Current.CancellationToken);

        await _media.Received(1).GetForRatingsRefreshAsync(idA);
        await _media.Received(1).GetForRatingsRefreshAsync(idB);
        await _notifier.Received().NotifyLibraryUpdatedAsync(libId);
    }

    [Fact]
    public async Task A_library_ratings_pass_first_sets_its_seasons_from_their_own_scores()
    {
        var libId = Guid.NewGuid();
        _media.GetMediaIdsMissingRatingsAsync(libId, Arg.Any<IReadOnlyDictionary<string, string>?>(), Arg.Any<IReadOnlySet<string>?>()).Returns(Array.Empty<Guid>());

        await _manager.TriggerLibraryRatingsRefreshAsync(libId, cancellationToken: TestContext.Current.CancellationToken);

        Received.InOrder(() =>
        {
            _seasonRatings.RefreshLibraryAsync(libId);
            _media.GetMediaIdsMissingRatingsAsync(libId, Arg.Any<IReadOnlyDictionary<string, string>?>(), Arg.Any<IReadOnlySet<string>?>());
        });
    }

    [Fact]
    public async Task A_forced_library_refresh_walks_only_items_that_can_be_enriched()
    {
        var libId = Guid.NewGuid();
        _media.GetEnrichableMediaIdsAsync(libId).Returns(Array.Empty<Guid>());

        await _manager.TriggerLibraryArtworkRefreshAsync(libId, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);
        await _manager.TriggerLibraryRatingsRefreshAsync(libId, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);
        await _manager.TriggerLibraryMetadataRefreshAsync(libId, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);
        await _manager.TriggerLibraryEnrichmentAsync(libId, forceOverride: true, cancellationToken: TestContext.Current.CancellationToken);

        await _media.Received(4).GetEnrichableMediaIdsAsync(libId);
        await _media.DidNotReceive().GetAllProjectedAsync(Arg.Any<System.Linq.Expressions.Expression<Func<Vora.Domain.Entities.Media.MediaItem, Guid>>>(), Arg.Any<Guid?>(), Arg.Any<string?>(), Arg.Any<bool>(), Arg.Any<List<Guid>?>(), Arg.Any<List<string>?>(), Arg.Any<List<string>?>(), Arg.Any<bool>());
    }

    [Fact]
    public async Task A_song_is_never_sent_to_the_metadata_artwork_or_ratings_providers()
    {
        var trackId = Guid.NewGuid();
        var track = new Vora.Domain.Entities.Media.Track { Id = trackId, Title = "Punchdrunk Lovesick Singalong", Library = new Vora.Domain.Entities.Library.MediaLibrary { Name = "Music" } };
        _media.GetForMetadataSyncAsync(trackId).Returns(track);

        await _manager.RefreshMetadataAsync(trackId, forceOverride: true);
        await _manager.TriggerMediaItemArtworkRefreshAsync(trackId, forceOverride: true, TestContext.Current.CancellationToken);

        await _fetch.DidNotReceive().GetTextMetadataAsync(Arg.Any<Vora.Domain.Entities.Media.MediaItem>());
        await _fetch.DidNotReceive().GetArtworkAsync(Arg.Any<Vora.Domain.Entities.Media.MediaItem>());
        await _media.DidNotReceive().UpdateMediaItemAsync(Arg.Any<Vora.Domain.Entities.Media.MediaItem>());
    }

    private (Vora.Domain.Entities.Media.TvShow Show, string OldOverlay) ShowWhoseRefreshReplacesASeasonOverlay()
    {
        var season = new Vora.Domain.Entities.Media.Season { Title = "Season 1", SeasonNumber = 1, OriginalPosterUrl = "https://image.tmdb.org/t/p/original/old.jpg" };
        var oldOverlay = $"{Vora.Application.Posters.OverlayAddress.Prefix}{season.Id}_overlay_1.jpg";
        season.PosterUrl = oldOverlay;
        var show = new Vora.Domain.Entities.Media.TvShow { Id = Guid.NewGuid(), Title = "Dark", Seasons = { season } };
        _media.GetForMetadataSyncAsync(show.Id).Returns(show);
        _fetch.GetTextMetadataAsync(show).Returns((new MetadataResult { Title = "Dark" }, "tmdb_metadata", "TMDB"));
        _mapping.When(m => m.ApplyTextMetadataAsync(show, Arg.Any<MetadataResult>(), Arg.Any<bool>(), Arg.Any<string>(), Arg.Any<string>()))
            .Do(_ =>
            {
                season.OriginalPosterUrl = "https://image.tmdb.org/t/p/original/new.jpg";
                season.PosterUrl = season.OriginalPosterUrl;
            });
        return (show, oldOverlay);
    }

    [Fact]
    public async Task A_refresh_drops_an_overlay_it_replaced_only_once_the_title_is_saved()
    {
        var (show, oldOverlay) = ShowWhoseRefreshReplacesASeasonOverlay();
        var savedFirst = false;
        _media.When(m => m.UpdateMediaItemAsync(show)).Do(_ => savedFirst = true);
        _overlaySweep.When(s => s.SweepPhysicalOverlays(Arg.Any<IEnumerable<string?>>(), Arg.Any<CancellationToken>()))
            .Do(_ => savedFirst.Should().BeTrue());

        await _manager.RefreshMetadataAsync(show.Id, forceOverride: true);

        _overlaySweep.Received(1).SweepPhysicalOverlays(Arg.Is<IEnumerable<string?>>(urls => urls.SequenceEqual(new[] { oldOverlay })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_refresh_whose_save_fails_keeps_the_overlay_it_would_have_replaced()
    {
        var (show, oldOverlay) = ShowWhoseRefreshReplacesASeasonOverlay();
        _media.UpdateMediaItemAsync(show).Returns(Task.FromException(new InvalidOperationException("save failed")));
        _media.GetArtworkAddressesAsync(Arg.Any<IReadOnlyCollection<Guid>>()).Returns([oldOverlay]);

        var refresh = () => _manager.RefreshMetadataAsync(show.Id, forceOverride: true);

        await refresh.Should().ThrowAsync<InvalidOperationException>();
        _overlaySweep.DidNotReceive().SweepPhysicalOverlays(Arg.Any<IEnumerable<string?>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_refresh_that_fails_after_saving_a_new_season_poster_still_drops_the_overlay_it_replaced()
    {
        var (show, oldOverlay) = ShowWhoseRefreshReplacesASeasonOverlay();
        var season = show.Seasons.Single();
        _media.UpdateMediaItemAsync(show).Returns(Task.FromException(new InvalidOperationException("save failed")));
        _media.GetArtworkAddressesAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(show.Id) && ids.Contains(season.Id)))
            .Returns(["https://image.tmdb.org/t/p/original/new.jpg"]);

        var refresh = () => _manager.RefreshMetadataAsync(show.Id, forceOverride: true);

        await refresh.Should().ThrowAsync<InvalidOperationException>();
        _overlaySweep.Received(1).SweepPhysicalOverlays(Arg.Is<IEnumerable<string?>>(urls => urls.SequenceEqual(new[] { oldOverlay })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_refresh_that_cannot_read_back_what_it_saved_leaves_the_overlay_for_the_orphan_sweep()
    {
        var (show, _) = ShowWhoseRefreshReplacesASeasonOverlay();
        _media.UpdateMediaItemAsync(show).Returns(Task.FromException(new InvalidOperationException("save failed")));
        _media.GetArtworkAddressesAsync(Arg.Any<IReadOnlyCollection<Guid>>()).Returns(Task.FromException<string[]>(new InvalidOperationException("database gone")));

        var refresh = () => _manager.RefreshMetadataAsync(show.Id, forceOverride: true);

        (await refresh.Should().ThrowAsync<InvalidOperationException>()).WithMessage("save failed");
        _overlaySweep.DidNotReceive().SweepPhysicalOverlays(Arg.Any<IEnumerable<string?>>(), Arg.Any<CancellationToken>());
    }

    private Vora.Domain.Entities.Media.Season SeasonWhoseRefreshReplaces(Func<Vora.Domain.Entities.Media.Season, string> poster)
    {
        var library = new Vora.Domain.Entities.Library.MediaLibrary { Name = "Shows" };
        var show = new Vora.Domain.Entities.Media.TvShow { Title = "Dark", Library = library };
        var season = new Vora.Domain.Entities.Media.Season { Title = "Season 1", SeasonNumber = 1, TvShow = show, TvShowId = show.Id, Library = library };
        season.PosterUrl = poster(season);
        season.OriginalPosterUrl = season.PosterUrl;
        _media.GetForMetadataSyncAsync(season.Id).Returns(season);
        _mapping.ApplySecondaryDataAsync(season, Arg.Any<(decimal?, string?, decimal?, string?)>(), Arg.Any<List<Vora.Domain.Entities.Media.MediaArtwork>>(), Arg.Any<bool>())
            .Returns(_ =>
            {
                season.PosterUrl = "https://image.tmdb.org/t/p/original/season.jpg";
                season.OriginalPosterUrl = season.PosterUrl;
                return true;
            });
        return season;
    }

    [Fact]
    public async Task A_season_whose_refresh_replaces_its_own_overlay_drops_that_overlay()
    {
        var overlay = "";
        var season = SeasonWhoseRefreshReplaces(own => overlay = $"{Vora.Application.Posters.OverlayAddress.Prefix}{own.Id}_overlay_1.jpg");

        await _manager.RefreshMetadataAsync(season.Id, forceOverride: true);

        _overlaySweep.Received(1).SweepPhysicalOverlays(Arg.Is<IEnumerable<string?>>(urls => urls.SequenceEqual(new[] { overlay })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_season_left_on_its_shows_overlay_never_drops_the_shows_file_when_it_is_saved()
    {
        var season = SeasonWhoseRefreshReplaces(own => $"{Vora.Application.Posters.OverlayAddress.Prefix}{own.TvShowId}_overlay_1.jpg");

        await _manager.RefreshMetadataAsync(season.Id, forceOverride: true);

        season.PosterUrl.Should().Be("https://image.tmdb.org/t/p/original/season.jpg");
        _overlaySweep.DidNotReceive().SweepPhysicalOverlays(Arg.Any<IEnumerable<string?>>(), Arg.Any<CancellationToken>());
    }
}
