using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Analysis.Results;
using Vora.Application.Media.HomeVideos;
using Vora.Application.Tasks;
using Vora.Plugins.Providers.Local;

namespace Vora.Application.Tests.Media;

public class HomeVideoVersionManagerTests
{
    private readonly IHomeVideoVersionRepository _repository = Substitute.For<IHomeVideoVersionRepository>();
    private readonly IMediaAnalyzerService _analyzer = Substitute.For<IMediaAnalyzerService>();
    private readonly ITaskQueueManager _queue = Substitute.For<ITaskQueueManager>();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly HomeVideoVersionManager _manager;
    private readonly List<HomeVideo> _videos = [];
    private readonly Guid _library = Guid.NewGuid();

    public HomeVideoVersionManagerTests()
    {
        _manager = new HomeVideoVersionManager(_repository, _analyzer, _queue, _notifier, NullLogger<HomeVideoVersionManager>.Instance);
        _repository.GetLibraryAsync(_library).Returns(_ => new HomeVideoLibrary(["/videos"], _videos.ToList()));
        _repository.GetHomeVideoLibraryOfAsync(Arg.Any<Guid>()).Returns(_library);
    }

    private HomeVideo Add(string path, double? seconds = 60, int height = 1080, bool keptApart = false, bool playing = false)
    {
        var file = new HomeVideoFile(path, seconds is double s ? TimeSpan.FromSeconds(s) : null, height);
        var video = new HomeVideo(Guid.NewGuid(), HomeVideoNames.Title(path), DateTime.UnixEpoch.AddDays(_videos.Count), keptApart, playing, [file]);
        _videos.Add(video);
        return video;
    }

    [Fact]
    public async Task Versions_are_merged_into_the_one_added_first()
    {
        var first = Add("/videos/Beach Day 1080p.mkv");
        var second = Add("/videos/Beach Day 4K.mkv", height: 2160);
        var third = Add("/videos/Beach Day 720p.mkv", height: 720);
        Add("/videos/Campfire.mkv");

        var merged = await _manager.MergeVersionsAsync(_library, TestContext.Current.CancellationToken);

        merged.Should().Equal(new Dictionary<Guid, Guid> { [second.Id] = first.Id, [third.Id] = first.Id });
        await _repository.Received(1).MergeAsync(first.Id, second.Id, "Beach Day");
        await _notifier.Received(1).NotifyMediaItemUpdatedAsync(first.Id);
        await _analyzer.DidNotReceiveWithAnyArgs().AnalyzeFileAsync(default!, default);
    }

    [Fact]
    public async Task A_title_somebody_gave_stays()
    {
        var first = Add("/videos/4K/Beach Day.mkv", height: 2160);
        _videos[0] = first with { Title = "Our best day in 4K" };
        var second = Add("/videos/1080p/Beach Day.mkv");

        await _manager.MergeVersionsAsync(_library, TestContext.Current.CancellationToken);

        await _repository.Received(1).MergeAsync(first.Id, second.Id, "Our best day in 4K");
    }

    [Fact]
    public async Task Only_files_with_a_likely_version_are_measured()
    {
        Add("/videos/4K/Beach Day.mkv", seconds: null);
        Add("/videos/1080p/Beach Day.mkv");
        Add("/videos/Summer/IMG_0001.mkv", seconds: null);
        Add("/videos/Winter/IMG_0001.mkv", seconds: null);
        _analyzer.AnalyzeFileAsync(default!, default).ReturnsForAnyArgs(new MediaAnalysisResult { Duration = TimeSpan.FromSeconds(60) });

        (await _manager.MergeVersionsAsync(_library, TestContext.Current.CancellationToken)).Should().ContainSingle();

        await _analyzer.ReceivedWithAnyArgs(1).AnalyzeFileAsync(default!, default);
        await _analyzer.Received(1).AnalyzeFileAsync("/videos/4K/Beach Day.mkv", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Videos_kept_apart_or_playing_or_of_another_length_stay()
    {
        Add("/videos/4K/Beach Day.mkv", keptApart: true);
        Add("/videos/1080p/Beach Day.mkv");
        Add("/videos/4K/Campfire.mkv", playing: true);
        Add("/videos/1080p/Campfire.mkv");
        Add("/videos/4K/Boat Trip.mkv", seconds: 60);
        Add("/videos/1080p/Boat Trip.mkv", seconds: 90);

        (await _manager.MergeVersionsAsync(_library, TestContext.Current.CancellationToken)).Should().BeEmpty();

        await _repository.DidNotReceiveWithAnyArgs().MergeAsync(default, default, default!);
        await _notifier.DidNotReceiveWithAnyArgs().NotifyLibraryUpdatedAsync(default);
    }

    [Fact]
    public async Task A_second_file_of_the_same_resolution_stays_a_video_of_its_own()
    {
        var first = Add("/videos/Beach Day 1080p.mkv");
        var second = Add("/videos/Beach Day 4K.mov", height: 2160);
        Add("/videos/Beach Day 4K.mp4", height: 2160);

        (await _manager.MergeVersionsAsync(_library, TestContext.Current.CancellationToken)).Should().Equal(new Dictionary<Guid, Guid> { [second.Id] = first.Id });
    }

    [Fact]
    public async Task Splitting_keeps_the_sharpest_file_and_refreshes_every_video()
    {
        var item = Guid.NewGuid();
        var added = Guid.NewGuid();
        var small = Guid.NewGuid();
        _repository.GetFilesAsync(item).Returns([(small, new HomeVideoFile("/videos/1080p/Beach Day.mkv", null, 1080)), (Guid.NewGuid(), new HomeVideoFile("/videos/4K/Beach Day.mkv", null, 2160))]);
        _repository.SplitAsync(default, default!).ReturnsForAnyArgs([added]);

        await _manager.SplitAsync(item);

        await _repository.Received(1).SplitAsync(item, Arg.Is<IReadOnlyList<HomeVideoToAdd>>(v => v.Count == 1 && v[0].FileId == small && v[0].Title == "Beach Day"));
        foreach (var id in new[] { item, added })
        {
            _queue.Received(1).QueueRefreshMediaItemMetadata(id, libraryId: _library);
            _queue.Received(1).QueueAnalyzeMediaItemContent(id);
        }
    }

    [Fact]
    public async Task A_video_with_one_file_cannot_be_split()
    {
        _repository.GetFilesAsync(Arg.Any<Guid>()).Returns([(Guid.NewGuid(), new HomeVideoFile("/videos/Beach Day.mkv"))]);

        await _manager.Invoking(m => m.SplitAsync(Guid.NewGuid())).Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Combining_again_lets_go_of_the_other_versions_too()
    {
        var first = Add("/videos/4K/Beach Day.mkv", keptApart: true);
        var second = Add("/videos/1080p/Beach Day.mkv", keptApart: true);
        Add("/videos/4K/Campfire.mkv", keptApart: true);
        _repository.When(r => r.AllowMergingAsync(Arg.Any<IReadOnlyCollection<Guid>>())).Do(call =>
        {
            var freed = call.Arg<IReadOnlyCollection<Guid>>();
            for (var i = 0; i < _videos.Count; i++) _videos[i] = _videos[i] with { IsKeptApart = _videos[i].IsKeptApart && !freed.Contains(_videos[i].Id) };
        });

        (await _manager.CombineAgainAsync(second.Id, TestContext.Current.CancellationToken)).Should().Be(first.Id);

        _videos.Select(v => v.IsKeptApart).Should().Equal(false, false, true);
    }
}
