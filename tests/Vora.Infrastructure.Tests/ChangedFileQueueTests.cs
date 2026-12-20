using System.Collections.Concurrent;
using Vora.Application.Libraries;
using Vora.Infrastructure.FileSystem;

namespace Vora.Infrastructure.Tests;

public class ChangedFileQueueTests
{
    [Fact]
    public void A_changed_file_is_queued_once_for_each_size_it_is_found_at()
    {
        var queued = new ConcurrentDictionary<string, long>(StringComparer.Ordinal);

        FolderWatcherService.NotYetQueued([new ChangedFile("/movies/Heat.mkv", 20), new ChangedFile("/movies/Ronin.mkv", 30)], queued)
            .Should().Equal("/movies/Heat.mkv", "/movies/Ronin.mkv");
        FolderWatcherService.NotYetQueued([new ChangedFile("/movies/Heat.mkv", 20)], queued).Should().BeEmpty();
        FolderWatcherService.NotYetQueued([new ChangedFile("/movies/Heat.mkv", 40)], queued).Should().Equal("/movies/Heat.mkv");
    }

    [Fact]
    public void The_check_runs_hourly()
    {
        FolderWatcherService.ChangedFileCheckInterval.Should().Be(TimeSpan.FromHours(1));
    }
}
