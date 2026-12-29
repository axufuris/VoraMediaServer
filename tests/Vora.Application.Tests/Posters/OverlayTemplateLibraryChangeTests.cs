using Vora.Application.Media;
using Vora.Application.Posters;
using Vora.Application.Posters.Dtos;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Posters;

namespace Vora.Application.Tests.Posters;

public sealed class OverlayTemplateLibraryChangeTests
{
    private const string Layout = """[{"type":"resolution"}]""";

    private readonly IOverlayTemplateRepository _templates = Substitute.For<IOverlayTemplateRepository>();
    private readonly IMediaRepository _media = Substitute.For<IMediaRepository>();
    private readonly ITaskQueueManager _queue = Substitute.For<ITaskQueueManager>();

    private OverlayTemplateManager Manager() => new(_templates, Substitute.For<ISeriesMultiAudioCanvases>(), _media, _queue);

    private OverlayTemplate Stored(Guid? libraryId)
    {
        var template = new OverlayTemplate { Name = "Movies", TargetMediaType = "Movie", TargetLibraryId = libraryId, ConfigurationJson = Layout };
        _templates.GetTemplateByIdAsync(template.Id).Returns(template);
        return template;
    }

    private static OverlayTemplateDto Moved(OverlayTemplate template, Guid? libraryId) => new()
    {
        Name = template.Name,
        TargetMediaType = template.TargetMediaType,
        TargetLibraryId = libraryId,
        ConfigurationJson = template.ConfigurationJson,
    };

    [Fact]
    public async Task Moving_a_template_to_another_library_sends_both_libraries_posters_back_and_queues_both_passes()
    {
        var from = Guid.NewGuid();
        var to = Guid.NewGuid();
        var template = Stored(from);

        await Manager().UpdateTemplateAsync(template.Id, Moved(template, to));

        await _media.Received(1).MarkOverlaysStaleAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2 && ids.Contains(from) && ids.Contains(to)));
        _queue.Received(1).QueueGenerateLibraryPosterOverlays(from);
        _queue.Received(1).QueueGenerateLibraryPosterOverlays(to);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Moving_a_template_to_or_from_every_library_sends_every_poster_back(bool toEveryLibrary)
    {
        var library = Guid.NewGuid();
        var template = Stored(toEveryLibrary ? library : Guid.Empty);

        await Manager().UpdateTemplateAsync(template.Id, Moved(template, toEveryLibrary ? Guid.Empty : library));

        await _media.Received(1).MarkOverlaysStaleAsync(null);
        _queue.Received(1).QueueGenerateLibraryPosterOverlays(Guid.Empty);
        _queue.Received(1).QueueGenerateLibraryPosterOverlays(Arg.Any<Guid>());
    }

    [Fact]
    public async Task Editing_a_template_in_place_sends_no_poster_back()
    {
        var library = Guid.NewGuid();
        var template = Stored(library);

        await Manager().UpdateTemplateAsync(template.Id, Moved(template, library));

        await _media.DidNotReceiveWithAnyArgs().MarkOverlaysStaleAsync(default);
        _queue.DidNotReceiveWithAnyArgs().QueueGenerateLibraryPosterOverlays(default);
    }

    [Fact]
    public async Task Deleting_a_librarys_own_template_sends_that_librarys_posters_back()
    {
        var library = Guid.NewGuid();
        var template = Stored(library);

        await Manager().DeleteTemplateAsync(template.Id);

        await _media.Received(1).MarkOverlaysStaleAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { library })));
        _queue.Received(1).QueueGenerateLibraryPosterOverlays(library);
    }

    [Fact]
    public async Task Deleting_a_template_kept_for_every_library_leaves_the_revert_to_the_next_pass()
    {
        var template = Stored(Guid.Empty);

        await Manager().DeleteTemplateAsync(template.Id);

        await _media.DidNotReceiveWithAnyArgs().MarkOverlaysStaleAsync(default);
    }
}
