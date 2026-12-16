using System.Text;
using Vora.Transcoding;

namespace Vora.Infrastructure.Tests.Transcoding;

public sealed class PlaylistFileTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vora-playlist-" + Guid.NewGuid().ToString("N"));

    public PlaylistFileTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_playlist_held_for_a_moment_while_ffmpeg_replaces_it_is_read_once_it_is_free()
    {
        var path = Path.Combine(_folder, "index.m3u8");
        await File.WriteAllTextAsync(path, "#EXTM3U\n#EXT-X-ENDLIST\n", Ct);
        var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        _ = Task.Delay(PlaylistFile.Pause * 2, Ct).ContinueWith(_ => held.Dispose(), Ct, TaskContinuationOptions.None, TaskScheduler.Default);

        var bytes = await PlaylistFile.ReadAsync(path, Ct);

        Encoding.UTF8.GetString(bytes ?? []).Should().Contain("#EXT-X-ENDLIST");
    }

    [Fact]
    public async Task Reading_does_not_stop_ffmpeg_writing_or_replacing_the_playlist()
    {
        var path = Path.Combine(_folder, "index.m3u8");
        var next = Path.Combine(_folder, "index.m3u8.tmp");
        await File.WriteAllTextAsync(path, "#EXTM3U\n", Ct);
        await File.WriteAllTextAsync(next, "#EXTM3U\n#EXT-X-ENDLIST\n", Ct);

        var read = await PlaylistFile.ReadAsync(path, Ct);
        await using (var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            writer.Length.Should().Be(read?.Length);
        }
        File.Move(next, path, overwrite: true);

        (await File.ReadAllTextAsync(path, Ct)).Should().Contain("#EXT-X-ENDLIST");
    }

    [Fact]
    public async Task A_playlist_that_is_gone_reads_as_nothing()
    {
        (await PlaylistFile.ReadAsync(Path.Combine(_folder, "missing.m3u8"), Ct)).Should().BeNull();
        (await PlaylistFile.ReadAsync(Path.Combine(_folder, "gone", "index.m3u8"), Ct)).Should().BeNull();
    }
}
