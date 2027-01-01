using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Streaming;
using Vora.Application.Voices;

namespace Vora.Application.Tests.Voices;

public sealed class VoiceManagerTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"vora-voices-{Guid.NewGuid():N}");
    private readonly ISpeechEngine _engine = Substitute.For<ISpeechEngine>();
    private readonly IVoiceFiles _files = Substitute.For<IVoiceFiles>();
    private readonly IVoiceEncoder _encoder = Substitute.For<IVoiceEncoder>();
    private readonly IStreamingTokenSigner _signer = Substitute.For<IStreamingTokenSigner>();
    private readonly IWordSounder _sounder = Substitute.For<IWordSounder>();
    private readonly VoiceManager _voices;

    public VoiceManagerTests()
    {
        _files.AreReady.Returns(true);
        _files.GetAsync(Arg.Any<Voice>(), Arg.Any<CancellationToken>()).Returns(new VoiceFiles("speaker", "voice"));
        _engine.CanSay(Arg.Any<char>()).Returns(true);
        _engine.SpeakAsync(Arg.Any<string>(), Arg.Any<double>(), Arg.Any<VoiceFiles>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var sounds = call.Arg<string>();
            return new SpokenSounds(new float[sounds.Length * 2400], Enumerable.Range(0, sounds.Length + 1).Select(at => at * 0.1).ToList());
        });
        _encoder.ToMp3Async(Arg.Any<float[]>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([1, 2, 3]);
        _sounder.SoundOutAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new Dictionary<string, string>());
        _signer.Sign(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<TimeSpan>()).Returns(call => call.ArgAt<string>(1));
        _voices = new VoiceManager(_files, _engine, new Pronouncer(_sounder), _encoder, new VoiceClipCache(_folder, 1_000_000, NullLogger<VoiceClipCache>.Instance), _signer);
    }

    public void Dispose()
    {
        _voices.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task SpeaksATextOnceAndKeepsTheClip()
    {
        var first = await _voices.SpeakAsync("Ring the bell.", null, 1, TestContext.Current.CancellationToken);
        var again = await _voices.SpeakAsync("Ring the bell.", null, 1, TestContext.Current.CancellationToken);

        first.Spoken!.Words.Select(word => word.Start).Should().Equal(0, 5, 9);
        first.Spoken.Words.Should().BeInAscendingOrder(word => word.From);
        again.Spoken!.Words.Should().Equal(first.Spoken.Words);
        await _engine.ReceivedWithAnyArgs(1).SpeakAsync(default!, default, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task SpeaksALongTextInPartsWithWordsInTheRightPlace()
    {
        var text = string.Concat(Enumerable.Repeat("The bell rang over the harbor, and nobody came. ", 20));

        var spoken = (await _voices.SpeakAsync(text, "george", 1, TestContext.Current.CancellationToken)).Spoken!;

        spoken.Words.Should().HaveCount(180).And.BeInAscendingOrder(word => word.From);
        spoken.Words.Chunk(9).Should().OnlyContain(sentence => text.Substring(sentence[1].Start, sentence[1].Length) == "bell");
        spoken.Words[^1].To.Should().BeLessThanOrEqualTo(spoken.Seconds);
    }

    [Theory]
    [InlineData(" ", null, 1, SpeechProblem.NothingToSay)]
    [InlineData("...", null, 1, SpeechProblem.NothingToSay)]
    [InlineData("Bell", "nobody", 1, SpeechProblem.UnknownVoice)]
    [InlineData("Bell", null, 3, SpeechProblem.BadSpeed)]
    [InlineData("Bell", null, double.NaN, SpeechProblem.BadSpeed)]
    public async Task SaysWhatIsWrong(string text, string? voice, double speed, SpeechProblem expected) =>
        (await _voices.SpeakAsync(text, voice, speed, TestContext.Current.CancellationToken)).Problem.Should().Be(expected);

    [Fact]
    public async Task SpeaksOneTextAtATimeAndTurnsRequestsAwayWhenTooManyWait()
    {
        var hold = new TaskCompletionSource<SpokenSounds>();
        _engine.SpeakAsync(Arg.Any<string>(), Arg.Any<double>(), Arg.Any<VoiceFiles>(), Arg.Any<CancellationToken>()).Returns(hold.Task);

        var asked = Enumerable.Range(0, VoiceManager.MostWaiting + 2).Select(number => _voices.SpeakAsync($"Bell {number}", null, 1, TestContext.Current.CancellationToken)).ToList();

        (await asked[^1]).Problem.Should().Be(SpeechProblem.Busy);
        await _engine.ReceivedWithAnyArgs(1).SpeakAsync(default!, default, default!, TestContext.Current.CancellationToken);
        hold.SetResult(new SpokenSounds(new float[100], Enumerable.Range(0, 100).Select(at => at * 0.001).ToList()));
        (await Task.WhenAll(asked.SkipLast(1))).Should().OnlyContain(answer => answer.Problem == null);
    }

    [Fact]
    public async Task SaysWhenTheVoicesAreNotThere()
    {
        _files.AreReady.Returns(false);

        (await _voices.SpeakAsync("Bell", null, 1, TestContext.Current.CancellationToken)).Problem.Should().Be(SpeechProblem.NotReady);
    }

    [Theory]
    [InlineData("../../../../etc/passwd/0123456789")]
    [InlineData("abc")]
    public void OnlyOpensItsOwnClips(string name)
    {
        _signer.TryVerify("token", "voice", out Arg.Any<string>()!).Returns(call => { call[2] = name; return true; });

        _voices.FindClip("token").Should().BeNull();
    }

    [Fact]
    public void ThrowsTheOldestClipsAwayWhenItIsFull()
    {
        var cache = new VoiceClipCache(_folder, 5_000, NullLogger<VoiceClipCache>.Instance);
        for (var at = 0; at < 8; at++)
        {
            cache.Add($"clip{at}", new SpokenClip(1, []), new byte[1000]);
            if (cache.FindSound($"clip{at}") is { } path) File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(at - 100));
        }

        cache.Find("clip0").Should().BeNull();
        cache.Find("clip6").Should().NotBeNull();
        new DirectoryInfo(_folder).EnumerateFiles().Sum(file => file.Length).Should().BeLessThanOrEqualTo(5_000);
    }
}
