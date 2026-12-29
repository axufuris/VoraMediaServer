using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Integrations;
using Vora.Application.LibraryMigration;
using Vora.Application.LibraryMigration.ViewModels;
using Vora.Application.Streaming;
using Vora.Application.Tasks;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.LibraryMigration;

public class LibraryMigrationJobRunnerTests
{
    private const string PlexAddress = "https://198-51-100-7.abc123.plex.direct:32400";

    private readonly Guid _doubleEpisodeId = Guid.NewGuid();
    private readonly Guid _libraryId = Guid.NewGuid();
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly Guid _accountId = Guid.NewGuid();
    private readonly Vora.Application.Analysis.IClientNotifier _notifier = Substitute.For<Vora.Application.Analysis.IClientNotifier>();
    private readonly ILibraryMigrationRepository _repository = Substitute.For<ILibraryMigrationRepository>();
    private readonly ITaskQueueManager _taskQueue = Substitute.For<ITaskQueueManager>();
    private readonly ILibrarySyncProvider _plex = Substitute.For<ILibrarySyncProvider>();
    private readonly IPlaybackWebhooks _webhooks = Substitute.For<IPlaybackWebhooks>();
    private readonly PlaybackAnnouncementGate _announcements = new(TimeProvider.System);
    private IPlaybackAnnouncementGate _gate;

    public LibraryMigrationJobRunnerTests()
    {
        _gate = _announcements;
        _plex.Id.Returns("plex");
        _plex.ResolveServerTokenAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns("user-token");
        _plex.FindReachableConnectionAsync("server", "admin-token", Arg.Any<CancellationToken>()).Returns(PlexAddress);

        var showIds = new RemoteExternalIdsDto { TmdbId = "126027" };
        var secondHalf = new RemoteExternalIdsDto { TvdbId = "11401561" };
        _plex.FetchUserDataAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<RemoteSyncScopeDto>(), Arg.Any<CancellationToken>())
            .Returns(new RemoteUserDataDto
            {
                WatchStates = [new RemoteWatchStateDto { Kind = RemoteMediaKind.Episode, ExternalIds = showIds, EpisodeIds = secondHalf, SeasonNumber = 5, EpisodeNumber = 10, IsPlayed = true }],
                Ratings = [new RemoteRatingDto { Kind = RemoteMediaKind.Episode, ExternalIds = showIds, EpisodeIds = secondHalf, SeasonNumber = 5, EpisodeNumber = 10, Rating = 8m }],
            });

