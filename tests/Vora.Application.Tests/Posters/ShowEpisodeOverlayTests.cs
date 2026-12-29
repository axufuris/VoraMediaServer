using System.Linq.Expressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Artwork;
using Vora.Application.Media;
using Vora.Application.Posters;
using Vora.Application.Settings;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Posters;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Posters;

public sealed class ShowEpisodeOverlayTests : IDisposable
{
    private const string Layout = """[{"type":"resolution"}]""";
    private static readonly DateTime Drawn = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-episode-overlays-" + Guid.NewGuid().ToString("N"));
    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly IOverlayTemplateRepository _templates = Substitute.For<IOverlayTemplateRepository>();
    private readonly IOverlayProvider _provider = Substitute.For<IOverlayProvider>();
    private readonly List<OverlayTemplate> _inEffect = [];
    private readonly Guid _library = Guid.NewGuid();
    private readonly Guid _show = Guid.NewGuid();
    private readonly PosterOverlayManager _manager;

    public ShowEpisodeOverlayTests()
    {
        Directory.CreateDirectory(_root);
        _media.SetPosterOverlayAsync(Arg.Any<PosterOverlayWrite>()).Returns(true);
        _media.GetProjectedAsync(_show, Arg.Any<Expression<Func<MediaItem, Guid?>>>()).Returns(_library);
        _templates.GetAllTemplatesAsync().Returns(_ => _inEffect.ToList());
        _provider.GenerateOverlayAsync(Arg.Any<OverlayMediaDto>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => $"{OverlayAddress.Prefix}{call.Arg<OverlayMediaDto>().Id}_overlay_x.jpg");

        _manager = new PosterOverlayManager(
            _media,
            _templates,
            [_provider],
            Microsoft.Extensions.Options.Options.Create(new StoragePathsOptions { CustomArtwork = Path.Combine(_root, "custom"), OriginalArtworkCache = Path.Combine(_root, "original") }),
            Substitute.For<IHttpClientFactory>(),
            new NullTaskProgressReporter(),
            Substitute.For<IArtworkThumbnailService>(),
            Substitute.For<ILocalArtworkLocator>(),
            Substitute.For<IServiceScopeFactory>(),
            new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()),
            new PosterOverlayGate(TimeProvider.System, new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), NullLogger<PosterOverlayGate>.Instance),
            Substitute.For<Vora.Application.Tasks.ITaskQueueManager>(),
            NullLogger<PosterOverlayManager>.Instance);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private Episode EpisodeWithAStill(int number, string? still = null, DateTime? stamp = null)
    {
        if (still == null)
        {
            still = Path.Combine(_root, $"still{number}.jpg");
            File.WriteAllBytes(still, [1]);
        }
        var episode = new Episode { Title = $"Episode {number}", EpisodeNumber = number, LibraryId = _library, PosterUrl = still, OriginalPosterUrl = still, LastOverlayGeneratedAt = stamp };
        _media.GetForPosterOverlayAsync(episode.Id).Returns(episode);
        return episode;
    }

    [Fact]
    public async Task A_shows_episodes_are_drawn_when_its_library_has_an_episode_template()
    {
        _inEffect.Add(new OverlayTemplate { TargetMediaType = "Episode", ConfigurationJson = Layout });
        var one = EpisodeWithAStill(1);
        var two = EpisodeWithAStill(2);
        _media.GetEpisodeIdsForShowAsync(_show).Returns([one.Id, two.Id]);

        var drawn = await _manager.GenerateOverlaysForShowEpisodesAsync(_show, TestContext.Current.CancellationToken);

        drawn.Should().Equal(one.Id, two.Id);
        await _media.Received(1).SetPosterOverlayAsync(Arg.Is<PosterOverlayWrite>(w => w.MediaItemId == one.Id && w.Drawn.PosterUrl == $"{OverlayAddress.Prefix}{one.Id}_overlay_x.jpg"));
        await _media.Received(1).SetPosterOverlayAsync(Arg.Is<PosterOverlayWrite>(w => w.MediaItemId == two.Id && w.Drawn.PosterUrl == $"{OverlayAddress.Prefix}{two.Id}_overlay_x.jpg"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("[]")]
    public async Task A_shows_episodes_are_left_alone_when_no_episode_template_draws_anything(string? episodeLayout)
    {
        _inEffect.Add(new OverlayTemplate { TargetMediaType = "Season", ConfigurationJson = Layout });
        if (episodeLayout != null) _inEffect.Add(new OverlayTemplate { TargetMediaType = "Episode", ConfigurationJson = episodeLayout });
        var one = EpisodeWithAStill(1);
        _media.GetEpisodeIdsForShowAsync(_show).Returns([one.Id]);

        var drawn = await _manager.GenerateOverlaysForShowEpisodesAsync(_show, TestContext.Current.CancellationToken);

        drawn.Should().BeEmpty();
        await _media.DidNotReceive().GetForPosterOverlayAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task A_stamped_still_whose_file_is_gone_gives_up_its_stamp_so_the_startup_check_settles()
    {
        _inEffect.Add(new OverlayTemplate { TargetMediaType = "Episode", ConfigurationJson = Layout });
        var gone = EpisodeWithAStill(1, Path.Combine(_root, "gone.jpg"), Drawn);

        await _manager.GenerateOverlaysForMediaAsync(gone.Id, TestContext.Current.CancellationToken);

        await _media.Received(1).SetPosterOverlayAsync(Arg.Is<PosterOverlayWrite>(w =>
            w.MediaItemId == gone.Id && w.Loaded.LastOverlayGeneratedAt == Drawn && w.Drawn.LastOverlayGeneratedAt == null
            && w.Drawn.PosterUrl == w.Loaded.PosterUrl && w.Drawn.OriginalPosterUrl == w.Loaded.OriginalPosterUrl && w.Drawn.OverlayLayoutVersion == w.Loaded.OverlayLayoutVersion));
    }

    [Fact]
    public async Task A_still_the_overlay_cannot_be_drawn_on_gives_up_its_stamp_and_the_draw_fails()
    {
        _inEffect.Add(new OverlayTemplate { TargetMediaType = "Episode", ConfigurationJson = Layout });
        var broken = EpisodeWithAStill(1, stamp: Drawn);
        _provider.GenerateOverlayAsync(Arg.Any<OverlayMediaDto>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new InvalidDataException("not an image")));

        var drawn = await _manager.GenerateOverlaysForMediaAsync(broken.Id, TestContext.Current.CancellationToken);

        drawn.Should().BeFalse();
        await _media.Received(1).SetPosterOverlayAsync(Arg.Is<PosterOverlayWrite>(w => w.MediaItemId == broken.Id && w.Drawn.LastOverlayGeneratedAt == null));
    }

    [Fact]
    public async Task An_unstamped_still_whose_file_is_gone_is_not_written()
    {
        _inEffect.Add(new OverlayTemplate { TargetMediaType = "Episode", ConfigurationJson = Layout });
        var gone = EpisodeWithAStill(1, Path.Combine(_root, "gone.jpg"));

        await _manager.GenerateOverlaysForMediaAsync(gone.Id, TestContext.Current.CancellationToken);

        await _media.DidNotReceive().SetPosterOverlayAsync(Arg.Any<PosterOverlayWrite>());
    }
}
