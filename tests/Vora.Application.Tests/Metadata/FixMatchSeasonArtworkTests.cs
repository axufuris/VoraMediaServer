using System.Linq.Expressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Actors;
using Vora.Application.Analysis;
using Vora.Application.Artwork;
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
using Vora.Application.Media.Requests;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using ArtworkKind = Vora.Domain.Enums.ArtworkKind;

namespace Vora.Application.Tests.Metadata;

public sealed class FixMatchSeasonArtworkTests
{
    private const string NewShowId = "222";
    private const string OldShowId = "111";
    private static readonly ExternalIdSet TheNewShow = ExternalIdSet.From(null, null, NewShowId);
    private const string OldSeasonOnePoster = "https://artworks.thetvdb.com/banners/seasons/old-1.jpg";
    private const string OldSeasonTwoPoster = "https://artworks.thetvdb.com/banners/seasons/old-2.jpg";
    private const string OldSeasonBackdrop = "https://artworks.thetvdb.com/banners/seasons/old-backdrop.jpg";
    private const string NewSeasonPoster = "https://artworks.thetvdb.com/banners/seasons/new-1.jpg";
    private const string UploadedPoster = "/api/artwork/custom/season-upload.jpg";
    private const string OldShowBackdrop = "https://artworks.thetvdb.com/banners/fanart/old.jpg";
    private const string OldShowLogo = "https://artworks.thetvdb.com/banners/v4/series/old/clearlogo.png";
    private const string OldStill = "https://artworks.thetvdb.com/banners/episodes/old-still.jpg";
    private const string OldShowPoster = "https://artworks.thetvdb.com/banners/posters/old.jpg";
    private const string UploadedShowPoster = "/api/artwork/custom/show-upload.jpg";
    private static readonly DateTime Drawn = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private readonly MediaLibrary _library = new() { Name = "Shows", Type = LibraryType.TvShow, MetadataProviderId = "tvdb_metadata", ArtworkProviderId = "tvdb_artwork" };
    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly IMediaArtworkRepository _artworkRows = Substitute.For<IMediaArtworkRepository>();
    private readonly IOverlaySweepService _sweep = Substitute.For<IOverlaySweepService>();
    private readonly Dictionary<Guid, List<MediaArtwork>> _storedArtwork = [];
    private readonly HashSet<string> _uploaded = new(StringComparer.Ordinal);
    private readonly List<Episode> _episodes = [];
    private readonly ILocalMediaReader _localMedia = Substitute.For<ILocalMediaReader>();
    private readonly FakeTvdb _tvdb = new();
    private readonly SeasonResult _newShowsSeasonOne = new() { Id = 6001, SeasonNumber = 1, Name = "Season 1" };
    private readonly TvdbSeasonArtwork _seasonArtwork = new();
    private readonly TvShow _show;
    private readonly Season _one;
    private readonly Season _two;
    private readonly Episode _pilot;
    private readonly Episode _second;

    public FixMatchSeasonArtworkTests()
    {
        _artworkRows.When(r => r.ReplaceProviderMediaArtworkAsync(Arg.Any<Guid>(), Arg.Any<IEnumerable<MediaArtwork>>()))
            .Do(call => _storedArtwork[call.Arg<Guid>()] = call.Arg<IEnumerable<MediaArtwork>>().ToList());
        _artworkRows.When(r => r.ClearProviderArtworkAsync(Arg.Any<IReadOnlyCollection<Guid>>()))
            .Do(call => { foreach (var id in call.Arg<IReadOnlyCollection<Guid>>()) _storedArtwork.Remove(id); });
        _artworkRows.GetProviderPosterUrlsAsync(Arg.Any<IReadOnlyCollection<Guid>>())
            .Returns(call => call.Arg<IReadOnlyCollection<Guid>>()
                .SelectMany(id => _storedArtwork.GetValueOrDefault(id, []).Where(a => a.Kind == ArtworkKind.Poster).Select(a => (id, a.Url)))
                .ToArray());
        _artworkRows.GetUploadedArtworkUrlsAsync(Arg.Any<IReadOnlyCollection<Guid>>()).Returns(_ => new HashSet<string>(_uploaded, StringComparer.Ordinal));
        _media.GetEpisodeIdsForShowAsync(Arg.Any<Guid>()).Returns(_ => new List<Guid>());
        _media.GetEpisodesForMatchResetAsync(Arg.Any<Guid>()).Returns(_ => _episodes);

        _show = new TvShow
        {
            Title = "Dark Matter", TvdbId = OldShowId, LibraryId = _library.Id, Library = _library, LastMetadataRefresh = Drawn,
            BackgroundUrl = OldShowBackdrop, LogoUrl = OldShowLogo
        };
        Known(_show, nameof(TvShow));
        _storedArtwork[_show.Id] =
        [
            new MediaArtwork { MediaItemId = _show.Id, Kind = ArtworkKind.Backdrop, Url = OldShowBackdrop, ProviderId = "tvdb_artwork" },
            new MediaArtwork { MediaItemId = _show.Id, Kind = ArtworkKind.Logo, Url = OldShowLogo, ProviderId = "tvdb_artwork" }
        ];
        _one = OldShowsSeason(1, "5001", OldSeasonOnePoster);
        _two = OldShowsSeason(2, "5002", OldSeasonTwoPoster);
        _one.BackgroundUrl = OldSeasonBackdrop;
        _two.Title = "Seven Years Later";
        _two.SortTitle = "Seven Years Later";
        _two.Overview = "What the old show said about its second season.";
        _two.ReleaseDate = new DateOnly(2019, 6, 21);
        _two.EpisodeCount = 8;
        _two.VoteAverage = 8.1m;
        _two.ThirdPartyRating1 = 7.4m;
        _two.ThirdPartyRating1Name = "tvdb";
        _two.RatingsCheckedAt = Drawn;
        _pilot = OldShowsEpisode(_one, 1, "/shows/Dark (2017)/Season 1/S01E01.mkv");
        _second = OldShowsEpisode(_one, 2, "/shows/Dark (2017)/Season 1/Dark - S01E02 - Lies.mkv");
        _storedArtwork[_one.Id].Add(new MediaArtwork { MediaItemId = _one.Id, Kind = ArtworkKind.Backdrop, Url = OldSeasonBackdrop, ProviderId = "tvdb_artwork" });
        _seasonArtwork.BySeasonId["5001"] = [Poster(OldSeasonOnePoster), new ArtworkResult { Kind = Vora.Plugins.Dtos.ArtworkKind.Backdrop, Url = OldSeasonBackdrop }];
        _seasonArtwork.BySeasonId["5002"] = [Poster(OldSeasonTwoPoster)];
        _tvdb.Show = new MetadataResult
        {
            Title = "Dark",
            TvdbId = NewShowId,
            Seasons = [_newShowsSeasonOne]
        };
    }

