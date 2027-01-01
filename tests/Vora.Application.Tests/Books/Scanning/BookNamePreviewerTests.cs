using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Books.Scanning;
using Vora.Application.Libraries.Requests;
using Vora.Application.Libraries.ViewModels;
using Vora.Application.Settings;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Books.Scanning;

public sealed class BookNamePreviewerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vora-names-").FullName;
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();

    public BookNamePreviewerTests() => _settings.GetSettingsAsync().Returns(new ServerSetting { ScanIgnoredFolders = ["Waiting"] });

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Add(params string[] files)
    {
        foreach (var file in files)
        {
            var path = Path.Combine(_root, file.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? _root);
            File.WriteAllText(path, string.Empty);
        }
    }

    private Task<BookNamePreviewVM> PreviewAsync(LibraryType type, string? pattern = null, List<string>? exclude = null) =>
        new BookNamePreviewer(_settings, NullLogger<BookNamePreviewer>.Instance).PreviewAsync(
            new PreviewBookFileNamesRequest { Type = type, FolderPaths = [_root], ScannerRegex = pattern, ExcludeFilters = exclude }, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Ebooks_are_read_from_their_folders_and_names()
    {
        Add("Ada Example/The Lantern/Ada Example - [Night Roads 02] - The Lantern.epub", "stray.epub", "cover.jpg", "Waiting/Ben Sample/Later/later.epub");

        var preview = await PreviewAsync(LibraryType.EBook);

        preview.TitlesFound.Should().Be(2);
        preview.TitleOnly.Should().Be(1);
        preview.AutomaticReadsDifferently.Should().BeNull();
        preview.Files[0].Should().BeEquivalentTo(new { Path = "stray.epub", Outcome = BookNameOutcome.TitleOnly });
        preview.Files[1].Should().BeEquivalentTo(new { Outcome = BookNameOutcome.Automatic, Title = "The Lantern", Author = "Ada Example", Series = "Night Roads", Number = "2" });
    }

    [Fact]
    public async Task An_audiobook_in_many_files_is_one_title()
    {
        Add("Ada Example/The Lantern - Cora Voice/01.mp3", "Ada Example/The Lantern - Cora Voice/02.mp3");

        var preview = await PreviewAsync(LibraryType.Audiobook);

        preview.Files.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Title = "The Lantern", Author = "Ada Example", Narrator = "Cora Voice" });
    }

    [Fact]
    public async Task A_pattern_says_what_it_read_and_what_automatic_would_change()
    {
        Add("Harbor Watch/2016 no 007.cbz", "Harbor Watch/Harbor Watch #008.cbz");

        var preview = await PreviewAsync(LibraryType.Comic, @"^(?<Series>[^/]+)/(?<Year>\d{4}) no (?<Issue>\d+)$");

        preview.Should().BeEquivalentTo(new { ReadByPattern = 1, ReadAutomatically = 1, TitleOnly = 0, AutomaticReadsDifferently = 1 });
        preview.Files.Should().ContainEquivalentOf(new { Outcome = BookNameOutcome.Pattern, Title = "Harbor Watch #7", Year = 2016 });
    }

    [Fact]
    public async Task A_broken_pattern_is_named_and_the_files_are_read_automatically()
    {
        Add("Harbor Watch/Harbor Watch #008.cbz");

        var preview = await PreviewAsync(LibraryType.Comic, "(?<Series>");

        preview.PatternProblem.Should().NotBeNull();
        preview.ReadAutomatically.Should().Be(1);
    }

    [Fact]
    public async Task A_folder_that_is_left_out_is_not_checked()
    {
        Add("Kept/Harbor Watch #1.cbz", "Left/Harbor Watch #2.cbz");

        (await PreviewAsync(LibraryType.Comic, exclude: [Path.Combine(_root, "Left")])).TitlesFound.Should().Be(1);
    }

    [Fact]
    public async Task Other_libraries_have_no_book_names()
    {
        var check = () => PreviewAsync(LibraryType.Movie);

        await check.Should().ThrowAsync<ArgumentException>();
    }
}