        _repository.FindMatchesAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<IReadOnlyCollection<string>>()).Returns(new List<MediaItemMatchRow>());
        _repository.FindEpisodeMatchesByOwnIdsAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<IReadOnlyCollection<string>>()).Returns(new List<MediaItemMatchRow>());
        _repository.FindEpisodeMatchesAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<IReadOnlyCollection<string>>())
            .Returns(new List<EpisodeMatchRow> { new() { Id = _doubleEpisodeId, ShowTmdbId = "126027", SeasonNumber = 5, EpisodeNumber = 9, EndEpisodeNumber = 10 } });
        _repository.BulkSetAdminRatingsAsync(Arg.Any<IReadOnlyCollection<RatingUpsert>>()).Returns(new List<Guid> { _libraryId });
        _repository.ClearImportedWatchStatesAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<Guid>>()).Returns(new ImportedWatchStatesCleared(0, []));
    }

    private async Task<LibraryMigrationJobVM> RunAsync(bool setAdminRatings, string plexAccountId = "1", string? pin = null)
    {
        var services = new ServiceCollection()
            .AddSingleton(_plex)
            .AddSingleton(_repository)
            .AddSingleton(_taskQueue)
            .AddSingleton(_notifier)
            .AddSingleton(_gate)
            .AddSingleton(_webhooks)
            .BuildServiceProvider();
        var runner = new LibraryMigrationJobRunner(services.GetRequiredService<IServiceScopeFactory>(), NullLogger<LibraryMigrationJobRunner>.Instance);

        var job = runner.StartJob(new LibraryMigrationJobInput
        {
            ProviderId = "plex",
            AccessToken = "admin-token",
            RequestedByAccountId = _accountId,
            ServerClientIdentifier = "server",
            ServerName = "AXMediaServer",
            IncludeWatchState = true,
            IncludeRatings = true,
            SetAdminRatings = setAdminRatings,
            LibrarySectionKeys = ["2"],
            Mappings = [new LibraryMigrationMappingInput { AccountId = plexAccountId, AccountName = "Andy Xufuris", ProfileId = _profileId, ProfileName = "AX Media Server", Pin = pin }],
        });

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var current = runner.GetJob(job.JobId, _accountId);
            if (current?.State is LibraryMigrationJobState.Completed or LibraryMigrationJobState.Failed) return current;
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
        throw new TimeoutException("The migration job did not finish.");
    }

    [Fact]
    public async Task The_second_half_of_a_double_episode_file_lands_on_that_file()
    {
        var job = await RunAsync(setAdminRatings: false);

        job.Users.Single().Skipped.Should().Be(0);
        await _plex.Received(1).FetchUserDataAsync(PlexAddress, "user-token", Arg.Any<RemoteSyncScopeDto>(), Arg.Any<CancellationToken>());
        await _repository.Received(1).BulkUpsertWatchStatesAsync(_profileId, Arg.Is<IReadOnlyCollection<WatchStateUpsert>>(w => w.Single().MediaItemId == _doubleEpisodeId && w.Single().IsPlayed));
        await _repository.Received(1).BulkUpsertRatingsAsync(_profileId, Arg.Is<IReadOnlyCollection<RatingUpsert>>(r => r.Single().MediaItemId == _doubleEpisodeId));
        _taskQueue.DidNotReceive().QueueGenerateLibraryPosterOverlays(Arg.Any<Guid>(), Arg.Any<string?>());
    }

    [Fact]
    public async Task Both_halves_of_a_double_episode_count_as_merged_into_one_title_rather_than_missing()
    {
        var showIds = new RemoteExternalIdsDto { TmdbId = "126027" };
        _plex.FetchUserDataAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<RemoteSyncScopeDto>(), Arg.Any<CancellationToken>())
            .Returns(new RemoteUserDataDto
            {
                WatchStates =
                [
                    new RemoteWatchStateDto { Kind = RemoteMediaKind.Episode, ExternalIds = showIds, SeasonNumber = 5, EpisodeNumber = 9, IsPlayed = true },
                    new RemoteWatchStateDto { Kind = RemoteMediaKind.Episode, ExternalIds = showIds, SeasonNumber = 5, EpisodeNumber = 10, IsPlayed = true },
                ],
                Ratings = [new RemoteRatingDto { Kind = RemoteMediaKind.Episode, ExternalIds = showIds, SeasonNumber = 5, EpisodeNumber = 9, Rating = 8m }],
            });

        var user = (await RunAsync(setAdminRatings: false)).Users.Single();

        user.WatchStatesFetched.Should().Be(2);
        user.WatchStatesImported.Should().Be(1);
        user.WatchStatesMerged.Should().Be(1);
        user.RatingsImported.Should().Be(1);
        user.RatingsMerged.Should().Be(0);
        user.Skipped.Should().Be(0);
    }

    [Fact]
    public async Task A_title_Plex_has_unwatched_now_is_cleared_unless_another_Plex_entry_for_it_is_watched()
    {
        var showIds = new RemoteExternalIdsDto { TmdbId = "126027" };
        var nextEpisodeId = Guid.NewGuid();
        _repository.FindEpisodeMatchesAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<IReadOnlyCollection<string>>())
            .Returns(new List<EpisodeMatchRow>
            {
                new() { Id = _doubleEpisodeId, ShowTmdbId = "126027", SeasonNumber = 5, EpisodeNumber = 9, EndEpisodeNumber = 10 },
                new() { Id = nextEpisodeId, ShowTmdbId = "126027", SeasonNumber = 5, EpisodeNumber = 11 },
            });
        _plex.FetchUserDataAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<RemoteSyncScopeDto>(), Arg.Any<CancellationToken>())
            .Returns(new RemoteUserDataDto
            {
                WatchStates = [new RemoteWatchStateDto { Kind = RemoteMediaKind.Episode, ExternalIds = showIds, SeasonNumber = 5, EpisodeNumber = 10, IsPlayed = true }],
                Unwatched =
                [
                    new RemoteWatchStateDto { Kind = RemoteMediaKind.Episode, ExternalIds = showIds, SeasonNumber = 5, EpisodeNumber = 9 },
                    new RemoteWatchStateDto { Kind = RemoteMediaKind.Episode, ExternalIds = showIds, SeasonNumber = 5, EpisodeNumber = 11 },
                ],
                Ratings = [],
            });
        var quiet = Guid.NewGuid();
        _repository.ClearImportedWatchStatesAsync(_profileId, Arg.Any<IReadOnlyCollection<Guid>>()).Returns(new ImportedWatchStatesCleared(1, [quiet]));

        var user = (await RunAsync(setAdminRatings: false)).Users.Single();

        await _repository.Received(1).ClearImportedWatchStatesAsync(_profileId, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { nextEpisodeId })));
        user.WatchStatesCleared.Should().Be(1);
        await _webhooks.Received(1).StoppedAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { quiet })));
    }

    private void PlexHasUnwatched(int episodes)
    {
        var showIds = new RemoteExternalIdsDto { TmdbId = "126027" };
        var rows = Enumerable.Range(1, episodes).Select(n => new EpisodeMatchRow { Id = Guid.NewGuid(), ShowTmdbId = "126027", SeasonNumber = 1, EpisodeNumber = n }).ToList();
        _repository.FindEpisodeMatchesAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<IReadOnlyCollection<string>>()).Returns(rows);
        _plex.FetchUserDataAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<RemoteSyncScopeDto>(), Arg.Any<CancellationToken>())
            .Returns(new RemoteUserDataDto
            {
                WatchStates = [],
                Unwatched = rows.Select(r => new RemoteWatchStateDto { Kind = RemoteMediaKind.Episode, ExternalIds = showIds, SeasonNumber = 1, EpisodeNumber = r.EpisodeNumber }).ToList(),
                Ratings = [],
            });
    }

    private IPlaybackAnnouncementGate CountingGate()
    {
        var gate = Substitute.For<IPlaybackAnnouncementGate>();
        gate.ForEveryDeviceAsync(Arg.Any<Func<Task<int>>>()).Returns(call => _announcements.ForEveryDeviceAsync(call.Arg<Func<Task<int>>>()));
        return gate;
    }

    [Fact]
    public async Task An_import_with_nothing_unwatched_on_Plex_never_holds_every_device()
    {
        _gate = CountingGate();

        var job = await RunAsync(setAdminRatings: false);

        job.State.Should().Be(LibraryMigrationJobState.Completed);
        await _gate.DidNotReceive().ForEveryDeviceAsync(Arg.Any<Func<Task<int>>>());
        await _repository.DidNotReceive().ClearImportedWatchStatesAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<Guid>>());
    }

    [Fact]
    public async Task A_large_undo_holds_every_device_once_per_chunk_and_a_later_chunk_failing_keeps_the_stops_already_announced()
    {
        _gate = CountingGate();
        PlexHasUnwatched(LibraryMigrationJobRunner.ImportedStatesClearedAtOnce + 1);
        var quiet = Guid.NewGuid();
        _repository.ClearImportedWatchStatesAsync(_profileId, Arg.Any<IReadOnlyCollection<Guid>>())
            .Returns(Task.FromResult(new ImportedWatchStatesCleared(1, [quiet])), Task.FromException<ImportedWatchStatesCleared>(new InvalidOperationException("The database went away.")));

        await RunAsync(setAdminRatings: false);

        Received.InOrder(() =>
        {
            _gate.ForEveryDeviceAsync(Arg.Any<Func<Task<int>>>());
            _repository.ClearImportedWatchStatesAsync(_profileId, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == LibraryMigrationJobRunner.ImportedStatesClearedAtOnce));
            _webhooks.StoppedAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { quiet })));
            _gate.ForEveryDeviceAsync(Arg.Any<Func<Task<int>>>());
            _repository.ClearImportedWatchStatesAsync(_profileId, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1));
        });
        await _gate.Received(2).ForEveryDeviceAsync(Arg.Any<Func<Task<int>>>());
        await _webhooks.Received(1).StoppedAsync(Arg.Any<IReadOnlyCollection<Guid>>());
    }

    [Fact]
    public async Task A_Plex_server_Vora_cannot_reach_fails_the_job_with_the_reason()
    {
        _plex.FindReachableConnectionAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new RemoteServerUnreachableException("Vora couldn't reach the Plex server \"AXMediaServer\".")));

        var job = await RunAsync(setAdminRatings: false);

        job.State.Should().Be(LibraryMigrationJobState.Failed);
        job.ErrorMessage.Should().Be("Vora couldn't reach the Plex server \"AXMediaServer\".");
        await _plex.DidNotReceive().FetchUserDataAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<RemoteSyncScopeDto>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Server_ratings_set_by_the_import_redraw_the_poster_overlays_of_the_libraries_they_changed()
    {
        await RunAsync(setAdminRatings: true);

        _taskQueue.Received(1).QueueGenerateLibraryPosterOverlays(_libraryId, Arg.Any<string?>());
    }

    [Fact]
    public async Task The_signed_in_Plex_account_is_read_without_switching_users()
    {
        await RunAsync(setAdminRatings: false, plexAccountId: LibraryMigrationMappingInput.SignedInAccount);

        await _plex.Received(1).ResolveServerTokenAsync("admin-token", null, null, "server", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_Plex_Home_user_is_read_as_that_user_with_their_PIN()
    {
        await RunAsync(setAdminRatings: false, plexAccountId: "kid-uuid", pin: "1234");

        await _plex.Received(1).ResolveServerTokenAsync("admin-token", "kid-uuid", "1234", "server", Arg.Any<CancellationToken>());
        await _plex.Received(1).FetchUserDataAsync(PlexAddress, "user-token", Arg.Any<RemoteSyncScopeDto>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task When_Plex_will_not_switch_users_nothing_is_imported_and_the_reason_is_shown()
    {
        _plex.ResolveServerTokenAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new InvalidOperationException("Plex wouldn't switch to that Plex Home user: the PIN is wrong or missing.")));

        var user = (await RunAsync(setAdminRatings: false, plexAccountId: "kid-uuid")).Users.Single();

        user.State.Should().Be(LibraryMigrationUserState.Failed);
        user.ErrorMessage.Should().Be("Plex wouldn't switch to that Plex Home user: the PIN is wrong or missing.");
        await _plex.DidNotReceive().FetchUserDataAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<RemoteSyncScopeDto>(), Arg.Any<CancellationToken>());
        await _repository.DidNotReceiveWithAnyArgs().BulkUpsertWatchStatesAsync(default, default!);
    }

    [Fact]
    public async Task Progress_goes_only_to_the_account_that_started_the_import()
    {
        var job = await RunAsync(setAdminRatings: false);

        await _notifier.Received().NotifyLibraryMigrationUpdatedAsync(_accountId, Arg.Is<LibraryMigrationJobVM>(j => j.JobId == job.JobId));
        await _notifier.DidNotReceive().NotifyLibraryMigrationUpdatedAsync(Arg.Is<Guid>(id => id != _accountId), Arg.Any<LibraryMigrationJobVM>());
    }

    [Fact]
    public async Task Another_account_cannot_read_the_job()
    {
        var services = new ServiceCollection().AddSingleton(_plex).AddSingleton(_repository).AddSingleton(_taskQueue).AddSingleton(_notifier).AddSingleton<IPlaybackAnnouncementGate>(_announcements).BuildServiceProvider();
        var runner = new LibraryMigrationJobRunner(services.GetRequiredService<IServiceScopeFactory>(), NullLogger<LibraryMigrationJobRunner>.Instance);
        var job = runner.StartJob(new LibraryMigrationJobInput
        {
            ProviderId = "plex", AccessToken = "admin-token", RequestedByAccountId = _accountId, ServerClientIdentifier = "server", ServerName = "AXMediaServer",
            IncludeWatchState = true, IncludeRatings = true, LibrarySectionKeys = ["2"],
            Mappings = [new LibraryMigrationMappingInput { AccountId = "1", AccountName = "Andy", ProfileId = _profileId, ProfileName = "Andy" }],
        });

        runner.GetJob(job.JobId, Guid.NewGuid()).Should().BeNull();
        runner.GetJob(job.JobId, _accountId).Should().NotBeNull();
    }
}