    private static ArtworkResult Poster(string url) => new() { Kind = Vora.Plugins.Dtos.ArtworkKind.Poster, Url = url, VoteAverage = 5 };

    private Season OldShowsSeason(int number, string tvdbId, string poster)
    {
        var season = new Season
        {
            Title = $"Season {number}", SeasonNumber = number, TvShowId = _show.Id, TvShow = _show, LibraryId = _library.Id, Library = _library,
            TvdbId = tvdbId, OriginalPosterUrl = poster, LastOverlayGeneratedAt = Drawn, LastMetadataRefresh = Drawn
        };
        season.PosterUrl = $"{OverlayAddress.Prefix}{season.Id}_overlay_1.jpg";
        _show.Seasons.Add(season);
        _storedArtwork[season.Id] = [new MediaArtwork { MediaItemId = season.Id, Kind = ArtworkKind.Poster, Url = poster, ProviderId = "tvdb_artwork" }];
        Known(season, nameof(Season));
        return season;
    }

    private Episode OldShowsEpisode(Season season, int number, string file)
    {
        var episode = new Episode
        {
            Title = "The Old Show's Episode", SortTitle = "The Old Show's Episode", OriginalTitle = "The Old Show's Episode", EpisodeNumber = number,
            SeasonId = season.Id, Season = season, LibraryId = _library.Id, Library = _library,
            TvdbId = $"900{number}", TmdbId = $"800{number}", ImdbId = $"tt000000{number}", Overview = "What the old show said about this episode.",
            ReleaseDate = new DateOnly(2010, 1, number), ThirdPartyRating1 = 8.2m, ThirdPartyRating1Name = "imdb", RatingsCheckedAt = Drawn,
            OriginalPosterUrl = OldStill, LastOverlayGeneratedAt = Drawn, LastMetadataRefresh = Drawn, ServerAdminRating = 9m
        };
        episode.PosterUrl = $"{OverlayAddress.Prefix}{episode.Id}_overlay_1.jpg";
        episode.MediaParts.Add(new MediaPart { FilePath = file });
        season.Episodes.Add(episode);
        _episodes.Add(episode);
        _storedArtwork[episode.Id] = [new MediaArtwork { MediaItemId = episode.Id, Kind = ArtworkKind.Backdrop, Url = OldStill, ProviderId = "tvdb_artwork" }];
        Known(episode, nameof(Episode));
        return episode;
    }

    private void Known(MediaItem item, string type)
    {
        _media.GetProjectedAsync(item.Id, Arg.Any<Expression<Func<MediaItem, string>>>()).Returns(type);
        _media.GetForMetadataSyncAsync(item.Id).Returns(item);
    }

    private MetadataManager Manager()
    {
        var actors = Substitute.For<IActorRepository>();
        actors.GetActorsByTmdbIdsOrNamesAsync(Arg.Any<IEnumerable<int>>(), Arg.Any<IEnumerable<string>>()).Returns(_ => new List<Actor>());
        var fetch = new MetadataFetchService([_tvdb], [], [_seasonArtwork], Substitute.For<ILocalMediaReader>(), Substitute.For<IVideoFrameArtworkService>(), Substitute.For<ISystemSettingsRepository>());
        var mapping = new MetadataMappingService(
            _media, _artworkRows, actors, Substitute.For<ICollectionRepository>(), Substitute.For<IReferenceRepository>(), new ReferenceWriteGate(),
            Substitute.For<IPluginSettingsProvider>(), fetch);
        return new MetadataManager(
            _media, actors, Substitute.For<IServiceScopeFactory>(), Substitute.For<IClientNotifier>(), fetch, mapping,
            Substitute.For<ISystemSettingsRepository>(), [], new NullTaskProgressReporter(), Substitute.For<ILocalMetadataChangeFinder>(),
            Substitute.For<ISeasonRatingsRefresher>(), _sweep, _artworkRows, NullLogger<MetadataManager>.Instance);
    }

