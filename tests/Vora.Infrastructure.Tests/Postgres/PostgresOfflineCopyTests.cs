using Vora.Application.Analysis.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Downloads;
using Vora.Application.Downloads.Copies;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Streaming;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;
using Vora.Infrastructure.Transcoding;
using Vora.Infrastructure.Workers;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresOfflineCopyTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>, IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vora-copies-").FullName;
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];
    private readonly Guid _profile = Guid.NewGuid();
    private readonly Guid _other = Guid.NewGuid();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly IOfflineCopyEncoder _encoder = Substitute.For<IOfflineCopyEncoder>();
    private readonly IOfflineCopyFiles _files = Substitute.For<IOfflineCopyFiles>();
    private readonly ISubtitleExtractionService _subtitles = Substitute.For<ISubtitleExtractionService>();
    private readonly IMediaAnalyzerService _analyzer = Substitute.For<IMediaAnalyzerService>();
    private readonly OfflineCopyReaders _readers = new();
    private readonly ServerSetting _settings = new();
    private Guid _movie, _part;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private async Task SeedAsync()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        _settings.TranscoderTempDirectory = _folder;
        _files.Folder.Returns(_folder);
        _files.PathOf(Arg.Any<Guid>()).Returns(call => Path.Combine(_folder, $"{call.Arg<Guid>():N}.mp4"));
        _files.PartialPathOf(Arg.Any<Guid>()).Returns(call => Path.Combine(_folder, $"{call.Arg<Guid>():N}.part"));
        _files.FreeBytes().Returns((long?)null);
        var film = Path.Combine(_folder, "film.mkv");
        await File.WriteAllTextAsync(film, "film", Token);

        await using var db = database.NewContext();
        foreach (var left in db.OfflineCopies.ToList()) db.Remove(left);
        var user = new User { DisplayName = _tag, Email = _tag + "@example.com" };
        var movie = new Movie { Title = "Film", Library = new MediaLibrary { Name = _tag, Type = LibraryType.Movie, FolderPaths = ["/m"] } };
        var part = new MediaPart { FilePath = film, FileSizeBytes = 100, Duration = TimeSpan.FromHours(2) };
        part.VideoTracks.Add(new MediaVideoTrack { Codec = "hevc", Width = 3840, Height = 2160 });
        part.SubtitleTracks.Add(new MediaSubtitleTrack { StreamIndex = 2, Codec = "subrip", Language = "eng" });
        part.SubtitleTracks.Add(new MediaSubtitleTrack { StreamIndex = 3, Codec = "subrip", Language = "fre" });
        movie.MediaParts.Add(part);
        db.AddRange(user, movie, new UserProfile { Id = _profile, Name = "a" + _tag, User = user }, new UserProfile { Id = _other, Name = "b" + _tag, User = user });
        await db.SaveChangesAsync(Token);
        (_movie, _part) = (movie.Id, part.Id);
    }

    private async Task<T> WithAsync<T>(Func<OfflineCopyRepository, Task<T>> work)
    {
        await using var db = database.NewContext();
        return await work(new OfflineCopyRepository(db));
    }

    private OfflineCopy New(OfflineQuality quality = OfflineQuality.P720) => new() { MediaItemId = _movie, MediaPartId = _part, Quality = quality, SourceVersion = "v", EstimatedBytes = 10 };

    private async Task<Guid> OrderAsync(OfflineQuality quality = OfflineQuality.P720)
    {
        var copy = await WithAsync(r => r.AddAsync(New(quality), Token));
        await WithAsync(r => r.RequestAsync(copy.Id, _profile, null, Token));
        return copy.Id;
    }

    private async Task LookAsync()
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => database.NewContext());
        services.AddScoped<IOfflineCopyRepository, OfflineCopyRepository>();
        services.AddSingleton(_notifier);
        services.AddSingleton(_subtitles);
        services.AddSingleton(_analyzer);
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(_settings);
        services.AddSingleton(settings);
        await using var provider = services.BuildServiceProvider();
        using var worker = new OfflineCopyWorker(provider.GetRequiredService<IServiceScopeFactory>(), _encoder, _files, _readers, TimeProvider.System, NullLogger<OfflineCopyWorker>.Instance);
        await worker.LookAsync(Token);
    }

    private void Encodes(OfflineCopyOutcome outcome) => _encoder.EncodeAsync(default, default!, default, default!, default!, Token).ReturnsForAnyArgs(call =>
    {
        File.WriteAllText(call.ArgAt<string>(3), "small");
        return outcome;
    });

    [Fact]
    public async Task Two_people_asking_share_one_copy_and_each_has_to_collect_it()
    {
        await SeedAsync();
        var first = await WithAsync(r => r.AddAsync(New(), Token));
        var second = await WithAsync(r => r.AddAsync(New(), Token));
        var mine = await WithAsync(r => r.RequestAsync(first.Id, _profile, null, Token));
        var again = await WithAsync(r => r.RequestAsync(first.Id, _profile, null, Token));
        var theirs = await WithAsync(r => r.RequestAsync(first.Id, _other, null, Token));

        second.Id.Should().Be(first.Id);
        again.Should().Be(mine);
        theirs.Should().NotBe(mine);

        await WithAsync(async r => { await r.SentAsync(first.Id, mine, false, DateTime.UtcNow, Token); return 0; });
        (await WithAsync(r => r.GetAllAsync(Token))).Single().Requests.Should().OnlyContain(q => q.CollectedAt == null);
        await WithAsync(async r => { await r.SentAsync(first.Id, mine, true, DateTime.UtcNow, Token); return 0; });
        var stored = (await WithAsync(r => r.GetAllAsync(Token))).Single();
        stored.Requests.Count(q => q.CollectedAt != null).Should().Be(1);
        OfflineCopyUpkeep.IsCollected(stored).Should().BeFalse();
    }

    [Fact]
    public async Task A_video_scanned_before_its_turn_was_stored_is_read_before_its_copy_is_made()
    {
        await SeedAsync();
        await OrderAsync();
        Encodes(OfflineCopyOutcome.Made);
        _analyzer.ReadVideoStreamsAsync(default!, Token).ReturnsForAnyArgs([new VideoStreamFacts(0, 3840, 2160, 30, null, Rotation: 90)]);

        await LookAsync();

        await _encoder.Received(1).EncodeAsync(Arg.Any<Guid>(), Arg.Is<MediaPart>(part => part.VideoTracks.Single().Rotation == 90), Arg.Any<OfflineQuality>(), Arg.Any<string>(), Arg.Any<ServerSetting>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_copy_is_made_and_everybody_waiting_is_told()
    {
        await SeedAsync();
        var id = await OrderAsync();
        await WithAsync(r => r.RequestAsync(id, _other, null, Token));
        Encodes(OfflineCopyOutcome.Made);

        await LookAsync();

        var copy = await WithAsync(r => r.GetAsync(id, Token));
        copy?.Status.Should().Be(OfflineCopyStatus.Ready);
        copy?.SizeBytes.Should().Be(5);
        File.Exists(_files.PathOf(id)).Should().BeTrue();
        await _notifier.Received(1).NotifyDownloadReadyAsync(_profile, OfflineKind.Media, _movie);
        await _notifier.Received(1).NotifyDownloadReadyAsync(_other, OfflineKind.Media, _movie);
        await _subtitles.ReceivedWithAnyArgs(2).ExtractInBackgroundAsync(default!, default!, default, default, Token);
    }

    [Theory]
    [InlineData(OfflineCopyOutcome.GaveWay, OfflineCopyStatus.Waiting)]
    [InlineData(OfflineCopyOutcome.Failed, OfflineCopyStatus.Failed)]
    public async Task A_copy_that_was_not_finished_leaves_no_file(OfflineCopyOutcome outcome, OfflineCopyStatus status)
    {
        await SeedAsync();
        var id = await OrderAsync();
        Encodes(outcome);

        await LookAsync();

        (await WithAsync(r => r.GetAsync(id, Token)))?.Status.Should().Be(status);
        Directory.GetFiles(_folder).Should().ContainSingle();
    }

    [Fact]
    public async Task Nothing_starts_while_people_are_streaming()
    {
        await SeedAsync();
        await OrderAsync();
        _encoder.IsServerBusy().Returns(true);

        await LookAsync();

        await _encoder.DidNotReceiveWithAnyArgs().EncodeAsync(default, default!, default, default!, default!, Token);
    }

    [Fact]
    public async Task A_collected_copy_makes_room_unless_it_is_being_read()
    {
        await SeedAsync();
        var old = await OrderAsync();
        await File.WriteAllTextAsync(_files.PathOf(old), "x", Token);
        await WithAsync(r => r.FinishAsync(old, 999_999_999, DateTime.UtcNow, Token));
        var request = (await WithAsync(r => r.GetAllAsync(Token))).Single().Requests.Single();
        await WithAsync(async r => { await r.SentAsync(old, request.Id, true, DateTime.UtcNow, Token); return 0; });
        var next = await OrderAsync(OfflineQuality.P1080);
        _settings.OfflineCopyLimitGb = 1;
        Encodes(OfflineCopyOutcome.Made);

        using (_readers.Begin(old)) await LookAsync();
        (await WithAsync(r => r.GetAsync(next, Token)))?.Status.Should().Be(OfflineCopyStatus.Waiting);

        await LookAsync();
        (await WithAsync(r => r.GetAsync(next, Token)))?.Status.Should().Be(OfflineCopyStatus.Ready);
        (await WithAsync(r => r.GetAsync(old, Token))).Should().BeNull();
        File.Exists(_files.PathOf(old)).Should().BeFalse();
    }

    [Fact]
    public async Task Old_copies_and_files_nobody_knows_are_removed_and_the_film_stays()
    {
        await SeedAsync();
        var old = await OrderAsync();
        await File.WriteAllTextAsync(_files.PathOf(old), "x", Token);
        await File.WriteAllTextAsync(_files.PartialPathOf(Guid.NewGuid()), "x", Token);
        await WithAsync(r => r.FinishAsync(old, 1, DateTime.UtcNow.AddDays(-8), Token));

        await LookAsync();

        (await WithAsync(r => r.GetAllAsync(Token))).Should().BeEmpty();
        Directory.GetFiles(_folder).Select(Path.GetFileName).Should().Equal("film.mkv");
    }

    [Fact]
    public async Task A_subtitle_inside_the_file_knows_its_place_among_the_others()
    {
        await SeedAsync();
        await using var db = database.NewContext();
        var track = db.MediaSubtitleTracks.Single(t => t.MediaPartId == _part && t.StreamIndex == 3);

        var found = await new OfflineRepository(db).GetSubtitleAsync(track.Id, Token);

        found?.FilePath.Should().BeNull();
        found?.Ordinal.Should().Be(1);
    }
}
