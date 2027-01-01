using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Books;
using Vora.Application.Comics;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Books.ViewModels;
using Vora.Application.Iptv;
using Vora.Application.Iptv.Dtos;
using Vora.Application.Media;
using Vora.Application.Media.SmartPlaylists;
using Vora.Application.Media.ViewModels;
using Vora.Application.Podcasts;
using Vora.Application.Podcasts.ViewModels;
using Vora.Application.Recommendations.Reading;
using Vora.Application.SmartLists;
using Vora.Application.SmartLists.Dtos;
using Vora.Application.SmartLists.ViewModels;
using Vora.Application.Users;
using Vora.Application.Users.ViewModels;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Entities.SmartLists;
using Vora.Domain.Enums;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Tests.SmartLists;

public class SmartListSourceResolverTests
{
    private readonly IChannelFavoriteRepository _favorites = Substitute.For<IChannelFavoriteRepository>();
    private readonly IUserManager _users = Substitute.For<IUserManager>();
    private readonly IIptvEpgService _epg = Substitute.For<IIptvEpgService>();
    private readonly IPodcastManager _podcasts = Substitute.For<IPodcastManager>();
    private readonly IMusicManager _music = Substitute.For<IMusicManager>();
    private readonly IBookRepository _books = Substitute.For<IBookRepository>();
    private readonly IComicRepository _comics = Substitute.For<IComicRepository>();
    private readonly IReadingShelfRepository _shelf = Substitute.For<IReadingShelfRepository>();
    private readonly IReadingRecommendationManager _forYou = Substitute.For<IReadingRecommendationManager>();
    private readonly IContinueListeningManager _listening = Substitute.For<IContinueListeningManager>();
    private readonly IIptvRepository _iptv = Substitute.For<IIptvRepository>();
    private readonly SmartListSourceResolver _resolver;

    private readonly Guid _accountId = Guid.NewGuid();
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly IptvPlaylist _allowed = new() { Id = Guid.NewGuid(), Name = "Allowed" };
    private readonly IptvPlaylist _blocked = new() { Id = Guid.NewGuid(), Name = "Blocked" };
    private readonly UserVM _user;

    public SmartListSourceResolverTests()
    {
        _user = new UserVM
        {
            Id = _accountId,
            HasAllIptvAccess = false,
            AllowedIptvPlaylistIds = new List<Guid> { _allowed.Id },
            Profiles = new List<UserProfileVM> { new() { Id = _profileId, HasAllIptvAccess = true } }
        };
        _users.GetUserAccountAsync(_accountId).Returns(_user);
        _listening.GetEntriesAsync(Arg.Any<Guid>(), Arg.Any<PlaylistAccessFilter>(), Arg.Any<int>()).Returns(new List<SmartListEntryVM>());
        _epg.GetFilteredGuideAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<List<string>>(), Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(new Dictionary<string, List<IptvProgramDto>>());
        _resolver = new SmartListSourceResolver(_favorites, _users, _epg, _podcasts, _music, _listening, _books, _comics, _shelf, _forYou, _iptv, NullLogger<SmartListSourceResolver>.Instance);
    }

    private SmartListViewer Viewer => new(_accountId, _profileId, false, true, new List<Guid>(), new List<string>(), new List<string>(), false, new MusicAccessFilter());

