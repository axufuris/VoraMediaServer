using NSubstitute;
using Vora.Application.Downloads.Copies;
using Vora.Application.Settings;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Streaming;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Downloads;

public sealed class OfflineCopyTests : IDisposable
{
    private static readonly DateTime Now = new(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly string _folder = Directory.CreateTempSubdirectory("vora-copies-").FullName;
    private readonly IOfflineCopyRepository _copies = Substitute.For<IOfflineCopyRepository>();
    private readonly IOfflineCopyFiles _files = Substitute.For<IOfflineCopyFiles>();
    private readonly ServerSetting _settings = new();
    private readonly OfflineCopyProgress _progress = new();
    private readonly OfflineCopyManager _manager;

    public OfflineCopyTests()
    {
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(_settings);
        var clock = Substitute.For<TimeProvider>();
        clock.GetUtcNow().Returns(new DateTimeOffset(Now));
        _files.PathOf(Arg.Any<Guid>()).Returns(call => Path.Combine(_folder, call.Arg<Guid>() + ".mp4"));
        _copies.AddAsync(default!, Token).ReturnsForAnyArgs(call => call.Arg<OfflineCopy>());
        _copies.RequestAsync(default, default, default, Token).ReturnsForAnyArgs(Guid.NewGuid());
        _manager = new OfflineCopyManager(_copies, _files, _progress, settings, clock);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static MediaPart Part(int width, int height, long gigabytes, string? hdr = null, double hours = 2)
    {
        var part = new MediaPart { Id = Guid.NewGuid(), FilePath = "/m/film.mkv", FileSizeBytes = gigabytes * 1_000_000_000, Duration = TimeSpan.FromHours(hours) };
        part.VideoTracks.Add(new MediaVideoTrack { Codec = "hevc", Width = width, Height = height, HdrType = hdr });
        return part;
    }

    private static MediaAudioTrack Sound(int index, string? language, string? title = null, bool isDefault = false) => new() { StreamIndex = index, Language = language, Title = title, IsDefault = isDefault, Codec = "ac3" };

    private Task<OfflineCopyAnswer> AskAsync(MediaPart part, OfflineQuality quality = OfflineQuality.P1080) =>
        _manager.GetAsync(new OfflineCopyOrder(part, Guid.NewGuid(), quality, "v", Guid.NewGuid(), null), Token);

    [Theory]
    [InlineData(1920, 1080, OfflineQuality.P1080, true)]
    [InlineData(1920, 800, OfflineQuality.P1080, true)]
    [InlineData(1080, 1920, OfflineQuality.P1080, true)]
    [InlineData(3840, 1600, OfflineQuality.P1080, false)]
    [InlineData(1440, 1080, OfflineQuality.P720, false)]
    [InlineData(3840, 2160, OfflineQuality.Original, true)]
    public void A_picture_fits_by_both_its_sides(int width, int height, OfflineQuality quality, bool fits) =>
        OfflineCopyRules.FitsPicture(Part(width, height, 10), quality).Should().Be(fits);

    [Fact]
    public void A_two_hour_film_is_estimated_near_what_the_plan_says()
    {
        var film = Part(3840, 2160, 60);
        film.AudioTracks.Add(Sound(1, "eng"));

        OfflineCopyRules.EstimateBytes(film, OfflineQuality.P1080).Should().BeInRange(5_000_000_000, 8_000_000_000);
        OfflineCopyRules.EstimateBytes(film, OfflineQuality.P720).Should().BeInRange(2_500_000_000, 4_000_000_000);
    }

    [Fact]
    public void The_copy_is_made_from_the_smallest_version_that_is_large_enough_and_not_hdr()
    {
        var (hdr, uhd, hd, small) = (Part(3840, 2160, 60, "HDR10"), Part(3840, 2160, 50), Part(1920, 1080, 30), Part(1280, 720, 5));

        OfflineCopyRules.PickSource([hdr, uhd, hd, small], OfflineQuality.P1080).Should().Be(hd);
        OfflineCopyRules.PickSource([hdr, small], OfflineQuality.P1080).Should().Be(hdr);
        OfflineCopyRules.PickSource([hdr, hd], OfflineQuality.P720).Should().Be(hd);
    }

    [Fact]
    public void One_track_of_each_language_is_kept_without_commentary()
    {
        var film = Part(1920, 1080, 10);
        foreach (var track in new[] { Sound(1, "fre"), Sound(2, "eng", isDefault: true), Sound(3, "eng", "Stereo"), Sound(4, "ger", "Director's Commentary") }) film.AudioTracks.Add(track);

        OfflineCopyRules.Audio(film).Select(a => a.StreamIndex).Should().Equal(2, 1);
    }

    [Theory]
    [InlineData("English", "eng")]
    [InlineData("French", "fra")]
    [InlineData("ger", "deu")]
    [InlineData("pt", "por")]
    [InlineData("Ukrainian", "ukr")]
    [InlineData("Icelandic", "isl")]
    [InlineData("fil", "fil")]
    [InlineData("Director", null)]
    [InlineData(null, null)]
    public void A_language_is_written_as_the_code_an_mp4_holds(string? stored, string? code) =>
        OfflineCopyRules.LanguageCode(stored).Should().Be(code);

    [Fact]
    public async Task A_first_request_starts_a_copy_and_reports_how_far_it_is()
    {
        var answer = await AskAsync(Part(3840, 2160, 60));
        if (answer.Copy is { } copy)
        {
            _progress.Report(copy.Id, 0.5);
            _copies.FindAsync(default, default, default!, Token).ReturnsForAnyArgs(copy);
        }

        answer.IsReady.Should().BeFalse();
        answer.Problem.Should().BeNull();
        answer.Copy?.EstimatedBytes.Should().BePositive();
        (await AskAsync(Part(3840, 2160, 60))).Progress.Should().Be(0.5);
    }

    [Theory]
    [InlineData(true, 50, 2, OfflineCopyManager.SwitchedOff)]
    [InlineData(false, 0, 2, OfflineCopyManager.SwitchedOff)]
    [InlineData(false, 1, 2, OfflineCopyManager.NotEnoughRoom)]
    [InlineData(false, 50, 0, OfflineCopyManager.NoLength)]
    public async Task A_copy_that_could_never_be_made_says_why(bool isOff, int limit, double hours, string problem)
    {
        (_settings.DisableVideoTranscoding, _settings.OfflineCopyLimitGb) = (isOff, limit);

        (await AskAsync(Part(3840, 2160, 60, hours: hours))).Problem.Should().Be(problem);
        await _copies.DidNotReceiveWithAnyArgs().AddAsync(default!, Token);
    }

    [Theory]
    [InlineData(10, "broken", false)]
    [InlineData(90, null, true)]
    public async Task A_copy_that_failed_is_tried_again_after_an_hour(int minutesAgo, string? problem, bool again)
    {
        _copies.FindAsync(default, default, default!, Token).ReturnsForAnyArgs(new OfflineCopy { Status = OfflineCopyStatus.Failed, Problem = "broken", FinishedAt = Now.AddMinutes(-minutesAgo) });

        (await AskAsync(Part(3840, 2160, 60))).Problem.Should().Be(problem);
        await _copies.ReceivedWithAnyArgs(again ? 1 : 0).TryAgainAsync(default, Token);
    }

    [Fact]
    public async Task A_ready_copy_whose_file_is_gone_is_made_again()
    {
        var lost = new OfflineCopy { Status = OfflineCopyStatus.Ready };
        _copies.FindAsync(default, default, default!, Token).ReturnsForAnyArgs(lost);

        (await AskAsync(Part(3840, 2160, 60))).IsReady.Should().BeFalse();
        await _copies.Received(1).RemoveAsync(lost.Id, Arg.Any<CancellationToken>());

        await File.WriteAllTextAsync(_files.PathOf(lost.Id), "x", Token);
        (await AskAsync(Part(3840, 2160, 60))).IsReady.Should().BeTrue();
    }

    private static OfflineCopy Copy(OfflineCopyStatus status, double finishedDaysAgo, params double?[] collectedHoursAgo) => new()
    {
        Id = Guid.NewGuid(),
        Status = status,
        FinishedAt = Now.AddDays(-finishedDaysAgo),
        CreatedAt = Now.AddDays(-finishedDaysAgo),
        Requests = [.. collectedHoursAgo.Select(h => new OfflineCopyRequest { RequestedAt = Now.AddDays(-finishedDaysAgo), CollectedAt = h is { } hours ? Now.AddHours(-hours) : null })]
    };

    [Fact]
    public void A_copy_is_removed_once_everybody_has_it_or_after_seven_days()
    {
        OfflineCopyUpkeep.IsDone(Copy(OfflineCopyStatus.Ready, 1, 2d), Now).Should().BeTrue();
        OfflineCopyUpkeep.IsDone(Copy(OfflineCopyStatus.Ready, 1, 0.5), Now).Should().BeFalse();
        OfflineCopyUpkeep.IsDone(Copy(OfflineCopyStatus.Ready, 1, 2d, null), Now).Should().BeFalse();
        OfflineCopyUpkeep.IsDone(Copy(OfflineCopyStatus.Ready, 8, 2d, null), Now).Should().BeTrue();
        OfflineCopyUpkeep.IsDone(Copy(OfflineCopyStatus.Ready, 1), Now).Should().BeTrue();
        OfflineCopyUpkeep.IsDone(Copy(OfflineCopyStatus.Waiting, 1, [null]), Now).Should().BeFalse();
        OfflineCopyUpkeep.IsDone(Copy(OfflineCopyStatus.Waiting, 8, [null]), Now).Should().BeTrue();
    }

    [Fact]
    public void The_oldest_copy_that_fits_in_the_space_left_is_next()
    {
        var (done, old, young) = (Copy(OfflineCopyStatus.Ready, 3, [null]), Copy(OfflineCopyStatus.Waiting, 2, [null]), Copy(OfflineCopyStatus.Waiting, 1, [null]));
        (done.SizeBytes, old.EstimatedBytes, young.EstimatedBytes) = (40, 20, 10);

        OfflineCopyUpkeep.Next([done, old, young], 100, null, 0).Should().Be(old);
        OfflineCopyUpkeep.Next([done, old, young], 50, null, 0).Should().Be(young);
        OfflineCopyUpkeep.Next([done, old, young], 100, 15, 5).Should().Be(young);
        OfflineCopyUpkeep.Next([done, old, young], 45, null, 0).Should().BeNull();
    }

    [Theory]
    [InlineData(0, 1280, 720, false)]
    [InlineData(90, 720, 1280, true)]
    [InlineData(180, 1280, 720, true)]
    [InlineData(270, 720, 1280, true)]
    public void A_phone_video_stored_on_its_side_gets_an_upright_copy(int rotation, int width, int height, bool turned)
    {
        var part = Part(3840, 2160, 40);
        part.VideoTracks.Single().Rotation = rotation;

        var decision = OfflineCopyRules.Decision(part, OfflineQuality.P720);

        (decision.OutputWidth, decision.OutputHeight, decision.SourceIsTurned).Should().Be((width, height, turned));
    }
}
