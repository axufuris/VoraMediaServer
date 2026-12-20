using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Iptv;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Enums;
using Vora.Infrastructure.Transcoding;
using Vora.Infrastructure.Workers;

namespace Vora.Infrastructure.Tests.Workers;

public sealed class DvrPostProcessingFinishTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-dvr-finish-" + Guid.NewGuid().ToString("N"));
    private readonly IIptvRepository _repo = Substitute.For<IIptvRepository>();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly DvrPostProcessingWorker _worker = new(
        Substitute.For<IServiceScopeFactory>(),
        Substitute.For<IHardwareCapabilityService>(),
        Substitute.For<IEncodeSlots>(),
        new DvrEncodes(),
        new DvrConversions(),
        NullLogger<DvrPostProcessingWorker>.Instance);

    public DvrPostProcessingFinishTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    private IptvRecordingSession Recording(string originalPath)
    {
        var session = new IptvRecordingSession
        {
            Title = "News",
            Status = IptvRecordingSessionStatus.Completed,
            OutputFilePath = originalPath,
        };
        _repo.GetSessionByIdAsync(session.Id).Returns(session);
        return session;
    }

    private string Converted()
    {
        var path = Path.Combine(_root, "News_20261201_183005.mp4");
        File.WriteAllBytes(path, [0, 0, 0, 24]);
        return path;
    }

    [Fact]
    public async Task A_conversion_is_kept_when_the_original_recording_cannot_be_deleted()
    {
        var original = Path.Combine(_root, "News_20261201_183005.ts");
        Directory.CreateDirectory(original);
        var converted = Converted();
        var session = Recording(original);

        await _worker.FinishConvertedRecordingAsync(session, original, converted, _repo, _notifier, CancellationToken.None);

        await _repo.Received(1).UpdateSessionAsync(Arg.Is<IptvRecordingSession>(s =>
            s.Id == session.Id && s.OutputFilePath == converted && s.Status == IptvRecordingSessionStatus.Completed));
        await _repo.DidNotReceive().UpdateSessionStatusAsync(session.Id, IptvRecordingSessionStatus.Completed, Arg.Any<string?>(), Arg.Any<string?>());
    }

    [Fact]
    public async Task A_converted_recording_replaces_the_original()
    {
        var original = Path.Combine(_root, "News_20261201_183005.ts");
        await File.WriteAllBytesAsync(original, [0x47], TestContext.Current.CancellationToken);
        var converted = Converted();
        var session = Recording(original);

        await _worker.FinishConvertedRecordingAsync(session, original, converted, _repo, _notifier, CancellationToken.None);

        File.Exists(original).Should().BeFalse();
        await _repo.Received(1).UpdateSessionAsync(Arg.Is<IptvRecordingSession>(s => s.OutputFilePath == converted));
    }

    [Fact]
    public async Task Commercial_detection_leaves_a_comskip_ini_kept_in_the_recordings_folder_alone()
    {
        var userIni = Path.Combine(_root, "comskip.ini");
        await File.WriteAllTextAsync(userIni, "detect_method=111\n", TestContext.Current.CancellationToken);
        var original = Path.Combine(_root, "News_20261201_183005.ts");
        await File.WriteAllBytesAsync(original, [0x47], TestContext.Current.CancellationToken);
        var converted = Converted();

        await _worker.FinishConvertedRecordingAsync(Recording(original), original, converted, _repo, _notifier, CancellationToken.None);

        (await File.ReadAllTextAsync(userIni, TestContext.Current.CancellationToken)).Should().Be("detect_method=111\n");
        Directory.GetFiles(_root, "*.ini").Should().Equal(userIni);
    }

    [Fact]
    public async Task A_recording_deleted_during_commercial_detection_is_not_written_back()
    {
        var original = Path.Combine(_root, "News_20261201_183005.ts");
        await File.WriteAllBytesAsync(original, [0x47], TestContext.Current.CancellationToken);
        var converted = Converted();
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        var finishing = () => _worker.FinishConvertedRecordingAsync(Recording(original), original, converted, _repo, _notifier, stop.Token);

        await finishing.Should().ThrowAsync<OperationCanceledException>();
        await _repo.DidNotReceive().UpdateSessionAsync(Arg.Any<IptvRecordingSession>());
    }

    [Fact]
    public async Task A_recording_a_restart_cut_short_mid_conversion_is_converted_again()
    {
        var original = Path.Combine(_root, "News_20261201_183005.ts");
        await File.WriteAllBytesAsync(original, [0x47], TestContext.Current.CancellationToken);
        var partial = Converted();
        var session = Recording(original);
        session.Status = IptvRecordingSessionStatus.PostProcessing;

        await _worker.ResumeInterruptedAsync(session, _repo);

        File.Exists(partial).Should().BeFalse();
        File.Exists(original).Should().BeTrue();
        await _repo.Received(1).UpdateSessionStatusAsync(session.Id, IptvRecordingSessionStatus.Completed, Arg.Any<string?>(), Arg.Any<string?>());
    }

    [Fact]
    public async Task A_recording_a_restart_cut_short_during_commercial_detection_keeps_its_conversion()
    {
        var original = Path.Combine(_root, "News_20261201_183005.ts");
        var converted = Converted();
        var session = Recording(original);
        session.Status = IptvRecordingSessionStatus.DetectingCommercials;

        await _worker.ResumeInterruptedAsync(session, _repo);

        File.Exists(converted).Should().BeTrue();
        await _repo.Received(1).UpdateSessionAsync(Arg.Is<IptvRecordingSession>(s =>
            s.OutputFilePath == converted && s.Status == IptvRecordingSessionStatus.Completed));
    }

    [Fact]
    public void Comskip_reads_an_ini_named_after_the_recording()
    {
        var video = Path.Combine(_root, "News_20261201_183005.mp4");

        var start = DvrPostProcessingWorker.ComskipStartInfo(video);

        start.ArgumentList.Should().Equal("--quiet", "--ini=" + Path.Combine(_root, "News_20261201_183005.comskip.ini"), video);
        start.WorkingDirectory.Should().Be(_root);
    }

    [Fact]
    public void Edl_times_are_read_with_a_decimal_point_whatever_the_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

            DvrPostProcessingWorker.MarkersFromEdl(["0.00\t62.53\t0", "1234.10\t1415.62\t0"])
                .Should().Be("""[{"start":0,"end":62.53},{"start":1234.1,"end":1415.62}]""");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
