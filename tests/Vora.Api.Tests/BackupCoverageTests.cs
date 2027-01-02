using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vora.Api.Tests.Infra;
using Vora.Application.Backups;
using Vora.Infrastructure.Persistence;

namespace Vora.Api.Tests;

public class BackupCoverageTests : IClassFixture<VoraApiTestFactory>
{
    private const string Scanned = "Rebuilt by a library scan.";
    private const string Derived = "Derived data Vora recomputes.";
    private const string ServerLog = "A log the server keeps for itself.";
    private const string Secret = "A secret that should not outlive the server.";

    private static readonly Dictionary<string, string> BackedUpBy = new()
    {
        ["ServerSettings"] = "settings.server",
        ["PluginSettings"] = "settings.plugins",
        ["OutgoingWebhooks"] = "settings.outgoing-webhooks",
        ["ClientTemplateSchedules"] = "templates.client-schedules",
        ["EmailTemplates"] = "templates.email",
        ["OverlayTemplates"] = "templates.overlay",
        ["Users"] = "users.profiles",
        ["AccessTemplates"] = "users.profiles",
        ["UserProfiles"] = "users.profiles",
        ["ProfileAccessSchedules"] = "users.profiles",
        ["ClientDevices"] = "users.devices",
        ["ProfileDeviceSettings"] = "users.devices",
        ["ProfileTitlePlaybackChoices"] = "users.playback-choices",
        ["Collections"] = "library.collections",
        ["CollectionItems"] = "library.collections",
        ["CollectionArtwork"] = "library.collections",
        ["SmartLists"] = "library.smart-lists",
        ["MediaDedupeSettings"] = "library.dedupe-rules",
        ["MediaDedupeIgnoredGroups"] = "library.dedupe-rules",
        ["IptvPlaylists"] = "iptv.playlists",
        ["IptvChannels"] = "iptv.channel-settings",
        ["IptvEpgSources"] = "iptv.epg-sources",
        ["IptvTunerProfiles"] = "iptv.tuner-profiles",
        ["IptvRecordingSchedules"] = "iptv.recording-schedules",
        ["IptvRecordingSessions"] = "iptv.recordings",
        ["MediaLibraries"] = "library.definitions",
        ["ComicPageEdits"] = "library.comic-pages",
        ["BookSeriesNames"] = "library.reading-names",
        ["ComicSeriesNames"] = "library.reading-names",
        ["PersonNames"] = "library.reading-names",
        ["KeptApart"] = "library.reading-names",
        ["MediaItems"] = "library.media-edits",
        ["Albums"] = "library.media-edits",
        ["Artists"] = "library.media-edits",
        ["MediaItemMarkers"] = "library.media-edits",
        ["MediaArtwork"] = "library.media-edits",
        ["MediaSubtitleTracks"] = "library.media-edits",
        ["VideoPeople"] = "library.video-people",
        ["VideoPersonTags"] = "library.video-people",
        ["DiscoveryRowConfigs"] = "discovery.rows",
        ["RequestServers"] = "discovery.request-servers",
        ["UserMediaStates"] = "users.watch-history",
        ["StreamSessions"] = "users.watch-history",
        ["TrackPlayHistory"] = "users.watch-history",
        ["PreservedUserMediaData"] = "users.watch-history",
        ["UserMediaRatings"] = "users.ratings",
        ["UserAlbumRatings"] = "users.ratings",
        ["UserArtistRatings"] = "users.ratings",
        ["TrackLikes"] = "users.ratings",
        ["UserReadingStates"] = "users.reading",
        ["ProfileFavorites"] = "users.reading",
        ["ReadingHistory"] = "users.reading",
        ["UserAnnotations"] = "users.reading",
        ["Playlists"] = "users.playlists",
        ["PlaylistItems"] = "users.playlists",
        ["SmartPlaylists"] = "users.playlists",
        ["UserWatchlistItems"] = "users.watchlists",
        ["Stations"] = "users.stations",
        ["GeneratedMixes"] = "users.ai-playlists",
        ["MediaRequests"] = "users.requests",
        ["MediaRequestUsers"] = "users.requests",
        ["UserProviderConnections"] = "users.external-connections",
        ["AuthProviders"] = "settings.auth-providers",
        ["WebhookConnections"] = "settings.webhook-connections",
        ["UserExternalIdentities"] = "users.external-identities",
        ["ProfileChannelFavorites"] = "users.channel-favorites",
        ["PodcastShows"] = "podcasts.shows",
        ["PodcastSubscriptions"] = "podcasts.listening",
        ["PodcastEpisodeProfileStates"] = "podcasts.listening",
    };

