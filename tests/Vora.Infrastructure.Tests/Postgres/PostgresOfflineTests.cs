using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Books;
using Vora.Application.Books.Details;
using Vora.Application.Comics;
using Vora.Application.Downloads;
using Vora.Application.Media;
using Vora.Application.Media.ViewModels;
using Vora.Application.Podcasts;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresOfflineTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private const double Hour = 3600;
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];
    private readonly Guid _user = Guid.NewGuid();
    private readonly Guid _profile = Guid.NewGuid();
    private readonly Guid _movies = Guid.NewGuid();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly IMusicManager _music = Substitute.For<IMusicManager>();
    private readonly IPodcastManager _podcasts = Substitute.For<IPodcastManager>();
    private readonly IWatchlistManager _watchlist = Substitute.For<IWatchlistManager>();
    private Guid _movie, _ebook, _audiobook, _issue, _track, _part;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private MediaLibrary Library(LibraryType type, Guid? id = null) => new() { Id = id ?? Guid.NewGuid(), Name = $"{type} {_tag}", Type = type, FolderPaths = ["/" + type] };

    private async Task SeedAsync()
    {
        await using var db = database.NewContext();
        var user = new User { Id = _user, DisplayName = _tag, Email = _tag + "@example.com" };
        var (movies, ebooks, spoken, comics, songs) = (Library(LibraryType.Movie, _movies), Library(LibraryType.EBook), Library(LibraryType.Audiobook), Library(LibraryType.Comic), Library(LibraryType.Music));
        var movie = new Movie { Title = "Film", Library = movies };
        var part = new MediaPart { FilePath = $"/m/{_tag}.mkv", FileSizeBytes = 100, Duration = TimeSpan.FromHours(2), Container = "mkv" };
        part.VideoTracks.Add(new MediaVideoTrack { Codec = "hevc", Width = 1920, Height = 1080 });
        part.AudioTracks.Add(new MediaAudioTrack { Codec = "aac", IsDefault = true });
        movie.MediaParts.Add(part);
        var ebook = new Book { Title = "Salt", Library = ebooks, Format = BookFormat.EBook };
        var audiobook = new Book { Title = "Stone", Library = spoken, Format = BookFormat.Audiobook, LengthSeconds = 10 * Hour };
        var series = new ComicSeries { Title = "Night", Library = comics, SeriesKey = "night" + _tag };
        var issue = new ComicIssue { Title = "Night 1", Library = comics, ComicSeries = series, ComicRun = new ComicRun { ComicSeries = series }, IssueKey = "1", PageCount = 24 };
        var artist = new Artist { Name = "A " + _tag, Library = songs };
        var album = new Album { Title = "B " + _tag, Library = songs, Artist = artist };
        var track = new Track { Title = "C", Library = songs, Album = album };
        db.AddRange(user, new UserProfile { Id = _profile, Name = _tag, User = user }, new ClientDevice { DeviceId = "phone" + _tag }, movies, ebooks, spoken, comics, songs, movie, ebook, audiobook, series, issue, artist, album, track);
        await db.SaveChangesAsync(Token);
        (_movie, _ebook, _audiobook, _issue, _track, _part) = (movie.Id, ebook.Id, audiobook.Id, issue.Id, track.Id, part.Id);
    }

    private async Task<List<OfflineEntryState>> SaveAsync(params OfflineProgressEntry[] entries)
    {
        await using var db = database.NewContext();
        var books = new BookRepository(db, new CatalogCredits([], []));
        var reading = new ReadingStateRepository(db);
        var wanted = Substitute.For<IReadingWatchlist>();
        var manager = new OfflineProgressManager(new OfflineRepository(db), new ReadingManager(books, reading, wanted, _notifier),
            new ComicReadingManager(new ComicRepository(db, new CatalogCredits([], [])), reading, wanted, _notifier), new AnnotationManager(books, new AnnotationRepository(db)),
            _music, _podcasts, _watchlist, _notifier, NullLogger<OfflineProgressManager>.Instance);
        var answer = await manager.SaveAsync(new OfflineReporter(_user, _profile, "phone" + _tag, MediaAccessFilter.Everything, MusicAccessFilter.Unrestricted), new OfflineProgressRequest { Entries = [.. entries] }, Token);
        return entries.Select(e => answer.Results.Last(r => r.Key == e.Key).State).ToList();
    }

    private static OfflineProgressEntry Entry(Guid id, OfflineAction action, double secondsAgo, double? position = null) =>
        new() { Key = Guid.NewGuid(), Id = id, Action = action, SecondsAgo = secondsAgo, PositionSeconds = position, DeviceName = "Phone" };

    private async Task<UserMediaState?> WatchedAsync()
    {
        await using var db = database.NewContext();
        return await db.UserMediaStates.AsNoTracking().SingleOrDefaultAsync(s => s.ProfileId == _profile && s.MediaItemId == _movie, Token);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task The_newest_place_in_a_film_wins_and_a_finish_is_always_kept()
    {
        await SeedAsync();

        (await SaveAsync(Entry(_movie, OfflineAction.Place, 1 * Hour, 1800), Entry(_movie, OfflineAction.Place, 2 * Hour, 600))).Should().Equal(OfflineEntryState.Saved, OfflineEntryState.Saved);
        (await WatchedAsync())?.ResumePositionSeconds.Should().Be(1800);
        (await SaveAsync(Entry(_movie, OfflineAction.Place, 3 * Hour, 60))).Should().Equal(OfflineEntryState.Older);
        (await WatchedAsync())?.ResumePositionSeconds.Should().Be(1800);
        (await SaveAsync(Entry(_movie, OfflineAction.Finished, 3 * Hour))).Should().Equal(OfflineEntryState.Saved);

        var state = await WatchedAsync();
        state?.IsPlayed.Should().BeTrue();
        state?.LastPlayedAt.Should().BeCloseTo(DateTime.UtcNow.AddHours(-1), TimeSpan.FromMinutes(2));
        await _watchlist.Received().RemoveIfFinishedAsync(_profile, _movie);
        await _notifier.Received(2).NotifyUserMediaStateUpdatedAsync(_profile);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_play_sent_twice_is_in_the_history_once()
    {
        await SeedAsync();
        var play = Entry(_movie, OfflineAction.Played, 2 * Hour, 1500);
        play.PlayedSeconds = 1200;
        play.StartedSecondsAgo = 2 * Hour + 1260;

        (await SaveAsync(play, play)).Should().AllBeEquivalentTo(OfflineEntryState.Saved);
        (await SaveAsync(play)).Should().Equal(OfflineEntryState.Saved);

        await using var db = database.NewContext();
        var session = await db.StreamSessions.AsNoTracking().SingleAsync(s => s.UserProfileId == _profile, Token);
        session.MediaPartId.Should().Be(_part);
        session.VideoCodec.Should().Be("hevc");
        session.EndedAt.Should().BeCloseTo(DateTime.UtcNow.AddHours(-2), TimeSpan.FromMinutes(2));
        session.TotalPausedDuration.Should().BeApproximately(60, 1);
        session.CurrentPosition.Should().Be(1500);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Places_in_books_and_comics_keep_their_own_time()
    {
        await SeedAsync();
        var page = Entry(_issue, OfflineAction.Place, 2 * Hour);
        page.PageIndex = 5;
        var place = Entry(_ebook, OfflineAction.Place, 2 * Hour);
        (place.Locator, place.Progress) = ("""{"href":"content/a.xhtml","type":"application/xhtml+xml","locations":{"progression":0.5,"totalProgression":0.4}}""", 0.4);
        var mark = Entry(_audiobook, OfflineAction.Bookmark, 2 * Hour, 300);
        mark.Note = "Here";

        (await SaveAsync(page, place, mark, Entry(_audiobook, OfflineAction.Place, 2 * Hour, 900), Entry(_audiobook, OfflineAction.Place, 3 * Hour, 400))).Should().AllBeEquivalentTo(OfflineEntryState.Saved);
        (await SaveAsync(Entry(_audiobook, OfflineAction.Place, 4 * Hour, 100), Entry(_audiobook, OfflineAction.Unfinished, 4 * Hour))).First().Should().Be(OfflineEntryState.Older);

        await using var db = database.NewContext();
        var states = await db.UserReadingStates.AsNoTracking().Where(s => s.ProfileId == _profile).ToDictionaryAsync(s => s.MediaItemId, Token);
        states.Values.Should().HaveCount(3).And.OnlyContain(s => s.LastReadAt < DateTime.UtcNow.AddMinutes(-110) && s.LastReadAt > DateTime.UtcNow.AddMinutes(-130));
        states[_audiobook].PositionSeconds.Should().Be(900);
        states[_ebook].Progress.Should().Be(0.4);
        (await SaveAsync(Entry(_ebook, OfflineAction.Finished, 5 * Hour), Entry(_issue, OfflineAction.Finished, 5 * Hour))).Should().AllBeEquivalentTo(OfflineEntryState.Saved);
        (await db.UserReadingStates.AsNoTracking().CountAsync(s => s.ProfileId == _profile && s.IsFinished, Token)).Should().Be(2);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task What_cannot_be_used_is_answered_and_forgotten()
    {
        await SeedAsync();
        _music.RecordTrackPlayAsync(default, default, default, default, default!).ReturnsForAnyArgs(RecordPlayOutcome.Recorded);
        var song = Entry(_track, OfflineAction.Played, Hour);
        song.PlayedSeconds = 200;

        var states = await SaveAsync(Entry(Guid.NewGuid(), OfflineAction.Place, 1, 5), Entry(_movie, OfflineAction.Place, 1), Entry(_movie, OfflineAction.Bookmark, 1, 5), Entry(_ebook, OfflineAction.Place, 1), song);

        states.Should().Equal(OfflineEntryState.NotFound, OfflineEntryState.Invalid, OfflineEntryState.Invalid, OfflineEntryState.Invalid, OfflineEntryState.Saved);
        await _music.ReceivedWithAnyArgs(1).RecordTrackPlayAsync(default, default, default, default, default!);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task The_check_and_the_lists_read_only_what_the_profile_may_open()
    {
        await SeedAsync();
        await using var db = database.NewContext();
        var offline = new OfflineRepository(db);
        var moviesOnly = new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [_movies] };
        Guid[] ids = [_movie, _ebook, _audiobook, _issue, _track];

        var parts = await offline.GetPartsAsync([.. ids, Guid.NewGuid()], Token);
        parts.Keys.Should().BeEquivalentTo(ids);
        parts[_movie].Should().Equal(new OfflinePart(_part, 100));
        (await offline.GetOpenableIdsAsync(ids, moviesOnly, Token)).Should().Equal(_movie);
        (await offline.LoadAsync(ids, moviesOnly, Token)).Should().ContainSingle().Which.MediaParts.Single().VideoTracks.Should().ContainSingle();
        (await offline.GetTypesAsync(ids, MediaAccessFilter.Everything, Token)).Should().BeEquivalentTo(new Dictionary<Guid, OfflineTitleType>
        {
            [_movie] = OfflineTitleType.Video, [_ebook] = OfflineTitleType.Ebook, [_audiobook] = OfflineTitleType.Audiobook, [_issue] = OfflineTitleType.Comic, [_track] = OfflineTitleType.Track
        });
        (await offline.GetPartPathAsync(_part, Token)).Should().EndWith(".mkv");
        (await offline.GetSubtitleAsync(Guid.NewGuid(), Token)).Should().BeNull();
        (await offline.GetEpisodesAsync(ids, Token)).Should().BeEmpty();
        (await offline.GetRecordingsAsync(ids, Token)).Should().BeEmpty();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_device_keeps_its_key_and_old_entry_keys_are_forgotten()
    {
        await SeedAsync();
        await using var db = database.NewContext();
        var offline = new OfflineRepository(db);
        var device = await offline.GetDeviceAsync("phone" + _tag, Token);
        await offline.SetOfflineKeyAsync(device?.Id ?? Guid.Empty, "abc", Token);
        var (old, fresh) = (Guid.NewGuid(), Guid.NewGuid());
        db.OfflineEntries.Add(new OfflineEntry { ProfileId = _profile, Key = old, ReceivedAt = DateTime.UtcNow.AddDays(-200) });
        await offline.AddUsedKeyAsync(_profile, fresh, Token);

        await offline.ForgetUsedKeysAsync(DateTime.UtcNow - OfflineProgressManager.KeysKeptFor, Token);

        (await offline.GetDeviceAsync("phone" + _tag, Token))?.OfflineKey.Should().Be("abc");
        (await offline.GetUsedKeysAsync(_profile, [old, fresh], Token)).Should().Equal(fresh);
    }
}
