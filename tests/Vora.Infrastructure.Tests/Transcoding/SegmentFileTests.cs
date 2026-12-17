using Vora.Transcoding;

namespace Vora.Infrastructure.Tests.Transcoding;

public sealed class SegmentFileTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vora-segment-" + Guid.NewGuid().ToString("N"));

    public SegmentFileTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_segment_another_process_holds_for_a_moment_is_opened_once_it_is_free()
    {
        var path = Path.Combine(_folder, "key_18.ts");
        await File.WriteAllBytesAsync(path, [1, 2, 3, 4], Ct);
        var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        _ = Task.Delay(SegmentFile.Pause * 4, Ct).ContinueWith(_ => held.Dispose(), Ct, TaskContinuationOptions.None, TaskScheduler.Default);

        await using var segment = await SegmentFile.OpenAsync(path, Ct);

        segment.Should().NotBeNull();
        segment!.Length.Should().Be(4);
    }

    [Fact]
    public async Task Serving_a_segment_does_not_stop_the_session_cleanup_deleting_it()
    {
        var path = Path.Combine(_folder, "key_18.ts");
        await File.WriteAllBytesAsync(path, [1, 2, 3, 4], Ct);

        await using (var segment = await SegmentFile.OpenAsync(path, Ct))
        {
            File.Delete(path);
            var bytes = new byte[4];
            await segment!.ReadExactlyAsync(bytes, Ct);
            bytes.Should().Equal(1, 2, 3, 4);
        }

        File.Exists(path).Should().BeFalse();
    }

    [Fact]
    public async Task A_segment_that_is_gone_opens_as_nothing()
    {
        (await SegmentFile.OpenAsync(Path.Combine(_folder, "missing.ts"), Ct)).Should().BeNull();
        (await SegmentFile.OpenAsync(Path.Combine(_folder, "gone", "key_0.ts"), Ct)).Should().BeNull();
    }
}