    private async Task FixMatchAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await Manager().ApplyMatchAsync(_show.Id, TheNewShow, cancellationToken: cancellationToken);
        await Manager().RefreshTitleAsync(_show.Id, forceOverride: true, cancellationToken);
    }

    private Task<MatchApplied> ApplyMatchAsync() =>
        Manager().ApplyMatchAsync(_show.Id, TheNewShow, cancellationToken: TestContext.Current.CancellationToken);

    private static Func<MediaItem, bool> KidsProfile() =>
        MediaAccessRules.Visible(new MediaAccessFilter { AllowedTvRatings = ["TV-Y", "TV-G", "TV-PG"] }).Compile();

    private async Task RoutineRefreshesAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await Manager().RefreshTitleAsync(_show.Id, forceOverride: false, cancellationToken);
        await Manager().TriggerMediaItemArtworkRefreshAsync(_show.Id, forceOverride: false, cancellationToken);
    }

    [Fact]
    public async Task Fixing_the_match_to_a_show_without_season_posters_leaves_no_season_on_the_old_shows_poster()
    {
        var overlays = new[] { _one.PosterUrl, _two.PosterUrl, _pilot.PosterUrl, _second.PosterUrl };

        await FixMatchAsync();

        _show.Seasons.Should().OnlyContain(season => season.PosterUrl == null && season.OriginalPosterUrl == null && season.BackgroundUrl == null);
        _one.TvdbId.Should().Be("6001");
        _two.TvdbId.Should().BeNull();
        _storedArtwork.Should().NotContainKeys(_one.Id, _two.Id, _pilot.Id, _second.Id);
        _sweep.Received(1).SweepPhysicalOverlays(Arg.Is<IEnumerable<string?>>(urls => urls.Order().SequenceEqual(overlays.Order())), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_routine_refresh_after_fixing_the_match_never_brings_the_old_shows_season_posters_back()
    {
        await FixMatchAsync();

        await RoutineRefreshesAsync();

        _show.Seasons.Should().OnlyContain(season => season.PosterUrl == null && season.OriginalPosterUrl == null && season.BackgroundUrl == null);
        _seasonArtwork.AskedAbout.Should().NotContain(["5001", "5002"]);
    }

    [Fact]
    public async Task Fixing_the_match_to_a_show_with_a_season_poster_gives_the_season_that_poster()
    {
        _newShowsSeasonOne.PosterUrl = NewSeasonPoster;

        await FixMatchAsync();
        await RoutineRefreshesAsync();

        _one.PosterUrl.Should().Be(NewSeasonPoster);
        _one.OriginalPosterUrl.Should().Be(NewSeasonPoster);
        _one.LastOverlayGeneratedAt.Should().BeNull();
        _two.PosterUrl.Should().BeNull();
    }

    [Fact]
    public async Task A_season_poster_uploaded_by_hand_is_kept_across_a_fix_match()
    {
        var overlay = _one.PosterUrl;
        _one.OriginalPosterUrl = UploadedPoster;
        _uploaded.Add(UploadedPoster);

        await FixMatchAsync();

        _one.PosterUrl.Should().Be(overlay);
        _one.OriginalPosterUrl.Should().Be(UploadedPoster);
        _one.LastOverlayGeneratedAt.Should().Be(Drawn);
        _two.PosterUrl.Should().BeNull();
    }

    [Fact]
    public async Task Fixing_the_match_leaves_no_episode_with_the_old_shows_stills_ids_or_text()
    {
        await FixMatchAsync();

        _episodes.Should().AllSatisfy(episode =>
        {
            episode.TvdbId.Should().BeNull();
            episode.TmdbId.Should().BeNull();
            episode.ImdbId.Should().BeNull();
            episode.PosterUrl.Should().BeNull();
            episode.OriginalPosterUrl.Should().BeNull();
            episode.BackgroundUrl.Should().BeNull();
            episode.LastOverlayGeneratedAt.Should().BeNull();
            episode.Overview.Should().BeNull();
            episode.ReleaseDate.Should().BeNull();
            episode.ThirdPartyRating1.Should().BeNull();
            episode.ThirdPartyRating1Name.Should().BeNull();
            episode.RatingsCheckedAt.Should().BeNull();
        });
        _pilot.Title.Should().Be("Dark - S01E01");
        _pilot.SortTitle.Should().Be("Dark - S01E01");
        _second.Title.Should().Be("Lies");
        _storedArtwork.Should().NotContainKeys(_pilot.Id, _second.Id);
    }

    [Fact]
    public async Task Fixing_the_match_keeps_each_episodes_file_number_and_server_rating()
    {
        await FixMatchAsync();

        _pilot.MediaParts.Should().ContainSingle(part => part.FilePath == "/shows/Dark (2017)/Season 1/S01E01.mkv");
        _pilot.SeasonId.Should().Be(_one.Id);
        _pilot.EpisodeNumber.Should().Be(1);
        _pilot.ServerAdminRating.Should().Be(9m);
        _second.MediaParts.Should().ContainSingle();
    }

    [Fact]
    public async Task Fixing_the_match_leaves_no_season_with_the_old_shows_name_text_or_scores()
    {
        await FixMatchAsync();

        _two.Title.Should().Be("Season 2");
        _two.SortTitle.Should().Be("Season 2");
        _two.OriginalTitle.Should().Be("Season 2");
        _two.Overview.Should().BeNull();
        _two.ReleaseDate.Should().BeNull();
        _two.EpisodeCount.Should().BeNull();
        _two.VoteAverage.Should().BeNull();
        _two.ThirdPartyRating1.Should().BeNull();
        _two.ThirdPartyRating1Name.Should().BeNull();
        _two.RatingsCheckedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_season_name_locked_by_hand_is_kept_when_the_new_show_has_no_such_season()
    {
        _two.LockField(nameof(Season.Title));

        await FixMatchAsync();

        _two.Title.Should().Be("Seven Years Later");
        _two.Overview.Should().BeNull();
    }

    [Fact]
    public async Task A_season_name_locked_by_hand_gives_way_to_the_name_the_new_show_has_for_that_season()
    {
        _one.Title = "The Old Show's First Season";
        _one.LockField(nameof(Season.Title));
        _newShowsSeasonOne.Name = "Secrets";

        await FixMatchAsync();

        _one.Title.Should().Be("Secrets");
        _one.TvdbId.Should().Be("6001");
    }

    [Fact]
    public async Task Fixing_the_match_gives_the_episodes_the_new_shows_rating_so_a_kids_profile_no_longer_sees_them()
    {
        var kids = KidsProfile();
        _show.ContentRating = "TV-PG";
        _one.ContentRating = "TV-PG";
        _pilot.ContentRating = "TV-PG";
        _second.ContentRating = "TV-PG";
        _tvdb.Show = new MetadataResult { Title = "Dark", TvdbId = NewShowId, ContentRating = "TV-MA", Seasons = [_newShowsSeasonOne] };
        _tvdb.Episodes[(1, 1)] = new MetadataResult { Title = "Secrets", TvdbId = "7001" };
        _media.GetEpisodeIdsForShowAsync(_show.Id).Returns(_ => new List<Guid> { _pilot.Id });
        new MediaItem[] { _show, _one, _pilot, _second }.Should().OnlyContain(item => kids(item));

        await FixMatchAsync();

        _show.ContentRating.Should().Be("TV-MA");
        _pilot.Title.Should().Be("Secrets");
        _pilot.ContentRating.Should().Be("TV-MA");
        _second.ContentRating.Should().BeNull();
        _one.ContentRating.Should().BeNull();
        new MediaItem[] { _show, _one, _pilot, _second }.Should().NotContain(item => kids(item));
    }

    [Fact]
    public async Task Fixing_the_match_to_a_show_with_no_rating_keeps_the_old_rating_so_a_kids_profile_still_cannot_see_it()
    {
        var kids = KidsProfile();
        var titles = new MediaItem[] { _show, _one, _two, _pilot, _second };
        foreach (var title in titles) title.ContentRating = "TV-MA";
        _tvdb.Show = new MetadataResult { Title = "Dark", TvdbId = NewShowId, Seasons = [_newShowsSeasonOne] };

        await ApplyMatchAsync();

        _show.ContentRating.Should().Be("TV-MA");
        new MediaItem[] { _one, _two, _pilot, _second }.Should().OnlyContain(item => item.ContentRating == null);
        titles.Should().NotContain(item => kids(item));

        await Manager().RefreshTitleAsync(_show.Id, forceOverride: true, TestContext.Current.CancellationToken);

        _show.ContentRating.Should().Be("TV-MA");
        titles.Should().NotContain(item => kids(item));
    }

    [Fact]
    public async Task An_episodes_own_rating_stays_when_neither_show_has_a_rating_to_hand_it()
    {
        var kids = KidsProfile();
        _pilot.ContentRating = "TV-MA";
        _two.ContentRating = "TV-14";
        _tvdb.Show = new MetadataResult { Title = "Dark", TvdbId = NewShowId, ContentRating = "NR", Seasons = [_newShowsSeasonOne] };

        await ApplyMatchAsync();

        _pilot.ContentRating.Should().Be("TV-MA");
        _two.ContentRating.Should().Be("TV-14");
        new MediaItem[] { _pilot, _two }.Should().NotContain(item => kids(item));
    }

    [Fact]
    public async Task Fixing_the_match_leaves_no_season_or_episode_with_the_old_shows_tagline_status_home_page_keywords_cast_or_trailers()
    {
        foreach (var item in new MediaItem[] { _two, _second })
        {
            item.Tagline = "The old show's tagline.";
            item.Status = "Ended";
            item.HomePage = "https://old-show.example";
            item.Keywords = ["time travel"];
        }

        await FixMatchAsync();

        new MediaItem[] { _two, _second }.Should().AllSatisfy(item =>
        {
            item.Tagline.Should().BeNull();
            item.Status.Should().BeNull();
            item.HomePage.Should().BeNull();
            item.Keywords.Should().BeNull();
        });
        await _media.Received(1).RemoveLookedUpLinksAsync(Arg.Is<IReadOnlyCollection<MediaItem>>(items =>
            items.Select(item => item.Id).Order().SequenceEqual(new[] { _one.Id, _two.Id, _pilot.Id, _second.Id }.Order())));
    }

    [Fact]
    public async Task Forgetting_the_old_match_marks_every_title_the_new_show_did_not_fill_as_never_refreshed_so_the_refresh_picks_it_up()
    {
        _show.FullyRefreshedAt = Drawn;
        _two.FullyRefreshedAt = Drawn;
        _pilot.FullyRefreshedAt = Drawn;

        await ApplyMatchAsync();

        new MediaItem[] { _show, _one }.Should().AllSatisfy(item => item.LastMetadataRefresh.Should().BeAfter(Drawn));
        new MediaItem[] { _two, _pilot, _second }.Should().AllSatisfy(item => item.LastMetadataRefresh.Should().BeNull());
        new MediaItem[] { _show, _one, _two, _pilot, _second }.Should().AllSatisfy(item => item.FullyRefreshedAt.Should().BeNull());
    }

    [Fact]
    public async Task Forgetting_the_old_match_drops_the_shows_poster_text_and_networks_and_sweeps_its_overlay()
    {
        var overlay = $"{OverlayAddress.Prefix}{_show.Id}_overlay_1.jpg";
        _show.PosterUrl = overlay;
        _show.OriginalPosterUrl = OldShowPoster;
        _show.LastOverlayGeneratedAt = Drawn;
        _show.Tagline = "The old show's tagline.";
        _show.HomePage = "https://old-show.example";
        _show.Status = "Ended";
        _show.ContentRating = "TV-PG";
        _show.Networks.Add(new Network { Id = 49, Name = "HBO" });
        _show.UpcomingEpisodesJson = """[{"name":"The Old Show's Finale"}]""";

        await ApplyMatchAsync();

        _show.PosterUrl.Should().BeNull();
        _show.OriginalPosterUrl.Should().BeNull();
        _show.LastOverlayGeneratedAt.Should().BeNull();
        _show.Tagline.Should().BeNull();
        _show.HomePage.Should().BeNull();
        _show.Status.Should().BeNull();
        _show.ContentRating.Should().Be("TV-PG");
        _show.Networks.Should().BeEmpty();
        _show.UpcomingEpisodesJson.Should().Be("[]");
        _sweep.Received(1).SweepPhysicalOverlays(Arg.Is<IEnumerable<string?>>(urls => urls.Contains(overlay)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Forgetting_the_old_match_keeps_the_shows_uploaded_poster_and_locked_text()
    {
        var overlay = $"{OverlayAddress.Prefix}{_show.Id}_overlay_1.jpg";
        _show.PosterUrl = overlay;
        _show.OriginalPosterUrl = UploadedShowPoster;
        _show.LastOverlayGeneratedAt = Drawn;
        _uploaded.Add(UploadedShowPoster);
        _show.Tagline = "Typed in by hand.";
        _show.LockField(nameof(TvShow.Tagline));
        _show.Networks.Add(new Network { Id = 49, Name = "HBO" });
        _show.LockField(nameof(TvShow.Networks));

        await ApplyMatchAsync();

        _show.PosterUrl.Should().Be(overlay);
        _show.OriginalPosterUrl.Should().Be(UploadedShowPoster);
        _show.LastOverlayGeneratedAt.Should().Be(Drawn);
        _show.Tagline.Should().Be("Typed in by hand.");
        _show.Networks.Should().ContainSingle();
        _sweep.DidNotReceive().SweepPhysicalOverlays(Arg.Is<IEnumerable<string?>>(urls => urls.Contains(overlay)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_uploaded_poster_whose_badges_showed_the_old_shows_ratings_is_drawn_again()
    {
        var overlay = _two.PosterUrl;
        _two.OriginalPosterUrl = UploadedPoster;
        _uploaded.Add(UploadedPoster);

        await ApplyMatchAsync();

        _two.PosterUrl.Should().Be(overlay);
        _two.OriginalPosterUrl.Should().Be(UploadedPoster);
        _two.LastOverlayGeneratedAt.Should().BeNull();
    }

    [Fact]
    public async Task Forgetting_the_old_match_asks_for_online_markers_again_and_drops_the_old_shows_online_markers_except_on_locked_episodes()
    {
        _pilot.OnlineMarkersCheckedAt = Drawn;
        _second.OnlineMarkersCheckedAt = Drawn;
        _second.LockField(MarkerLock.Field);

        await ApplyMatchAsync();

        _pilot.OnlineMarkersCheckedAt.Should().BeNull();
        _second.OnlineMarkersCheckedAt.Should().Be(Drawn);
        await _media.Received(1).RemoveOnlineMarkersAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { _pilot.Id })));
    }

    [Fact]
    public async Task A_two_episode_file_without_a_title_is_named_for_both_episodes()
    {
        _second.EpisodeNumber = 2;
        _second.EndEpisodeNumber = 3;
        _second.MediaParts.Clear();
        _second.MediaParts.Add(new MediaPart { FilePath = "/shows/Dark (2017)/Season 1/S01E02E03.mkv" });

        await ApplyMatchAsync();

        _second.Title.Should().Be("Dark - S01E02-E03");
    }

    [Fact]
    public async Task Fixing_the_match_to_a_show_without_a_backdrop_or_logo_leaves_the_show_without_the_old_ones()
    {
        await FixMatchAsync();

        _show.BackgroundUrl.Should().BeNull();
        _show.LogoUrl.Should().BeNull();
        _storedArtwork.GetValueOrDefault(_show.Id, []).Should().NotContain(row => row.Url == OldShowBackdrop || row.Url == OldShowLogo);
    }

    [Fact]
    public async Task Season_and_episode_artwork_from_the_titles_own_folder_is_kept_across_a_fix_match()
    {
        var seasonPoster = LocalArtworkAddress.Build(_one.Id, "/shows/Dark (2017)/Season 1/season01-poster.jpg");
        var still = LocalArtworkAddress.Build(_pilot.Id, "/shows/Dark (2017)/Season 1/S01E01-thumb.jpg");
        var showLogo = LocalArtworkAddress.Build(_show.Id, "/shows/Dark (2017)/clearlogo.png");
        _one.OriginalPosterUrl = seasonPoster;
        _pilot.OriginalPosterUrl = still;
        _show.LogoUrl = showLogo;
        var seasonOverlay = _one.PosterUrl;
        var stillOverlay = _pilot.PosterUrl;

        await FixMatchAsync();

        _one.OriginalPosterUrl.Should().Be(seasonPoster);
        _one.PosterUrl.Should().Be(seasonOverlay);
        _pilot.OriginalPosterUrl.Should().Be(still);
        _pilot.PosterUrl.Should().Be(stillOverlay);
        _show.LogoUrl.Should().Be(showLogo);
        _pilot.TvdbId.Should().BeNull();
        _sweep.DidNotReceive().SweepPhysicalOverlays(Arg.Is<IEnumerable<string?>>(urls => urls.Contains(seasonOverlay) || urls.Contains(stillOverlay)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_fix_match_whose_reset_cannot_be_saved_drops_no_overlay_and_keeps_the_old_match_so_a_retry_resets_it()
    {
        var stored = new[] { _one.PosterUrl, _two.PosterUrl, _pilot.PosterUrl, _second.PosterUrl }.OfType<string>().ToArray();
        _media.SaveChangesAsync().Returns(Task.FromException(new InvalidOperationException("save failed")));
        _media.GetArtworkAddressesAsync(Arg.Any<IReadOnlyCollection<Guid>>()).Returns(stored);
        var everyTitle = new[] { _show.Id, _one.Id, _two.Id, _pilot.Id, _second.Id };

        var fix = () => ApplyMatchAsync();

        (await fix.Should().ThrowAsync<InvalidOperationException>()).WithMessage("save failed");
        _sweep.DidNotReceive().SweepPhysicalOverlays(Arg.Any<IEnumerable<string?>>(), Arg.Any<CancellationToken>());
        _show.TvdbId.Should().Be(OldShowId);
        _show.IsLocked(MediaMatchManager.MatchLock).Should().BeFalse();
        Received.InOrder(() =>
        {
            _media.ClearMetadataRefreshAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Order().SequenceEqual(everyTitle.Order())));
            _artworkRows.ClearProviderArtworkAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Order().SequenceEqual(everyTitle.Order())));
            _media.RemoveLookedUpLinksAsync(Arg.Any<IReadOnlyCollection<MediaItem>>());
            _media.RemoveOnlineMarkersAsync(Arg.Any<IReadOnlyCollection<Guid>>());
            _media.SaveChangesAsync();
        });

        _media.SaveChangesAsync().Returns(Task.CompletedTask);
        var retry = await ApplyMatchAsync();

        retry.Outcome.Should().Be(MatchOutcome.Forgotten);
        _show.TvdbId.Should().Be(NewShowId);
        _show.IsLocked(MediaMatchManager.MatchLock).Should().BeTrue();
        _pilot.TvdbId.Should().BeNull();
    }

    [Fact]
    public async Task Fixing_the_match_back_to_the_same_show_keeps_the_seasons_episodes_and_artwork_rows()
    {
        var pilotOverlay = _pilot.PosterUrl;
        _show.TvdbId = NewShowId;

        await FixMatchAsync();

        _two.TvdbId.Should().Be("5002");
        _two.OriginalPosterUrl.Should().Be(OldSeasonTwoPoster);
        _two.Title.Should().Be("Seven Years Later");
        _pilot.TvdbId.Should().Be("9001");
        _pilot.PosterUrl.Should().Be(pilotOverlay);
        await _media.DidNotReceive().GetEpisodesForMatchResetAsync(Arg.Any<Guid>());
        await _artworkRows.DidNotReceive().ClearProviderArtworkAsync(Arg.Any<IReadOnlyCollection<Guid>>());
    }

    [Fact]
    public async Task A_fix_match_whose_new_show_cannot_be_looked_up_changes_nothing_and_a_retry_still_resets()
    {
        var newShow = _tvdb.Show;
        _tvdb.Show = null;
        var overlays = new[] { _one.PosterUrl, _pilot.PosterUrl };

        var applied = await ApplyMatchAsync();

        applied.Outcome.Should().Be(MatchOutcome.LookupFailed);
        await AssertNothingChangedAsync(overlays);

        _tvdb.Show = newShow;
        var retry = await ApplyMatchAsync();

        retry.Outcome.Should().Be(MatchOutcome.Forgotten);
        _show.TvdbId.Should().Be(NewShowId);
        _show.Title.Should().Be("Dark");
        _pilot.TvdbId.Should().BeNull();
    }

    [Fact]
    public async Task A_fix_match_whose_provider_fails_changes_nothing_and_reports_the_lookup_failed()
    {
        _tvdb.Fails = true;

        var applied = await ApplyMatchAsync();

        applied.Outcome.Should().Be(MatchOutcome.LookupFailed);
        _show.TvdbId.Should().Be(OldShowId);
        _show.IsLocked(MediaMatchManager.MatchLock).Should().BeFalse();
        await _media.DidNotReceive().GetEpisodesForMatchResetAsync(Arg.Any<Guid>());
        await _media.DidNotReceive().SaveChangesAsync();
    }

    [Fact]
    public async Task A_fix_match_whose_id_finds_nothing_never_takes_the_title_search_hit_of_the_old_show()
    {
        _tvdb.Show = null;
        _tvdb.ByTitle = new MetadataResult { Title = "Dark Matter", TvdbId = OldShowId, Seasons = [_newShowsSeasonOne] };
        var overlays = new[] { _one.PosterUrl, _pilot.PosterUrl };

        var applied = await ApplyMatchAsync();

        applied.Outcome.Should().Be(MatchOutcome.LookupFailed);
        await AssertNothingChangedAsync(overlays);
    }

    [Fact]
    public async Task A_forced_refresh_of_a_hand_matched_show_whose_id_finds_nothing_never_takes_a_third_show_from_a_title_search()
    {
        _show.TvdbId = NewShowId;
        _show.TmdbId = "70523";
        _show.LockField(MediaMatchManager.MatchLock);
        _tvdb.Show = null;
        _tvdb.ByTitle = new MetadataResult { Title = "Dark Matter Rising", TvdbId = "333", TmdbId = "999", Overview = "Another show." };

        await Manager().RefreshTitleAsync(_show.Id, forceOverride: true, TestContext.Current.CancellationToken);

        _tvdb.TitleSearches.Should().BePositive();
        _show.TvdbId.Should().Be(NewShowId);
        _show.TmdbId.Should().Be("70523");
        _show.Title.Should().Be("Dark Matter");
        _show.Overview.Should().NotBe("Another show.");
    }

    [Fact]
    public async Task A_forced_refresh_of_a_hand_matched_show_keeps_the_libraries_id_and_lets_the_provider_correct_the_others()
    {
        _show.TvdbId = NewShowId;
        _show.TmdbId = "70523";
        _show.LockField(MediaMatchManager.MatchLock);
        _tvdb.Show = new MetadataResult { Title = "Dark", TvdbId = NewShowId, TmdbId = "1", ImdbId = "tt5753856", Seasons = [_newShowsSeasonOne] };

        await Manager().RefreshTitleAsync(_show.Id, forceOverride: true, TestContext.Current.CancellationToken);

        _show.Title.Should().Be("Dark");
        _show.TvdbId.Should().Be(NewShowId);
        _show.TmdbId.Should().Be("1");
        _show.ImdbId.Should().Be("tt5753856");
    }

    [Fact]
    public async Task A_hand_matched_show_without_the_libraries_id_keeps_the_id_it_was_matched_by_and_fills_the_rest()
    {
        _show.TvdbId = null;
        _show.TmdbId = "70523";
        _show.LockField(MediaMatchManager.MatchLock);
        _tvdb.ByTitle = new MetadataResult { Title = "Dark", TvdbId = NewShowId, TmdbId = "70523", ImdbId = "tt5753856", Seasons = [_newShowsSeasonOne] };

        await Manager().RefreshTitleAsync(_show.Id, forceOverride: true, TestContext.Current.CancellationToken);

        _show.TmdbId.Should().Be("70523");
        _show.TvdbId.Should().Be(NewShowId);
        _show.ImdbId.Should().Be("tt5753856");
    }

    private async Task AssertNothingChangedAsync(string?[] overlays)
    {
        _show.TvdbId.Should().Be(OldShowId);
        _show.IsLocked(MediaMatchManager.MatchLock).Should().BeFalse();
        await _media.DidNotReceive().UpdateMediaItemAsync(Arg.Any<MediaItem>());
        _show.Title.Should().Be("Dark Matter");
        _show.BackgroundUrl.Should().Be(OldShowBackdrop);
        _two.Title.Should().Be("Seven Years Later");
        _two.ThirdPartyRating1.Should().Be(7.4m);
        _pilot.TvdbId.Should().Be("9001");
        _pilot.Overview.Should().Be("What the old show said about this episode.");
        _pilot.ThirdPartyRating1.Should().Be(8.2m);
        new[] { _one.PosterUrl, _pilot.PosterUrl }.Should().Equal(overlays);
        await _media.DidNotReceive().SaveChangesAsync();
        await _media.DidNotReceive().GetEpisodesForMatchResetAsync(Arg.Any<Guid>());
        await _artworkRows.DidNotReceive().ClearProviderArtworkAsync(Arg.Any<IReadOnlyCollection<Guid>>());
        _sweep.DidNotReceive().SweepPhysicalOverlays(Arg.Any<IEnumerable<string?>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_kids_profile_never_sees_the_old_shows_episodes_while_the_fix_match_waits_or_after_it()
    {
        var kids = KidsProfile();
        _show.ContentRating = "TV-MA";
        _tvdb.Show = new MetadataResult { Title = "Dark", TvdbId = NewShowId, ContentRating = "TV-MA", Seasons = [_newShowsSeasonOne] };
        var taskQueue = Substitute.For<ITaskQueueManager>();
        var matching = new MediaMatchManager(_media, [_tvdb], Substitute.For<IMediaDedupeManager>(), taskQueue, _localMedia, _artworkRows, NullLogger<MediaMatchManager>.Instance);
        var titles = new MediaItem[] { _show, _one, _two, _pilot, _second };
        titles.Should().NotContain(item => kids(item));

        await matching.ApplyAsync(_show.Id, new ApplyMediaMatchRequest { Source = "tvdb", ExternalId = NewShowId }, TestContext.Current.CancellationToken);

        taskQueue.Received(1).QueueRefreshMatchedMediaItem(_show.Id, _library.Id, true, Arg.Is<ExternalIdSet?>(ids => ids != null && ids.TvdbId == NewShowId), null);
        _show.TvdbId.Should().Be(OldShowId);
        _show.IsLocked(MediaMatchManager.MatchLock).Should().BeFalse();
        await _media.DidNotReceive().UpdateMediaItemAsync(Arg.Any<MediaItem>());
        await _media.DidNotReceive().GetEpisodesForMatchResetAsync(Arg.Any<Guid>());
        titles.Should().NotContain(item => kids(item));
        _pilot.Overview.Should().Be("What the old show said about this episode.");

        await ApplyMatchAsync();
        titles.Should().NotContain(item => kids(item));

        await Manager().RefreshTitleAsync(_show.Id, forceOverride: true, TestContext.Current.CancellationToken);
        titles.Should().NotContain(item => kids(item));
    }

    [Fact]
    public async Task Fixing_the_match_to_the_same_show_on_another_provider_resets_nothing()
    {
        _show.TvdbId = null;
        _show.TmdbId = "70523";
        _tvdb.Show = new MetadataResult { Title = "Dark", TvdbId = NewShowId, TmdbId = "70523", Seasons = [_newShowsSeasonOne] };

        var applied = await ApplyMatchAsync();

        applied.Outcome.Should().Be(MatchOutcome.Kept);
        _show.TvdbId.Should().Be(NewShowId);
        _show.TmdbId.Should().BeNull();
        _show.IsLocked(MediaMatchManager.MatchLock).Should().BeTrue();
        await _media.Received(1).UpdateMediaItemAsync(_show);
        _two.Title.Should().Be("Seven Years Later");
        _two.OriginalPosterUrl.Should().Be(OldSeasonTwoPoster);
        _pilot.TvdbId.Should().Be("9001");
        _show.BackgroundUrl.Should().Be(OldShowBackdrop);
        await _media.DidNotReceive().GetEpisodesForMatchResetAsync(Arg.Any<Guid>());
        await _artworkRows.DidNotReceive().ClearProviderArtworkAsync(Arg.Any<IReadOnlyCollection<Guid>>());
    }

    [Fact]
    public async Task Forgetting_the_old_match_gives_the_show_the_new_shows_text_and_drops_what_only_the_old_show_had()
    {
        var oldCast = new MediaCastMember { MediaItemId = _show.Id, ActorId = Guid.NewGuid(), CharacterName = "Jonas" };
        _show.Cast.Add(oldCast);
        _show.Genres.Add(new Genre { Id = 18, Name = "Drama" });
        _show.ProductionCompanies.Add(new Company { Id = 7, Name = "Wiedemann & Berg" });
        _show.OriginCountries.Add(new Country { Iso3166_1 = "DE", Name = "Germany" });
        _show.OriginalTitle = "Dark Matter";
        _show.OriginalLanguage = "de";
        _show.IsAdult = true;
        _show.ReleaseDate = new DateOnly(2017, 12, 1);
        _show.Keywords = ["time travel"];
        _show.ThirdPartyRating1 = 8.7m;
        _show.ThirdPartyRating1Name = "imdb";

        var applied = await ApplyMatchAsync();

        applied.Outcome.Should().Be(MatchOutcome.Forgotten);
        _show.TvdbId.Should().Be(NewShowId);
        _show.IsLocked(MediaMatchManager.MatchLock).Should().BeTrue();
        _show.Title.Should().Be("Dark");
        _show.Genres.Should().BeEmpty();
        _show.ProductionCompanies.Should().BeEmpty();
        _show.OriginCountries.Should().BeEmpty();
        _show.OriginalTitle.Should().NotBe("Dark Matter");
        _show.OriginalLanguage.Should().BeNull();
        _show.IsAdult.Should().BeFalse();
        _show.ReleaseDate.Should().BeNull();
        _show.Keywords.Should().BeNull();
        _show.ThirdPartyRating1.Should().BeNull();
        await _media.Received(1).RemoveMediaCastMembersAsync(Arg.Is<IEnumerable<MediaCastMember>>(cast => cast.Contains(oldCast)));
    }

    [Fact]
    public async Task Forgetting_the_old_match_keeps_the_shows_locked_genres()
    {
        _show.Genres.Add(new Genre { Id = 18, Name = "Drama" });
        _show.LockField(nameof(MediaItem.Genres));

        await ApplyMatchAsync();

        _show.Genres.Should().ContainSingle(genre => genre.Name == "Drama");
    }

    private sealed class FakeTvdb : IMetadataProvider
    {
        public MetadataResult? Show { get; set; }
        public MetadataResult? ByTitle { get; set; }
        public int TitleSearches { get; private set; }
        public Dictionary<(int Season, int Episode), MetadataResult> Episodes { get; } = [];

        public string Id => "tvdb_metadata";
        public string Name => "TVDB";
        public string Version => "1.0.0";
        public string Description => "Answers for the new show";
        public bool IsSystemPlugin => true;
        public string Type => "Metadata";
        public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => [];

        public bool Fails { get; set; }

        public Task<MetadataResult?> FetchTvShowMetadataByIdAsync(string id, string source, CancellationToken cancellationToken = default) =>
            Fails ? Task.FromException<MetadataResult?>(new HttpRequestException("TVDB is down")) : Task.FromResult(id == NewShowId ? Show : null);

        public Task<MetadataResult?> FetchTvShowMetadataAsync(string query, int? year = null, CancellationToken cancellationToken = default)
        {
            TitleSearches++;
            return Task.FromResult(ByTitle);
        }

        public Task<MetadataResult?> FetchEpisodeMetadataAsync(string showTmdbId, int seasonNumber, int episodeNumber, CancellationToken cancellationToken = default) =>
            Task.FromResult(showTmdbId == NewShowId ? Episodes.GetValueOrDefault((seasonNumber, episodeNumber)) : null);
        public Task<MetadataResult?> FetchMovieMetadataAsync(string query, int? year = null, CancellationToken cancellationToken = default) => Task.FromResult<MetadataResult?>(null);
        public Task<MetadataResult?> FetchMovieMetadataByIdAsync(string id, string source, CancellationToken cancellationToken = default) => Task.FromResult<MetadataResult?>(null);
        public Task<ActorMetadataResult?> FetchActorMetadataAsync(int personId, CancellationToken cancellationToken = default) => Task.FromResult<ActorMetadataResult?>(null);
    }

    private sealed class TvdbSeasonArtwork : IArtworkProvider
    {
        public Dictionary<string, List<ArtworkResult>> BySeasonId { get; } = [];
        public List<string> AskedAbout { get; } = [];

        public string Id => "tvdb_artwork";
        public string Name => "TVDB Artwork";
        public string Version => "1.0.0";
        public string Description => "Serves season artwork by the season's TVDB id";
        public bool IsSystemPlugin => true;
        public string Type => "Artwork";
        public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => [];

        public Task<IEnumerable<ArtworkResult>> GetArtworkAsync(string? tmdbId, string? tvdbId, string? imdbId, string mediaType, string? localPath = null, string? title = null, CancellationToken cancellationToken = default)
        {
            if (mediaType != nameof(Season) || tvdbId == null) return Task.FromResult<IEnumerable<ArtworkResult>>([]);

            AskedAbout.Add(tvdbId);
            return Task.FromResult<IEnumerable<ArtworkResult>>(BySeasonId.GetValueOrDefault(tvdbId, []));
        }
    }
}