    [Fact]
    public async Task For_you_in_books_shows_the_picks_in_their_order_to_apps_that_show_books()
    {
        var access = new MediaAccessFilter();
        var (first, second) = (new BookListItemVM { Id = Guid.NewGuid(), Title = "First" }, new BookListItemVM { Id = Guid.NewGuid(), Title = "Second" });
        _forYou.GetPicksAsync(_profileId, Arg.Is<ReadingShelfQuery>(q => q.Kinds.Single() == ReadingShelfKind.Book && q.Limit == 12), access, Arg.Any<CancellationToken>())
            .Returns([new ReadingShelfPick(first.Id, ReadingShelfKind.Book), new ReadingShelfPick(second.Id, ReadingShelfKind.Book)]);
        _books.GetItemsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), _profileId, access, Arg.Any<CancellationToken>()).Returns([second, first]);
        var list = new SmartList { Title = "For You in Books", Source = SmartListSource.ReadingForYou, MaxItems = 12 };
        var rules = new SmartListRulesDto { MediaTypes = ["Book"] };

        (await _resolver.ResolveAsync(list, rules, Viewer with { EbookAccess = access })).Select(e => e.Title).Should().Equal("First", "Second");
        (await _resolver.ResolveAsync(list, rules, Viewer)).Should().BeEmpty();
    }

    [Fact]
    public async Task Continue_reading_lists_ebooks_only_for_apps_that_can_open_them()
    {
        var access = new MediaAccessFilter();
        var book = new ContinueReadingBookVM { Id = Guid.NewGuid(), Title = "The Paper Lighthouse", Authors = "Ada Example", Progress = 0.4 };
        _books.GetUnreadAsync(_profileId, access, 10, Arg.Any<CancellationToken>()).Returns([book]);
        var list = new SmartList { Title = "Continue Reading", Source = SmartListSource.ContinueReading, MaxItems = 10 };

        var entry = (await _resolver.ResolveAsync(list, null, Viewer with { EbookAccess = access })).Should().ContainSingle().Subject;

        entry.Kind.Should().Be(SmartListEntryKind.Ebook);
        entry.Ebook.Should().BeSameAs(book);
        entry.Subtitle.Should().Be("Ada Example");
        (await _resolver.ResolveAsync(list, null, Viewer)).Should().BeEmpty();
    }

    [Fact]
    public async Task Continue_reading_mixes_ebooks_and_comics_by_when_they_were_read()
    {
        var access = new MediaAccessFilter();
        var now = DateTime.UtcNow;
        var book = new ContinueReadingBookVM { Id = Guid.NewGuid(), Title = "The Paper Lighthouse", LastReadAt = now.AddHours(-1) };
        var older = Comic("Harbor Watch #1", now.AddHours(-2));
        var newer = Comic("Paper Lanterns Vol. 3", now);
        _books.GetUnreadAsync(_profileId, access, 2, Arg.Any<CancellationToken>()).Returns([book]);
        _comics.GetContinueReadingAsync(_profileId, access, 2, Arg.Any<CancellationToken>()).Returns([newer, older]);
        var list = new SmartList { Title = "Continue Reading", Source = SmartListSource.ContinueReading, MaxItems = 2 };

        var both = await _resolver.ResolveAsync(list, null, Viewer with { EbookAccess = access, ComicAccess = access });
        var comicsOnly = await _resolver.ResolveAsync(list, null, Viewer with { ComicAccess = access });

        both.Select(e => (e.Kind, e.Title)).Should().Equal((SmartListEntryKind.Comic, "Paper Lanterns Vol. 3"), (SmartListEntryKind.Ebook, "The Paper Lighthouse"));
        both[0].Comic.Should().BeSameAs(newer);
        comicsOnly.Select(e => e.Title).Should().Equal("Paper Lanterns Vol. 3", "Harbor Watch #1");
    }

    private static ContinueReadingComicVM Comic(string title, DateTime readAt) =>
        new() { Kind = ComicUpNextKind.Continue, LastReadAt = readAt, Issue = new ComicIssueListItemVM { Id = Guid.NewGuid(), Title = title } };

    [Fact]
    public async Task A_reading_row_keeps_the_order_it_was_picked_in_and_drops_what_is_gone()
    {
        var access = new MediaAccessFilter();
        var (book, gone, series, issue) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        _shelf.PickAsync(Arg.Any<ReadingShelfQuery>(), _profileId, access, Arg.Any<CancellationToken>())
            .Returns([new(issue, ReadingShelfKind.ComicIssue), new(gone, ReadingShelfKind.Audiobook), new(book, ReadingShelfKind.Book), new(series, ReadingShelfKind.ComicSeries)]);
        _books.GetItemsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), _profileId, access, Arg.Any<CancellationToken>()).Returns([new BookListItemVM { Id = book, Title = "Salt Road", Authors = "Ada Example" }]);
        _comics.GetSeriesItemsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), _profileId, access, Arg.Any<CancellationToken>()).Returns([new ComicSeriesListItemVM { Id = series, Title = "Harbor Watch" }]);
        _comics.GetIssueItemsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), _profileId, access, Arg.Any<CancellationToken>()).Returns([new ComicIssueListItemVM { Id = issue, Title = "Paper Lanterns #2" }]);
        var list = new SmartList { Title = "New", Source = SmartListSource.Reading, MaxItems = 10 };

        var entries = await _resolver.ResolveAsync(list, null, Viewer with { EbookAccess = access, AudiobookAccess = access, ComicAccess = access });

        entries.Select(e => (e.Kind, e.Title)).Should().Equal(
            (SmartListEntryKind.ComicIssue, "Paper Lanterns #2"), (SmartListEntryKind.Book, "Salt Road"), (SmartListEntryKind.ComicSeries, "Harbor Watch"));
        entries[1].Subtitle.Should().Be("Ada Example");
        entries.Should().OnlyContain(e => (e.Book != null) ^ (e.ComicSeries != null) ^ (e.ComicIssue != null));
    }

    [Fact]
    public async Task A_reading_row_asks_only_for_the_types_the_app_can_open()
    {
        var access = new MediaAccessFilter();
        var asked = new List<ReadingShelfQuery>();
        _shelf.PickAsync(Arg.Do<ReadingShelfQuery>(asked.Add), Arg.Any<Guid?>(), access, Arg.Any<CancellationToken>()).Returns([]);
        var library = Guid.NewGuid();
        var unpinned = Guid.NewGuid();
        var list = new SmartList { Title = "New", Source = SmartListSource.Reading, SortBy = SmartListSortBy.Popular, MaxItems = 7, LibraryIds = [library] };
        var rules = new SmartListRulesDto { MediaTypes = ["Book", "Audiobook", "ComicIssue", "Movie"], Decade = 1990, UnwatchedOnly = true };

        await _resolver.ResolveAsync(list, rules, Viewer with { AudiobookAccess = access, ComicAccess = access, ExcludedLibraryIds = [unpinned] });
        await _resolver.ResolveAsync(list, null, Viewer with { ComicAccess = access });
        (await _resolver.ResolveAsync(list, rules, Viewer)).Should().BeEmpty();

        asked.Should().HaveCount(2);
        asked[0].Kinds.Should().Equal(ReadingShelfKind.Audiobook, ReadingShelfKind.ComicIssue);
        asked[0].LibraryIds.Should().Equal(library);
        asked[0].ExcludedLibraryIds.Should().Equal(unpinned);
        (asked[0].Decade, asked[0].UnreadOnly, asked[0].Sort, asked[0].Limit).Should().Be((1990, true, SmartListSortBy.Popular, 7));
        asked[1].Kinds.Should().Equal(ReadingShelfKind.ComicSeries);
    }

    [Theory]
    [InlineData(SmartListSource.FavoriteReading, ReadingShelfScope.Favorites, false)]
    [InlineData(SmartListSource.NewFromFavorites, ReadingShelfScope.FromFavorites, true)]
    public async Task Rows_of_favorites_look_only_at_favorites(SmartListSource source, ReadingShelfScope scope, bool unreadOnly)
    {
        var access = new MediaAccessFilter();
        ReadingShelfQuery? asked = null;
        _shelf.PickAsync(Arg.Do<ReadingShelfQuery>(q => asked = q), _profileId, access, Arg.Any<CancellationToken>()).Returns([]);

        await _resolver.ResolveAsync(new SmartList { Title = "Mine", Source = source, MaxItems = 5 }, new SmartListRulesDto { Days = 90 }, Viewer with { EbookAccess = access });

        asked.Should().NotBeNull();
        (asked?.Scope, asked?.UnreadOnly).Should().Be((scope, unreadOnly));
        asked?.AddedSince.Should().BeCloseTo(DateTime.UtcNow.AddDays(-90), TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Next_in_series_adds_the_next_comics_only_when_asked_for_comics()
    {
        var access = new MediaAccessFilter();
        var book = Guid.NewGuid();
        _shelf.NextBooksAsync(Arg.Any<ReadingShelfQuery>(), _profileId, access, Arg.Any<CancellationToken>()).Returns([new(book, ReadingShelfKind.Book)]);
        _books.GetItemsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), _profileId, access, Arg.Any<CancellationToken>()).Returns([new BookListItemVM { Id = book, Title = "Second Tide" }]);
        var next = Comic("Harbor Watch #2", DateTime.UtcNow);
        next.Kind = ComicUpNextKind.Next;
        _comics.GetContinueReadingAsync(_profileId, access, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([Comic("Left part way #1", DateTime.UtcNow), next]);
        var list = new SmartList { Title = "Next", Source = SmartListSource.NextInSeries, MaxItems = 10 };
        var viewer = Viewer with { EbookAccess = access, ComicAccess = access };

        (await _resolver.ResolveAsync(list, new SmartListRulesDto { MediaTypes = ["Book"] }, viewer)).Select(e => e.Title).Should().Equal("Second Tide");
        (await _resolver.ResolveAsync(list, null, viewer)).Select(e => e.Title).Should().Equal("Second Tide", "Harbor Watch #2");
        (await _resolver.ResolveAsync(list, null, viewer with { ProfileId = null })).Should().BeEmpty();
    }

    [Fact]
    public async Task Continue_listening_is_the_profiles_shared_continue_listening_row()
    {
        var row = new List<SmartListEntryVM>
        {
            new() { Kind = SmartListEntryKind.PodcastEpisode, Id = Guid.NewGuid(), Title = "Episode 1" },
            new() { Kind = SmartListEntryKind.MusicResume, Id = Guid.NewGuid(), Title = "Road trip" }
        };
        _listening.GetEntriesAsync(_profileId, Arg.Any<PlaylistAccessFilter>(), 8).Returns(row);

        var entries = await _resolver.ResolveAsync(List(SmartListSource.ContinueListening, SmartListSortBy.DateAddedDesc, 8), null, Viewer);

        entries.Should().Equal(row);
    }

    [Fact]
    public async Task Continue_listening_is_empty_without_a_profile()
    {
        var viewer = Viewer with { ProfileId = null };

        var entries = await _resolver.ResolveAsync(List(SmartListSource.ContinueListening), null, viewer);

        entries.Should().BeEmpty();
        await _listening.DidNotReceive().GetEntriesAsync(Arg.Any<Guid>(), Arg.Any<PlaylistAccessFilter>(), Arg.Any<int>());
    }

    [Fact]
    public async Task Continue_listening_reads_through_the_viewers_own_access()
    {
        var library = Guid.NewGuid();
        var viewer = new SmartListViewer(_accountId, _profileId, false, false, new List<Guid> { library }, new List<string> { "PG" }, new List<string> { "TV-Y" }, true, new MusicAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = { library }, AllowedRatings = { "Clean" } });

        await _resolver.ResolveAsync(List(SmartListSource.ContinueListening), null, viewer);

        await _listening.Received(1).GetEntriesAsync(_profileId, Arg.Is<PlaylistAccessFilter>(a =>
            !a.HasAllLibraryAccess
            && a.AllowedLibraryIds.SequenceEqual(new[] { library })
            && a.AllowedMovieRatings.SequenceEqual(new[] { "PG" })
            && a.AllowedTvRatings.SequenceEqual(new[] { "TV-Y" })
            && a.AllowedMusicRatings.SequenceEqual(new[] { "Clean" })
            && a.BlockUnratedContent), Arg.Any<int>());
    }

    private static SmartList List(SmartListSource source, SmartListSortBy sortBy = SmartListSortBy.TitleAsc, int maxItems = 20) =>
        new() { Id = Guid.NewGuid(), Title = "Row", Source = source, SortBy = sortBy, MaxItems = maxItems };

    private static FavoriteChannel Favorite(IptvPlaylist playlist, string name, IptvChannelKind kind = IptvChannelKind.Tv, int minutesAgo = 0, string? externalId = null, Action<IptvChannel>? configure = null)
    {
        var channel = new IptvChannel
        {
            Id = Guid.NewGuid(),
            ExternalChannelId = externalId ?? name.ToLowerInvariant(),
            Name = name,
            StreamUrl = "https://example.test/" + name,
            Kind = kind,
            PlaylistId = playlist.Id,
            Playlist = playlist
        };
        configure?.Invoke(channel);
        return new FavoriteChannel(channel, DateTime.UtcNow.AddMinutes(-minutesAgo));
    }

    [Fact]
    public async Task Only_favorites_the_profile_can_watch_right_now_are_shown()
    {
        var inactive = new IptvPlaylist { Id = Guid.NewGuid(), Name = "Off", IsActive = false };
        _user.AllowedIptvPlaylistIds.Add(inactive.Id);
        _favorites.GetFavoriteChannelsAsync(_profileId, IptvChannelKind.Tv).Returns(new List<FavoriteChannel>
        {
            Favorite(_allowed, "News"),
            Favorite(_blocked, "Blocked Sports"),
            Favorite(inactive, "Inactive"),
            Favorite(_allowed, "Hidden", configure: c => c.IsHiddenByAdmin = true),
            Favorite(_allowed, "Broken", configure: c => c.IsHealthy = false)
        });

        var entries = await _resolver.ResolveAsync(List(SmartListSource.FavoriteChannels), null, Viewer);

        entries.Select(e => e.Title).Should().Equal("News");
        entries[0].Kind.Should().Be(SmartListEntryKind.Channel);
        (entries[0].Channel?.StreamUrl).Should().Be("vora-channel:" + entries[0].Id);
    }

    [Fact]
    public async Task The_same_channel_in_two_playlists_shows_once()
    {
        _user.HasAllIptvAccess = true;
        _favorites.GetFavoriteChannelsAsync(_profileId, IptvChannelKind.Tv).Returns(new List<FavoriteChannel>
        {
            Favorite(_allowed, "CNN", externalId: "cnn.us"),
            Favorite(_blocked, "CNN HD", externalId: "CNN.US")
        });

        var entries = await _resolver.ResolveAsync(List(SmartListSource.FavoriteChannels), null, Viewer);

        entries.Should().ContainSingle();
    }

    [Fact]
    public async Task Favorites_follow_the_row_sort_and_size()
    {
        _favorites.GetFavoriteChannelsAsync(_profileId, IptvChannelKind.Radio).Returns(new List<FavoriteChannel>
        {
            Favorite(_allowed, "Jazz", IptvChannelKind.Radio, minutesAgo: 30),
            Favorite(_allowed, "Blues", IptvChannelKind.Radio, minutesAgo: 10),
            Favorite(_allowed, "Classical", IptvChannelKind.Radio, minutesAgo: 20)
        });

        var byName = await _resolver.ResolveAsync(List(SmartListSource.FavoriteStations, SmartListSortBy.TitleAsc, 2), null, Viewer);
        var byRecent = await _resolver.ResolveAsync(List(SmartListSource.FavoriteStations, SmartListSortBy.DateAddedDesc), null, Viewer);

        byName.Select(e => e.Title).Should().Equal("Blues", "Classical");
        byName.Should().OnlyContain(e => e.Kind == SmartListEntryKind.Station);
        byRecent.Select(e => e.Title).Should().Equal("Blues", "Classical", "Jazz");
    }

    [Fact]
    public async Task A_tv_favorite_says_what_is_on_now()
    {
        var news = Favorite(_allowed, "News", configure: c => c.GroupTitle = "Local");
        var sports = Favorite(_allowed, "Sports", configure: c => c.GroupTitle = "Sport");
        _favorites.GetFavoriteChannelsAsync(_profileId, IptvChannelKind.Tv).Returns(new List<FavoriteChannel> { news, sports });
        var now = DateTime.UtcNow;
        _epg.GetFilteredGuideAsync(_accountId, _profileId, Arg.Any<List<string>>(), Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(new Dictionary<string, List<IptvProgramDto>>
            {
                ["news"] = new()
                {
                    new IptvProgramDto { Id = "1", ChannelId = "news", Title = "Earlier", StartTime = now.AddHours(-2), EndTime = now.AddHours(-1) },
                    new IptvProgramDto { Id = "2", ChannelId = "news", Title = "Evening News", StartTime = now.AddMinutes(-10), EndTime = now.AddMinutes(20) }
                }
            });

        var entries = await _resolver.ResolveAsync(List(SmartListSource.FavoriteChannels), null, Viewer);

        entries.Single(e => e.Title == "News").Subtitle.Should().Be("Evening News");
        entries.Single(e => e.Title == "Sports").Subtitle.Should().Be("Sport");
    }

    [Fact]
    public async Task Without_a_profile_there_are_no_personal_rows()
    {
        var viewer = Viewer with { ProfileId = null };

        (await _resolver.ResolveAsync(List(SmartListSource.FavoriteChannels), null, viewer)).Should().BeEmpty();
        (await _resolver.ResolveAsync(List(SmartListSource.NewPodcastEpisodes), null, viewer)).Should().BeEmpty();
        (await _resolver.ResolveAsync(List(SmartListSource.RecentRecordings), null, viewer)).Should().BeEmpty();
    }

    [Fact]
    public async Task Unplayed_podcast_rows_skip_finished_episodes_and_pass_the_window_through()
    {
        _podcasts.GetRecentEpisodesAsync(_profileId, Arg.Any<int>(), Arg.Any<int?>()).Returns(new List<PodcastFeedEpisodeVM>
        {
            new() { Id = Guid.NewGuid(), Title = "Done", ShowTitle = "Show", IsPlayed = true },
            new() { Id = Guid.NewGuid(), Title = "New", ShowTitle = "Show", ShowArtworkUrl = "https://feeds.test/art.jpg" }
        });

        var entries = await _resolver.ResolveAsync(List(SmartListSource.NewPodcastEpisodes, maxItems: 5), new SmartListRulesDto { UnwatchedOnly = true, Days = 14 }, Viewer);

        entries.Select(e => e.Title).Should().Equal("New");
        entries[0].Subtitle.Should().Be("Show");
        entries[0].ImageUrl.Should().Be("https://feeds.test/art.jpg");
        await _podcasts.Received(1).GetRecentEpisodesAsync(_profileId, 20, 14);
    }

    [Fact]
    public async Task Album_rows_map_the_sort_and_the_library()
    {
        var libraryId = Guid.NewGuid();
        _music.GetAlbumsAsync(Arg.Any<Guid?>(), Arg.Any<MusicAccessFilter>(), Arg.Any<AlbumSortOrder>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<string?>(), Arg.Any<string?>())
            .Returns(new AlbumPageVM { Items = new List<AlbumVM> { new() { Id = Guid.NewGuid(), Title = "Elephunk", ArtistName = "The Black Eyed Peas" } } });
        var list = List(SmartListSource.RecentlyAddedMusic, SmartListSortBy.TopRated, 12);
        list.LibraryIds = [libraryId];

        var entries = await _resolver.ResolveAsync(list, null, Viewer);

        entries.Single().Subtitle.Should().Be("The Black Eyed Peas");
        await _music.Received(1).GetAlbumsAsync(null, Arg.Is<MusicAccessFilter>(a => !a.HasAllLibraryAccess && a.AllowedLibraryIds.SequenceEqual(new[] { libraryId })), AlbumSortOrder.Popular, 0, 12, Arg.Any<string?>(), Arg.Any<string?>());
    }

    [Fact]
    public void Album_rows_keep_to_the_libraries_both_the_list_and_the_viewer_allow()
    {
        var mine = Guid.NewGuid();
        var notMine = Guid.NewGuid();
        var restricted = new MusicAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = { mine }, AllowedRatings = { "Clean" } };

        var narrowed = SmartListSourceResolver.WithinLibraries(restricted, [mine, notMine]);

        narrowed.HasAllLibraryAccess.Should().BeFalse();
        narrowed.AllowedLibraryIds.Should().Equal(mine);
        narrowed.AllowedRatings.Should().Equal("Clean");
        SmartListSourceResolver.WithinLibraries(restricted, []).Should().BeSameAs(restricted);
        SmartListSourceResolver.WithinLibraries(restricted, [notMine]).AllowedLibraryIds.Should().BeEmpty();
    }

    [Fact]
    public async Task A_profile_that_may_not_record_gets_no_recordings_row()
    {
        AllowRecording(false);
        _iptv.GetSessionsForProfileAsync(_profileId).Returns(new List<IptvRecordingSession>
        {
            new() { Id = Guid.NewGuid(), Title = "Kept", Status = IptvRecordingSessionStatus.Completed, StartTime = DateTime.UtcNow, EndTime = DateTime.UtcNow, OutputFilePath = "/recordings/kept.mp4", Schedule = new IptvRecordingSchedule { Title = "Kept", Channel = new IptvChannel { ExternalChannelId = "news", Name = "News", StreamUrl = "https://example.test/news" } } }
        });

        var entries = await _resolver.ResolveAsync(List(SmartListSource.RecentRecordings), null, Viewer);

        entries.Should().BeEmpty();
    }

    private void AllowRecording(bool canRecord)
    {
        var accountId = Guid.NewGuid();
        _iptv.GetUserProfileAsync(_profileId).Returns(new UserProfile { Id = _profileId, Name = "Viewer", UserId = accountId, IsAdmin = true });
        _iptv.GetUserWithQuotaAsync(accountId).Returns(new User { Id = accountId, Email = "viewer@example.com", DisplayName = "Viewer", CanRecordLiveTv = canRecord });
    }

    [Fact]
    public async Task Recording_rows_hold_finished_recordings_newest_first()
    {
        var channel = new IptvChannel { ExternalChannelId = "news", Name = "News 4", StreamUrl = "https://example.test/news", LogoUrl = "https://logos.test/news.png" };
        var schedule = new IptvRecordingSchedule { Title = "Show", Channel = channel };
        IptvRecordingSession Session(string title, IptvRecordingSessionStatus status, int daysAgo) => new()
        {
            Id = Guid.NewGuid(),
            Title = title,
            Status = status,
            StartTime = DateTime.UtcNow.AddDays(-daysAgo),
            EndTime = DateTime.UtcNow.AddDays(-daysAgo).AddHours(1),
            OutputFilePath = status == IptvRecordingSessionStatus.Completed ? "/recordings/" + title + ".mp4" : null,
            Schedule = schedule
        };
        AllowRecording(true);
        _iptv.GetSessionsForProfileAsync(_profileId).Returns(new List<IptvRecordingSession>
        {
            Session("Old", IptvRecordingSessionStatus.Completed, 20),
            Session("Newer", IptvRecordingSessionStatus.Completed, 1),
            Session("Still going", IptvRecordingSessionStatus.Recording, 0),
            Session("Failed", IptvRecordingSessionStatus.Failed, 2),
            Session("Newest", IptvRecordingSessionStatus.Completed, 0)
        });

        var entries = await _resolver.ResolveAsync(List(SmartListSource.RecentRecordings), new SmartListRulesDto { Days = 7 }, Viewer);

        entries.Select(e => e.Title).Should().Equal("Newest", "Newer");
        entries[0].Subtitle.Should().Be("News 4");
        entries[0].ImageUrl.Should().Be("https://logos.test/news.png");
        (entries[0].Recording?.Status).Should().Be("Completed");
    }
}
