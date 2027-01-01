using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Vora.Application.Comics;
using Vora.Application.Comics.Panels;
using Vora.Application.Media;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Comics;

public class ComicPageEditorTests
{
    private readonly IComicRepository _comics = Substitute.For<IComicRepository>();
    private readonly IComicPageEditRepository _edits = Substitute.For<IComicPageEditRepository>();
    private readonly Guid _issue = Guid.NewGuid();
    private readonly Guid _file = Guid.NewGuid();
    private readonly ComicPage _page = new(0, "1.png", 300, 400, false);
    private readonly ComicPageEditor _editor;

    public ComicPageEditorTests()
    {
        var reader = Substitute.For<IComicReader>();
        reader.GetPagesAsync("a.cbz", Arg.Any<CancellationToken>()).Returns([_page]);
        _comics.GetFactsAsync(_issue, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(new ComicFacts(_issue, Guid.NewGuid(), 1, ComicDirection.LeftToRight));
        _comics.GetFilesAsync(_issue, Arg.Any<CancellationToken>()).Returns([new ComicFile(_file, "a.cbz")]);
        _editor = new ComicPageEditor(_comics, _edits, reader, NullLogger<ComicPageEditor>.Instance);
    }

    private Task<ComicPageEditOutcome> SaveAsync(List<ComicPanel>? panels, Guid? file = null, int index = 0) =>
        _editor.SavePanelsAsync(_issue, file ?? _file, index, panels, new MediaAccessFilter(), TestContext.Current.CancellationToken);

    [Fact]
    public async Task Panels_are_saved_for_the_picture_they_were_drawn_on()
    {
        List<ComicPanel> panels = [new ComicPanel(0, 0, 0.3, 1), new ComicPanel(0.3, 0, 0.7, 1)];

        (await SaveAsync(panels)).Should().Be(ComicPageEditOutcome.Saved);

        await _edits.Received(1).SavePanelsAsync(_issue, _page, panels, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(-0.1, 0, 0.5, 0.5)]
    [InlineData(0.6, 0, 0.5, 0.5)]
    [InlineData(0, 0.6, 0.5, 0.5)]
    [InlineData(0, 0, 0.001, 0.5)]
    [InlineData(0, double.NaN, 0.5, 0.5)]
    public async Task A_panel_off_the_page_is_refused(double left, double top, double width, double height)
    {
        (await SaveAsync([new ComicPanel(left, top, width, height)])).Should().Be(ComicPageEditOutcome.BadPanels);

        _edits.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task A_credits_page_is_only_kept_when_it_differs_from_what_Vora_finds()
    {
        var token = TestContext.Current.CancellationToken;
        await _editor.SaveCreditsAsync(_issue, _file, 0, true, new MediaAccessFilter(), token);
        await _editor.SaveCreditsAsync(_issue, _file, 0, false, new MediaAccessFilter(), token);

        await _edits.Received(1).SaveCreditsAsync(_issue, _page, true, Arg.Any<CancellationToken>());
        await _edits.Received(1).SaveCreditsAsync(_issue, _page, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_unknown_file_or_page_is_not_found()
    {
        (await SaveAsync([], file: Guid.NewGuid())).Should().Be(ComicPageEditOutcome.NotFound);
        (await SaveAsync([], index: 7)).Should().Be(ComicPageEditOutcome.NotFound);
    }
}
