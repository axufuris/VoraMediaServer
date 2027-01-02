using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Vora.Application.Books.Reading;
using Vora.Application.Comics;
using Vora.Application.Downloads;
using Vora.Application.Downloads.Copies;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Users.AccessHours;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Podcasts;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Streaming;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Downloads;

public sealed class OfflineManagerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vora-offline-").FullName;
    private readonly IOfflineRepository _offline = Substitute.For<IOfflineRepository>();
    private readonly IEbookOpener _opener = Substitute.For<IEbookOpener>();
    private readonly IOfflinePackages _packages = Substitute.For<IOfflinePackages>();
    private readonly IAudioTranscodeService _audio = Substitute.For<IAudioTranscodeService>();
    private readonly IOfflineCopyManager _copies = Substitute.For<IOfflineCopyManager>();
    private readonly IProfileHours _hours = Substitute.For<IProfileHours>();
    private readonly ServerSetting _settings = new();
    private readonly OfflineManager _manager;
    private readonly Guid _profile = Guid.NewGuid();
    private readonly Guid _id = Guid.NewGuid();

    public OfflineManagerTests()
    {
        _settings.TranscoderTempDirectory = _folder;
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(_settings);
        _offline.GetPartsAsync([], Token).ReturnsForAnyArgs([]);
        _offline.GetOpenableIdsAsync([], MediaAccessFilter.Everything, Token).ReturnsForAnyArgs([]);
        _offline.LoadAsync([], MediaAccessFilter.Everything, Token).ReturnsForAnyArgs([]);
        _offline.GetEpisodesAsync([], Token).ReturnsForAnyArgs([]);
        _offline.GetRecordingsAsync([], Token).ReturnsForAnyArgs([]);
        _offline.GetDeviceAsync(default!, Token).ReturnsForAnyArgs((ClientDevice?)null);
        _copies.GetAsync(default!, Token).ReturnsForAnyArgs(new OfflineCopyAnswer(null, Guid.Empty, null, OfflineCopyManager.SwitchedOff));
        _copies.WhyNotAsync(default!, default).ReturnsForAnyArgs(OfflineCopyManager.SwitchedOff);
        var signer = new StreamingTokenSigner(Options.Create(new Application.Auth.JwtOptions { SecretKey = new string('k', 64) }), NullLogger<StreamingTokenSigner>.Instance);
        _manager = new OfflineManager(_offline, Substitute.For<IComicRepository>(), _opener, _packages, _copies, _audio, Substitute.For<ISubtitleExtractionService>(), signer, settings, _hours);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private OfflineViewer Viewer(OfflineQuality best = OfflineQuality.Original, bool isAdmin = false) => new(_profile, "phone", MediaAccessFilter.Everything, isAdmin, best);

    private string Save(string name, int bytes = 10)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    private MediaPart Part(string name, int number = 0, int seconds = 60, int? width = null)
    {
        var part = new MediaPart { FilePath = Save(name), FileSizeBytes = 10, PartNumber = number, Duration = TimeSpan.FromSeconds(seconds) };
        if (width is { } w) part.VideoTracks.Add(new MediaVideoTrack { Width = w, Height = w * 9 / 16, Codec = "h264" });
        return part;
    }

    private void Has(MediaItem item, params MediaPart[] parts)
    {
        item.Id = _id;
        foreach (var part in parts) item.MediaParts.Add(part);
        _offline.LoadAsync([], MediaAccessFilter.Everything, Token).ReturnsForAnyArgs([item]);
    }

    private async Task<OfflineTitleVM> PrepareAsync(OfflineViewer? viewer = null, OfflineKind kind = OfflineKind.Media, List<string>? formats = null, OfflineQuality quality = OfflineQuality.Original, bool onlyChoices = false) =>
        (await _manager.PrepareAsync(viewer ?? Viewer(), new OfflinePrepareRequest { Items = [new OfflinePrepareItem { Id = _id, Kind = kind, Quality = quality }], AudioFormats = formats, OnlyChoices = onlyChoices }, Token)).Items.Should().ContainSingle().Subject;

    private async Task<OfflineCheckVM> CheckAsync(string? key, params OfflineCheckItem[] items) =>
        await _manager.CheckAsync(Viewer(), true, new OfflineCheckRequest { DeviceKey = key, Items = [.. items] }, Token);

    [Theory]
    [InlineData(null, "stored", false)]
    [InlineData("stored", "stored", false)]
    [InlineData("other", "stored", true)]
    [InlineData("other", null, true)]
    public async Task A_device_whose_key_no_longer_fits_removes_everything(string? sent, string? stored, bool removes)
    {
        var device = new ClientDevice { OfflineKey = stored };
        _offline.GetDeviceAsync("phone", Arg.Any<CancellationToken>()).Returns(device);

        var answer = await CheckAsync(sent);

        answer.RemoveAll.Should().Be(removes);
        answer.DeviceKey.Should().NotBeNullOrEmpty();
        if (stored != null) answer.DeviceKey.Should().Be(stored);
        await _offline.Received(stored == null ? 1 : 0).SetOfflineKeyAsync(device.Id, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(30, 2592000L)]
    [InlineData(0, null)]
    public async Task The_check_says_how_long_downloads_open_without_the_server(int days, long? seconds)
    {
        _settings.OfflineDays = days;

        (await CheckAsync(null)).ValidForSeconds.Should().Be(seconds);
    }

    [Theory]
    [InlineData(30, 30)]
    [InlineData(0, 90)]
    [InlineData(365, 90)]
    public async Task The_check_sends_the_allowed_hours_for_the_time_without_the_server(int days, int asked)
    {
        _settings.OfflineDays = days;
        var times = new[] { new OpenTime(DateTime.UnixEpoch, DateTime.UnixEpoch.AddHours(2)) };
        _hours.OpenTimes(_profile, asked).Returns(times);

        (await CheckAsync(null)).OpenTimes.Should().Equal(times);
    }

    [Fact]
    public async Task A_profile_without_hours_gets_none_in_the_check()
    {
        _hours.OpenTimes(default, default).ReturnsForAnyArgs((IReadOnlyList<OpenTime>?)null);

        (await CheckAsync(null)).OpenTimes.Should().BeNull();
    }

    [Fact]
    public async Task Each_saved_title_gets_its_own_state()
    {
        var (fine, hidden, gone, newer) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var part = new OfflinePart(Guid.NewGuid(), 10);
        _offline.GetPartsAsync([], Token).ReturnsForAnyArgs(new Dictionary<Guid, List<OfflinePart>> { [fine] = [part], [hidden] = [part], [newer] = [part] });
        _offline.GetOpenableIdsAsync([], MediaAccessFilter.Everything, Token).ReturnsForAnyArgs([fine, newer]);
        var version = OfflineVersions.Of(part);

        var answer = await CheckAsync(null, new[] { fine, hidden, gone, newer }.Select(id => new OfflineCheckItem { Id = id, Version = id == newer ? "before" : version }).ToArray());

        answer.Items.Select(i => i.State).Should().Equal(OfflineItemState.Ok, OfflineItemState.NotAllowed, OfflineItemState.Gone, OfflineItemState.Newer);
    }

    [Fact]
    public async Task An_audiobook_keeps_its_parts_in_order_on_one_timeline_and_its_version_checks_out()
    {
        var (second, first) = (Part("2.mp3", 2, 30), Part("1.mp3", 1, 60));
        Has(new Book { Title = "B", Format = BookFormat.Audiobook }, second, first);

        var title = await PrepareAsync(formats: ["mp3"]);

        title.Status.Should().Be(OfflineStatus.Ready);
        title.Type.Should().Be("Audiobook");
        title.TotalBytes.Should().Be(20);
        title.Files.Where(f => f.Role == OfflineFileRole.Audio).Select(f => (f.PartIndex, f.StartSeconds, f.DurationSeconds)).Should().Equal((0, 0d, 60d), (1, 60d, 30d));
        OfflineVersions.IsCurrent(title.Version, [new OfflinePart(second.Id, 10), new OfflinePart(first.Id, 10)]).Should().BeTrue();
        var opened = await _manager.OpenFileAsync(title.Files[0].Url.Split('/')[^1], Token);
        opened.Should().BeNull("the part's path comes from the database, which knows none here");
    }

    [Fact]
    public async Task Audio_the_app_cannot_play_is_converted_first()
    {
        var part = Part("song.flac");
        Has(new Track { Title = "T" }, part);
        var converted = new TaskCompletionSource<string?>();
        _audio.GetTranscodedFileAsync(part.Id, part.FilePath, default, default!, default!, Token).ReturnsForAnyArgs(converted.Task);
        converted.SetResult(Save("song.mp3", 4));

        var title = await PrepareAsync(formats: ["mp3"]);

        title.Status.Should().Be(OfflineStatus.Ready);
        title.TotalBytes.Should().Be(4);
        title.Files[0].Name.Should().Be("part-000.mp3");
        title.Files[0].ContentType.Should().Be("audio/mpeg");
    }

    [Fact]
    public async Task Asking_only_for_the_choices_orders_no_copy()
    {
        Has(new Movie { Title = "M" }, Part("uhd.mkv", width: 3840));
        _copies.WhyNotAsync(default!, default).ReturnsForAnyArgs((string?)null);

        var title = await PrepareAsync(Viewer(OfflineQuality.P1080), onlyChoices: true);

        title.Status.Should().Be(OfflineStatus.Choices);
        title.Choices.Select(c => c.Quality).Should().Equal(OfflineQuality.P1080, OfflineQuality.P720);
        title.Files.Should().BeEmpty();
        await _copies.DidNotReceiveWithAnyArgs().GetAsync(default!, Token);
    }

    [Fact]
    public async Task Asking_only_for_the_choices_says_when_there_are_none()
    {
        Has(new Movie { Title = "M" }, Part("uhd.mkv", width: 3840));

        var title = await PrepareAsync(Viewer(OfflineQuality.P1080), onlyChoices: true);

        title.Status.Should().Be(OfflineStatus.NotPossible);
        title.Problem.Should().Be(OfflineCopyManager.SwitchedOff);
    }

    [Fact]
    public async Task Asking_only_for_the_choices_converts_no_song()
    {
        Has(new Track { Title = "T" }, Part("song.flac"));

        var title = await PrepareAsync(formats: ["mp3"], onlyChoices: true);

        title.Status.Should().Be(OfflineStatus.Choices);
        title.Choices.Should().BeEmpty();
        await _audio.DidNotReceiveWithAnyArgs().GetTranscodedFileAsync(default, default!, default, default!, default!, Token);
    }

    [Theory]
    [InlineData("alac", "mp3,m4a", "part-000.mp3")]
    [InlineData("alac", "mp3,m4a,alac", "part-000.m4a")]
    [InlineData("alac", null, "part-000.m4a")]
    [InlineData("aac", "mp3,m4a", "part-000.m4a")]
    public async Task Apple_lossless_is_sent_as_it_is_only_to_an_app_that_plays_it(string codec, string? formats, string name)
    {
        _audio.GetTranscodedFileAsync(default, default!, default, default!, default!, Token).ReturnsForAnyArgs(Save("made.mp3"));
        Has(new Track { Title = "T", AudioCodec = codec }, Part("song.m4a"));

        var song = await PrepareAsync(formats: formats?.Split(',').ToList());

        song.Files[0].Name.Should().Be(name);
    }

    [Fact]
    public async Task An_audiobook_in_apple_lossless_is_converted_too()
    {
        _audio.GetTranscodedFileAsync(default, default!, default, default!, default!, Token).ReturnsForAnyArgs(Save("made.mp3"));
        var part = Part("book.m4b");
        part.AudioTracks.Add(new MediaAudioTrack { Codec = "alac" });
        Has(new Book { Title = "B", Format = BookFormat.Audiobook }, part);

        (await PrepareAsync(formats: ["m4b"])).Files[0].Name.Should().Be("part-000.mp3");
    }

    [Fact]
    public async Task Audio_that_cannot_be_converted_is_not_possible()
    {
        Has(new Track { Title = "T" }, Part("song.flac"));
        _audio.GetTranscodedFileAsync(default, default!, default, default!, default!, Token).ReturnsForAnyArgs((string?)null);

        var title = await PrepareAsync(formats: ["mp3"]);

        title.Status.Should().Be(OfflineStatus.NotPossible);
        title.Files.Should().BeEmpty();
    }

    [Theory]
    [InlineData(OfflineQuality.Original, OfflineQuality.Original, "uhd.mkv")]
    [InlineData(OfflineQuality.Original, OfflineQuality.P1080, "hd.mp4")]
    [InlineData(OfflineQuality.P1080, OfflineQuality.Original, "hd.mp4")]
    [InlineData(OfflineQuality.P720, OfflineQuality.Original, null)]
    public async Task A_film_is_saved_in_the_best_version_the_account_and_the_person_allow(OfflineQuality asked, OfflineQuality best, string? file)
    {
        Has(new Movie { Title = "M" }, Part("uhd.mkv", width: 3840), Part("hd.mp4", width: 1920));

        var title = await PrepareAsync(Viewer(best), quality: asked);

        title.Status.Should().Be(file == null ? OfflineStatus.NotPossible : OfflineStatus.Ready);
        title.Problem.Should().Be(file == null ? OfflineCopyManager.SwitchedOff : null);
        title.Files.Where(f => f.Role == OfflineFileRole.Video).Select(f => Path.GetExtension(f.Name)).Should().Equal(file == null ? [] : [Path.GetExtension(file)]);
    }

    private MediaPart Big(int width = 3840)
    {
        var part = Part("big.mkv", seconds: 7200, width: width);
        part.FileSizeBytes = 50_000_000_000;
        return part;
    }

    [Fact]
    public async Task A_film_too_large_for_the_account_is_made_smaller()
    {
        var part = Big();
        Has(new Movie { Title = "M" }, part);
        _copies.WhyNotAsync(default!, default).ReturnsForAnyArgs((string?)null);
        _copies.GetAsync(default!, Token).ReturnsForAnyArgs(new OfflineCopyAnswer(new OfflineCopy { SourceVersion = "v", EstimatedBytes = 7_000 }, Guid.NewGuid(), 0.25, null));

        var title = await PrepareAsync(Viewer(OfflineQuality.P1080));

        title.Status.Should().Be(OfflineStatus.Preparing);
        title.Progress.Should().Be(0.25);
        title.TotalBytes.Should().Be(7_000);
        title.IsEstimate.Should().BeTrue();
        title.RetryAfterSeconds.Should().BePositive();
        title.Choices.Select(c => c.Quality).Should().Equal(OfflineQuality.P1080, OfflineQuality.P720);
        await _copies.Received(1).GetAsync(Arg.Is<OfflineCopyOrder>(o => o.Part == part && o.Quality == OfflineQuality.P1080 && o.ProfileId == _profile), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_finished_copy_opens_with_its_request_and_brings_the_subtitles_inside_the_file()
    {
        var part = Big();
        part.SubtitleTracks.Add(new MediaSubtitleTrack { Id = Guid.NewGuid(), StreamIndex = 2, Codec = "subrip", Language = "eng" });
        part.SubtitleTracks.Add(new MediaSubtitleTrack { Id = Guid.NewGuid(), StreamIndex = 3, Codec = "hdmv_pgs_subtitle", Language = "eng" });
        Has(new Movie { Title = "M" }, part);
        var copy = new OfflineCopy { SourceVersion = "v", Status = OfflineCopyStatus.Ready, SizeBytes = 42 };
        var request = Guid.NewGuid();
        _copies.GetAsync(default!, Token).ReturnsForAnyArgs(new OfflineCopyAnswer(copy, request, null, null));
        _copies.FindAsync(default, default, default!, Token).ReturnsForAnyArgs(copy);
        _copies.WhyNotAsync(default!, default).ReturnsForAnyArgs((string?)null);
        _copies.OpenAsync(copy.Id, Arg.Any<CancellationToken>()).Returns(Save("made.mp4"));

        var title = await PrepareAsync(quality: OfflineQuality.P720);

        title.Status.Should().Be(OfflineStatus.Ready);
        title.Version.Should().Be("v");
        title.Choices.Should().Contain(c => c.Quality == OfflineQuality.P720 && c.SizeBytes == 42 && !c.IsEstimate);
        title.Files.Where(f => f.Role == OfflineFileRole.Subtitle).Should().ContainSingle().Which.Name.Should().EndWith(".vtt");
        var video = title.Files.Should().ContainSingle(f => f.Role == OfflineFileRole.Video).Subject;
        video.Name.Should().Be("video.mp4");
        video.SizeBytes.Should().Be(42);
        var opened = await _manager.OpenFileAsync(video.Url.Split('/')[^1], Token);
        opened?.Copy.Should().Be(new OfflineCopyPick(copy.Id, request));
    }

    [Fact]
    public async Task The_largest_allowed_file_is_saved_when_no_smaller_copy_can_be_made()
    {
        Has(new Movie { Title = "M" }, Big(1920));

        (await PrepareAsync(quality: OfflineQuality.P1080)).Status.Should().Be(OfflineStatus.Ready);
    }

    [Fact]
    public async Task An_ebook_being_packed_is_preparing()
    {
        var part = Part("a.epub");
        Has(new Book { Title = "B", Format = BookFormat.EBook }, part);
        _opener.FindReadableFileAsync(_id, Arg.Any<CancellationToken>()).Returns(new EbookOpening(part.Id, null));
        _packages.GetAsync(default!, default!, default, Token).ReturnsForAnyArgs(OfflinePackageAnswer.Working);

        var title = await PrepareAsync();

        title.Status.Should().Be(OfflineStatus.Preparing);
        title.RetryAfterSeconds.Should().BePositive();
        title.TotalBytes.Should().Be(10);
    }

    [Fact]
    public async Task A_book_with_only_a_pdf_to_read_is_saved_as_pages()
    {
        var pdf = Part("b.pdf", 2);
        Has(new Book { Title = "B", Format = BookFormat.EBook }, Part("a.epub", 1), pdf);
        _opener.FindReadableFileAsync(_id, Arg.Any<CancellationToken>()).Returns(new EbookOpening(null, "It is damaged."));
        _packages.GetAsync(default!, default!, default, Token).ReturnsForAnyArgs(new OfflinePackageAnswer(new OfflinePackage("b-1.zip", 20), null));

        var title = await PrepareAsync();

        title.Files.Should().ContainSingle(f => f.Role == OfflineFileRole.Package).Which.Name.Should().Be("pages.zip");
        title.Version.Should().Be(OfflineVersions.Of(new OfflinePart(pdf.Id, 10)));
    }

    [Theory]
    [InlineData(true, false, OfflineStatus.Ready)]
    [InlineData(false, true, OfflineStatus.Ready)]
    [InlineData(false, false, OfflineStatus.NotFound)]
    public async Task A_recording_belongs_to_the_profile_that_made_it(bool isOwner, bool isAdmin, OfflineStatus status)
    {
        _offline.GetRecordingsAsync([], Token).ReturnsForAnyArgs([new OfflineRecording(_id, isOwner ? _profile : Guid.NewGuid(), "News", Save("news.mp4"), 10)]);

        (await PrepareAsync(Viewer(isAdmin: isAdmin), OfflineKind.Recording)).Status.Should().Be(status);
    }

    [Fact]
    public async Task A_recording_and_a_podcast_open_from_their_addresses()
    {
        var path = Save("news.mp4");
        _offline.GetRecordingsAsync([], Token).ReturnsForAnyArgs([new OfflineRecording(_id, _profile, "News", path, 10)]);
        _offline.GetEpisodesAsync([], Token).ReturnsForAnyArgs([new PodcastEpisode { Id = _id, ExternalGuid = "1", Title = "1", AudioUrl = "https://cdn.example/1.mp3", Show = new PodcastShow { FeedUrl = "f", Title = "S" } }]);

        var recording = await PrepareAsync(kind: OfflineKind.Recording);
        var episode = await PrepareAsync(kind: OfflineKind.PodcastEpisode);

        (await _manager.OpenFileAsync(recording.Files[0].Url.Split('/')[^1], Token))?.Path.Should().Be(path);
        (await _manager.OpenFileAsync("made-up", Token)).Should().BeNull();
        episode.Files[0].Url.Should().Be("https://cdn.example/1.mp3");
    }

    [Fact]
    public async Task A_title_the_profile_cannot_open_is_not_found() => (await PrepareAsync()).Status.Should().Be(OfflineStatus.NotFound);
}
