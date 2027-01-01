using Vora.Application.Books;
using Vora.Application.Books.ReadAlong;
using Vora.Infrastructure.Books;

namespace Vora.Infrastructure.Tests.Books;

public class WhisperSpeechReaderTests
{
    private static readonly SpeechRequest Request = new([new BookFile("a.mp3", 900, "mp3")], 600, 300, "/models/base.bin", SpeechModels.Large, null);

    [Fact]
    public void Turns_one_part_into_the_sound_whisper_takes()
    {
        string.Join(' ', WhisperSpeechReader.SoundArguments("files.txt", 12.5, 610, "sound.wav")).Should()
            .Contain("-copyts -f concat -safe 0 -i files.txt -t 610").And.EndWith("-af atrim=start=12.5,asetpts=PTS-STARTPTS -ac 1 -ar 16000 -c:a pcm_s16le sound.wav");
    }

    [Theory]
    [InlineData(null, "--language auto")]
    [InlineData("de", "--language de")]
    public void Asks_for_word_times_with_the_models_own_preset(string? language, string expected)
    {
        string.Join(' ', WhisperSpeechReader.SpeechArguments(Request with { Language = language }, "sound.wav", "words", 4)).Should()
            .Contain(expected).And.Contain("--dtw large.v3.turbo --no-flash-attn").And.Contain("--threads 4");
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 2)]
    [InlineData(64, 8)]
    public void Leaves_half_the_processor_free(int processors, int expected)
    {
        WhisperSpeechReader.Threads(processors).Should().Be(expected);
    }
}
