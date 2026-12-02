using System.Text;
using Vora.Application.FileSystem;

namespace Vora.Application.Tests.FileSystem;

public class SafeFileNameTests
{
    [Theory]
    [InlineData(':', '：')]
    [InlineData('?', '？')]
    [InlineData('*', '＊')]
    [InlineData('"', '＂')]
    [InlineData('<', '＜')]
    [InlineData('>', '＞')]
    [InlineData('|', '｜')]
    [InlineData('\\', '＼')]
    [InlineData('/', '／')]
    public void A_character_windows_forbids_becomes_its_fullwidth_look_alike(char forbidden, char lookAlike)
    {
        SafeFileName.Make($"a{forbidden}b").Should().Be($"a{lookAlike}b");
    }

    [Fact]
    public void The_look_alikes_read_back_as_the_original_text()
    {
        const string original = "Season 1: \"Pilot\" <draft> | what? *final* a\\b c/d";

        var safe = SafeFileName.Make(original);

        safe.Should().NotContainAny(":", "?", "*", "\"", "<", ">", "|", "\\", "/");
        safe.Normalize(NormalizationForm.FormKC).Should().Be(original);
    }

    [Fact]
    public void Control_characters_are_removed()
    {
        SafeFileName.Make("a\u0000b\tc\nd\u001fe\u007f").Should().Be("abcde\u007f");
        SafeFileName.Make("\u0001\u0002").Should().Be("_");
    }

    [Theory]
    [InlineData("name.", "name")]
    [InlineData("name . . ", "name")]
    [InlineData(" name", " name")]
    [InlineData(". . .", "_")]
    [InlineData("  ", "_")]
    [InlineData("", "_")]
    [InlineData(null, "_")]
    public void Trailing_dots_and_spaces_are_trimmed_and_nothing_left_is_an_underscore(string? name, string expected)
    {
        SafeFileName.Make(name).Should().Be(expected);
    }

    [Theory]
    [InlineData("a..b", "a․.b")]
    [InlineData("What If...?", "What If․․.？")]
    [InlineData("a....b", "a․․․.b")]
    [InlineData("..", "․")]
    [InlineData("...", "․․")]
    [InlineData("abc..", "abc․")]
    [InlineData("a.\u0001.b", "a․.b")]
    [InlineData("CON..txt", "CON․.txt")]
    [InlineData("a.b.c", "a.b.c")]
    public void A_dot_followed_by_another_dot_becomes_a_one_dot_leader(string name, string expected)
    {
        SafeFileName.Make(name).Should().Be(expected);
    }

    [Theory]
    [InlineData("a..b")]
    [InlineData("..")]
    [InlineData("What If...?")]
    [InlineData("..\\..\\evil.dll")]
    [InlineData("../../evil.dll")]
    [InlineData("a.\u0000.b")]
    public void A_safe_name_never_holds_two_dots_in_a_row_and_resolves_inside_its_folder(string name)
    {
        var root = Path.Combine(Path.GetTempPath(), "vora-safe-name");

        var safe = SafeFileName.Make(name);

        safe.Should().NotContain("..");
        SafePathResolver.ResolveContainedFilePath(root, safe).Should().Be(Path.Combine(Path.GetFullPath(root), safe));
    }

    [Theory]
    [InlineData("Con.Air", "Con․Air")]
    [InlineData("NUL", "NUL_")]
    [InlineData("nul", "nul_")]
    [InlineData("com1.txt", "com1․txt")]
    [InlineData("LPT9", "LPT9_")]
    [InlineData("AUX .tar.gz", "AUX ․tar.gz")]
    [InlineData("PRN.", "PRN_")]
    [InlineData("CONSOLE", "CONSOLE")]
    [InlineData("COM0", "COM0")]
    [InlineData("Icon.png", "Icon.png")]
    public void A_windows_device_name_is_changed_without_changing_how_it_reads(string name, string expected)
    {
        SafeFileName.Make(name).Should().Be(expected);
    }

