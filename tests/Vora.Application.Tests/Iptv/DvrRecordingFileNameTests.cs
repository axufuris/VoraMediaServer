using System.Globalization;
using System.Text;
using Vora.Application.FileSystem;
using Vora.Application.Iptv;

namespace Vora.Application.Tests.Iptv;

public sealed class DvrRecordingFileNameTests : IDisposable
{
    private static readonly DateTime Started = new(2026, 12, 1, 18, 30, 5, DateTimeKind.Utc);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vora-dvr-names-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Theory]
    [InlineData("NCIS: Los Angeles", "NCIS： Los Angeles_20261201_183005.ts")]
    [InlineData("Who Wants to Be a Millionaire?", "Who Wants to Be a Millionaire？_20261201_183005.ts")]
    [InlineData("AC/DC Live", "AC／DC Live_20261201_183005.ts")]
    [InlineData("Law & Order (2024)", "Law & Order (2024)_20261201_183005.ts")]
    [InlineData("Con.Air", "Con․Air_20261201_183005.ts")]
    [InlineData("NUL", "NUL__20261201_183005.ts")]
    [InlineData("What If...?", "What If․․.？_20261201_183005.ts")]
    [InlineData("Breaking News.", "Breaking News_20261201_183005.ts")]
    [InlineData("Le Journal de 20h – été", "Le Journal de 20h – été_20261201_183005.ts")]
    public void A_recording_is_named_after_its_title_as_it_reads_and_the_time_it_started(string title, string expected)
    {
        DvrRecordingFileName.For(title, Started).Should().Be(expected);
    }

    [Fact]
    public void Spaces_in_the_title_are_kept()
    {
        DvrRecordingFileName.For("The Great British Bake Off", Started).Should().StartWith("The Great British Bake Off_");
    }

    [Fact]
    public void The_name_reads_back_as_the_title()
    {
        var name = DvrRecordingFileName.For("NCIS: Los Angeles / What If...?", Started);

        SafeFileName.Readable(name).Should().Be("NCIS: Los Angeles / What If...?_20261201_183005.ts");
    }

    [Fact]
    public void A_very_long_title_is_cut_and_the_whole_name_stays_well_inside_the_file_name_limit()
    {
        var title = string.Concat(Enumerable.Repeat("日本語のとても長い番組名 ", 40));

        var name = DvrRecordingFileName.For(title, Started, copy: 12);

        Encoding.UTF8.GetByteCount(name[..name.IndexOf("_20261201", StringComparison.Ordinal)]).Should().BeLessThanOrEqualTo(DvrRecordingFileName.MaxTitleBytes);
        Encoding.UTF8.GetByteCount(name).Should().BeLessThan(200);
        Encoding.UTF8.GetByteCount(Path.ChangeExtension(name, ".logo.txt")).Should().BeLessThan(255);
        name.Should().EndWith("…_20261201_183005 (12).ts");
    }

    [Fact]
    public void The_start_time_is_written_with_gregorian_digits_whatever_the_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("th-TH");

            DvrRecordingFileName.For("News", Started).Should().Be("News_20261201_183005.ts");
            DvrRecordingFileName.For("News", Started, copy: 2).Should().Be("News_20261201_183005 (2).ts");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void A_new_recording_takes_the_plain_name_when_it_is_free()
    {
        var path = DvrRecordingFileName.PickPath(_folder, "News", Started, _ => true);

        path.Should().Be(Path.Combine(_folder, "News_20261201_183005.ts"));
    }

    [Fact]
    public void A_second_recording_of_the_same_title_in_the_same_second_gets_a_name_of_its_own()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllBytes(Path.Combine(_folder, "News_20261201_183005.ts"), [1]);

        var path = DvrRecordingFileName.PickPath(_folder, "News", Started, _ => true);

        path.Should().Be(Path.Combine(_folder, "News_20261201_183005 (2).ts"));
    }

    [Fact]
    public void A_name_already_converted_to_mp4_is_not_used_again()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllBytes(Path.Combine(_folder, "News_20261201_183005.mp4"), [1]);
        File.WriteAllBytes(Path.Combine(_folder, "News_20261201_183005 (2).ts"), [1]);

        var path = DvrRecordingFileName.PickPath(_folder, "News", Started, _ => true);

        path.Should().Be(Path.Combine(_folder, "News_20261201_183005 (3).ts"));
    }

    [Fact]
    public void A_name_another_recording_has_claimed_but_not_yet_written_is_not_used_again()
    {
        var claimed = new HashSet<string>(StringComparer.Ordinal);

        var first = DvrRecordingFileName.PickPath(_folder, "News", Started, claimed.Add);
        var second = DvrRecordingFileName.PickPath(_folder, "News", Started, claimed.Add);
        var other = DvrRecordingFileName.PickPath(_folder, "Sport", Started, claimed.Add);

        first.Should().Be(Path.Combine(_folder, "News_20261201_183005.ts"));
        second.Should().Be(Path.Combine(_folder, "News_20261201_183005 (2).ts"));
        other.Should().Be(Path.Combine(_folder, "Sport_20261201_183005.ts"));
    }
}
