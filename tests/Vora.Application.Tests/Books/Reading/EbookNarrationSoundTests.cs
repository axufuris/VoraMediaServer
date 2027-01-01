using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Vora.Application.Books.Reading;
using Vora.Application.Books.Scanning;
using Vora.Application.Tests.Books.Files.Epub;

namespace Vora.Application.Tests.Books.Reading;

public sealed class EbookNarrationSoundTests : IDisposable
{
    private static readonly byte[] Mp3 = [0xFF, 0xFB, 0x90, 0, 1, 2, 3, 4, 5, 6, 7, 8];
    private static readonly byte[] Playlist = "#EXTM3U\n#EXTINF:1,\n/etc/passwd\n"u8.ToArray();

    private readonly string _folder = Directory.CreateTempSubdirectory("vora-narration-").FullName;
    private readonly IAudiobookProbe _probe = Substitute.For<IAudiobookProbe>();
    private readonly EbookNarrationSound _sound;

    public EbookNarrationSoundTests()
    {
        _probe.ReadAsync(default!, default).ReturnsForAnyArgs(new AudiobookFileFacts(10, "mp3", 1, null, []));
        _sound = new EbookNarrationSound(_probe, NullLogger<EbookNarrationSound>.Instance);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private Ebook Book(byte[] soundOne, byte[] soundTwo)
    {
        var path = Path.Combine(_folder, "book.epub");
        File.WriteAllBytes(path, EpubBuilder.Narrated(soundOne, soundTwo).Build());
        return Ebook.Open(path);
    }

    private Task<EbookSound?> GetAsync(Ebook book) => _sound.GetAsync(book, _folder, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Takes_the_sound_out_once_and_keeps_it()
    {
        var book = Book(Mp3, Mp3);

        var sound = await GetAsync(book);
        var again = await GetAsync(book);

        sound!.LengthSeconds.Should().Be(20);
        sound.Files.Should().OnlyContain(file => file.Path.EndsWith(".mp3") && File.Exists(file.Path));
        again!.Files.Should().Equal(sound.Files);
        book.Narration(again.Lengths)![1].Items.Should().Equal(new EbookNarrationItem("one", 11, 12));
        await _probe.ReceivedWithAnyArgs(2).ReadAsync(default!, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Leaves_out_a_file_that_only_says_it_is_sound()
    {
        var book = Book(Playlist, Mp3);

        var sound = await GetAsync(book);

        sound!.Files.Should().ContainSingle();
        book.Narration(sound.Lengths).Should().ContainSingle().Which.Items.Should().Equal(new EbookNarrationItem("one", 1, 2));
    }

    [Fact]
    public async Task Tries_again_when_no_sound_could_be_read()
    {
        _probe.ReadAsync(default!, default).ReturnsForAnyArgs((AudiobookFileFacts?)null, null, new AudiobookFileFacts(10, "mp3", 1, null, []));
        var book = Book(Mp3, Mp3);

        (await GetAsync(book)).Should().BeNull();
        (await GetAsync(book)).Should().NotBeNull();
    }

    [Fact]
    public async Task A_book_without_narration_has_no_sound()
    {
        var path = Path.Combine(_folder, "plain.epub");
        await File.WriteAllBytesAsync(path, new EpubBuilder().Build(), TestContext.Current.CancellationToken);

        (await GetAsync(Ebook.Open(path))).Should().BeNull();
    }

    [Fact]
    public void Knows_a_sound_by_its_first_bytes()
    {
        byte[] tag = [(byte)'I', (byte)'D', (byte)'3', 4, 0, 0, 0, 0, 0, 2, 9, 9];

        Extension(Mp3).Should().Be(".mp3");
        Extension([.. tag, 0, 0, .. Mp3]).Should().Be(".mp3");
        Extension([0xFF, 0xF1, .. Mp3]).Should().Be(".aac");
        Extension([0, 0, 0, 24, .. "ftypM4A "u8]).Should().Be(".m4a");
        Extension([.. "OggS"u8, .. Mp3]).Should().Be(".ogg");
        Extension(Playlist).Should().BeNull();
        Extension([.. tag, .. Playlist]).Should().BeNull();
        Extension([1]).Should().BeNull();
    }

    [Theory]
    [InlineData("narration/index.m3u8", 1d, "index.m3u8")]
    [InlineData("narration/1.5/3.ts", 1.5, "3.ts")]
    [InlineData("narration/fast/3.ts", null, null)]
    [InlineData("narration/1/2/3.ts", null, null)]
    [InlineData("content/a.mp3", null, null)]
    public void Reads_the_speed_from_the_address(string path, double? speed, string? fileName)
    {
        var parsed = EbookNarrationAddresses.Parse(path);

        parsed?.Speed.Should().Be(speed);
        parsed?.FileName.Should().Be(fileName);
        (parsed == null).Should().Be(speed == null);
    }

    private static string? Extension(byte[] content) => NarrationSoundFormat.ExtensionFor(new MemoryStream(content));
}