    private static readonly Dictionary<string, string> LeftOut = new()
    {
        ["MediaParts"] = Scanned,
        ["MediaChapters"] = Scanned,
        ["BookSeries"] = Scanned,
        ["UnreadableLibraryFiles"] = Scanned,
        ["CatalogLinks"] = Scanned,
        ["BookWorks"] = Scanned,
        ["ComicRuns"] = Scanned,
        ["ComicTopics"] = Scanned,
        ["ComicIssueTopics"] = Scanned,
        ["ReadAlongAssets"] = Scanned,
        ["ComicTextReads"] = Scanned,
        ["MediaAudioTracks"] = Scanned,
        ["MediaVideoTracks"] = Scanned,
        ["MediaCastMembers"] = Scanned,
        ["MediaExtras"] = Scanned,
        ["MediaVideos"] = Scanned,
        ["MediaItemGenres"] = Scanned,
        ["MediaItemCompanies"] = Scanned,
        ["MediaItemCountries"] = Scanned,
        ["TvShowNetworks"] = Scanned,
        ["Actors"] = Scanned,
        ["Genres"] = Scanned,
        ["Companies"] = Scanned,
        ["Countries"] = Scanned,
        ["Networks"] = Scanned,
        ["MediaItemEmbeddings"] = Derived,
        ["MusicResumePoints"] = "Where a profile's music queues stopped; each is saved again the next time they listen.",
        ["CollectionThemes"] = "A theme collection's profile and vector, made again by its next sync; the collection's titles are backed up with it.",
        ["CollectionThemeVerdicts"] = "The AI's answers for a theme collection, asked again by its next sync; the collection's titles and exclusions are backed up with it.",
        ["MediaItemAnalysis"] = Derived,
        ["MediaItemAudioFingerprints"] = Derived,
        ["ArtistSimilarities"] = Derived,
        ["ReaderAppFiles"] = Derived,
        ["ReaderAppPlaces"] = "The last place each reading app sent; the place itself is backed up with the profile's reading.",
        ["ArtistTags"] = Derived,
        ["RecommendationSnapshots"] = "The For You rows each provider last built, which are built again on the profile's next visit.",
        ["EmailDeliveryLogs"] = ServerLog,
        ["AiUsageLogs"] = ServerLog,
        ["SystemMetrics"] = ServerLog,
        ["AdminNotifications"] = ServerLog,
        ["AuthRefreshTokens"] = Secret,
        ["ApiKeys"] = Secret,
        ["ReaderAppKeys"] = Secret,
        ["OfflineCopies"] = "Smaller copies made for saving offline, which are made again when somebody asks.",
        ["OfflineCopyRequests"] = "Who is waiting for a smaller copy; the app asks again.",
        ["OfflineEntries"] = "The keys of progress already received from devices, kept so that none counts twice; the progress itself is backed up with the profile.",
        ["RegistrationTickets"] = Secret,
        ["InvitationTickets"] = Secret,
        ["PasswordResetTickets"] = Secret,
        ["EmailChangeTickets"] = Secret,
        ["PendingTasks"] = "The task queue, which only lives until the tasks run.",
        ["ProgramReminders"] = "A profile's reminders for programmes in the coming days, each gone a day after its programme ends.",
        ["PodcastEpisodes"] = "Fetched again from each feed; Podcast Listening writes placeholders for episodes with progress.",
    };

    private readonly VoraApiTestFactory _factory;

    public BackupCoverageTests(VoraApiTestFactory factory)
    {
        _factory = factory;
    }

    private static List<string> ModelTables()
    {
        using var db = new VoraDbContext(new DbContextOptionsBuilder<VoraDbContext>()
            .UseNpgsql("Host=unused", npgsql => npgsql.UseVector())
            .Options);
        return db.Model.GetEntityTypes().Select(t => t.GetTableName()).OfType<string>().Distinct().ToList();
    }

    [Fact]
    public void Every_table_is_backed_up_or_deliberately_left_out()
    {
        var tables = ModelTables();

        tables.Except(BackedUpBy.Keys).Except(LeftOut.Keys).Should().BeEmpty(
            "a new table has to be added to a backup section, or to the left-out list here with the reason, before it ships");
        BackedUpBy.Keys.Intersect(LeftOut.Keys).Should().BeEmpty();
        BackedUpBy.Keys.Concat(LeftOut.Keys).Except(tables).Should().BeEmpty("a table named here no longer exists");
    }

    [Fact]
    public void Every_section_named_for_a_table_is_registered()
    {
        using var scope = _factory.Services.CreateScope();
        var keys = scope.ServiceProvider.GetServices<IBackupSection>().Select(s => s.Key).ToHashSet();

        BackedUpBy.Values.Distinct().Except(keys).Should().BeEmpty();
    }
}