    [Fact]
    public void Con_air_keeps_its_look()
    {
        SafeFileName.Make("Con.Air").Normalize(NormalizationForm.FormKC).Should().Be("Con.Air");
    }

    [Fact]
    public void A_long_name_is_cut_to_the_byte_limit_between_characters_and_ends_in_an_ellipsis()
    {
        var name = string.Concat(Enumerable.Repeat("é", 150));

        var safe = SafeFileName.Make(name);

        Encoding.UTF8.GetByteCount(safe).Should().BeLessThanOrEqualTo(SafeFileName.DefaultMaxUtf8Bytes);
        safe.Should().Be(string.Concat(Enumerable.Repeat("é", 98)) + "…");
    }

    [Fact]
    public void An_emoji_at_the_cut_is_left_out_whole()
    {
        var name = new string('a', 195) + "🎬🎬";

        var safe = SafeFileName.Make(name);

        safe.Should().Be(new string('a', 195) + "…");
        safe.Any(char.IsSurrogate).Should().BeFalse();
    }

    [Fact]
    public void An_emoji_that_fits_is_kept_whole()
    {
        var name = new string('a', 190) + "🎬" + new string('b', 20);

        var safe = SafeFileName.Make(name);

        safe.Should().Be(new string('a', 190) + "🎬bbb…");
        Encoding.UTF8.GetByteCount(safe).Should().Be(200);
    }

    [Fact]
    public void The_byte_limit_can_be_chosen()
    {
        SafeFileName.Make("abcdefghij", 8).Should().Be("abcde…");
        SafeFileName.Make("abcdefgh", 8).Should().Be("abcdefgh");
    }

    [Fact]
    public void A_lone_surrogate_becomes_the_replacement_character()
    {
        SafeFileName.Make("a\uD83Cb\uDFACc").Should().Be("a�b�c");
    }

    [Theory]
    [InlineData("my backup: 2026/11/30 <final>.zip")]
    [InlineData("Con.Air")]
    [InlineData("NUL")]
    [InlineData("CON..txt")]
    [InlineData("CON.AUX.txt")]
    [InlineData("name. . ")]
    [InlineData("...")]
    [InlineData("What If...?")]
    [InlineData("a....b..")]
    [InlineData("Sauvegarde été 日本語 🎬")]
    public void Making_a_safe_name_twice_changes_nothing(string name)
    {
        var once = SafeFileName.Make(name);

        SafeFileName.Make(once).Should().Be(once);
    }

    [Fact]
    public void Making_a_cut_name_twice_changes_nothing()
    {
        foreach (var name in new[]
        {
            string.Concat(Enumerable.Repeat("é", 150)),
            new string('a', 195) + "🎬🎬",
            "CON." + new string('x', 300),
            new string('.', 50) + new string('y', 300) + " . ",
            string.Concat(Enumerable.Repeat("日本語:", 80)),
            "a\u0000b\uD83C",
            new string('z', 198) + "🎬" + "\uDFAC"
        })
        {
            var once = SafeFileName.Make(name);

            SafeFileName.Make(once).Should().Be(once);
            Encoding.UTF8.GetByteCount(once).Should().BeLessThanOrEqualTo(SafeFileName.DefaultMaxUtf8Bytes);
        }
    }

    [Theory]
    [InlineData("NCIS: Los Angeles")]
    [InlineData("What If...?")]
    [InlineData("a..b")]
    [InlineData("<Tom & Jerry> | \"Cats\" / Mice * 2")]
    [InlineData("Con.Air")]
    [InlineData("aux")]
    public void A_safe_name_reads_back_as_the_text_that_was_typed(string typed)
    {
        var safe = SafeFileName.Make(typed);

        SafeFileName.Readable(safe).Should().Be(typed == "aux" ? "aux_" : typed);
    }
}
