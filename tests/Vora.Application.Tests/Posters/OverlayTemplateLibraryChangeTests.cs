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
    private readonly List<OverlayTemplate> _stored = [];
    private readonly Guid _first = Guid.NewGuid();
    private readonly Guid _second = Guid.NewGuid();

    public OverlayTemplateLibraryChangeTests()
    {
        _templates.GetAllTemplatesAsync().Returns(_ => _stored.Select(Copy).ToList());
        _media.GetVideoLibraryIdsAsync().Returns([_first, _second]);
    }

    private OverlayTemplateManager Manager() => new(_templates, Substitute.For<ISeriesMultiAudioCanvases>(), _media, _queue);

    private OverlayTemplate Stored(string mediaType, Guid? libraryId)
    {
        var template = new OverlayTemplate { Name = mediaType, TargetMediaType = mediaType, TargetLibraryId = libraryId, ConfigurationJson = Layout };
        _stored.Add(template);
        _templates.GetTemplateByIdAsync(template.Id).Returns(_ => Copy(template));
        return template;
    }

    private static OverlayTemplate Copy(OverlayTemplate template) => new()
    {
        Id = template.Id,
        Name = template.Name,
        TargetMediaType = template.TargetMediaType,
        TargetLibraryId = template.TargetLibraryId,
        ConfigurationJson = template.ConfigurationJson,
        UpdatedAt = template.UpdatedAt,
    };

    private static OverlayTemplateDto Moved(OverlayTemplate template, Guid? libraryId) => new()
    {
        Name = template.Name,
        TargetMediaType = template.TargetMediaType,
        TargetLibraryId = libraryId,
        ConfigurationJson = template.ConfigurationJson,
    };

    private static IReadOnlyCollection<string> Types(params string[] types) =>
        Arg.Is<IReadOnlyCollection<string>>(given => given.Order().SequenceEqual(types.Order()));

    [Fact]
    public async Task Moving_a_template_to_another_library_sends_both_libraries_posters_of_its_type_back_and_queues_both_passes()
    {
        var template = Stored("Movie", _first);

        await Manager().UpdateTemplateAsync(template.Id, Moved(template, _second));

        await _media.Received(1).MarkOverlaysStaleAsync(_first, Types("Movie"));
        await _media.Received(1).MarkOverlaysStaleAsync(_second, Types("Movie"));
        _queue.Received(1).QueueGenerateLibraryPosterOverlays(_first);
        _queue.Received(1).QueueGenerateLibraryPosterOverlays(_second);
    }

    [Fact]
    public async Task A_move_sends_back_only_the_types_whose_template_changed()
    {
        var movies = Stored("Movie", _first);
        Stored("TvShow", _first);
        Stored("Episode", _second);

        await Manager().UpdateTemplateAsync(movies.Id, Moved(movies, _second));

        await _media.Received(1).MarkOverlaysStaleAsync(_first, Types("Movie"));
        await _media.Received(1).MarkOverlaysStaleAsync(_second, Types("Movie"));
    }

    [Fact]
    public async Task Moving_a_template_to_every_library_sends_back_only_the_libraries_it_newly_draws()
    {
        var template = Stored("Movie", _first);

        await Manager().UpdateTemplateAsync(template.Id, Moved(template, null));

        await _media.Received(1).MarkOverlaysStaleAsync(_second, Types("Movie"));
        await _media.DidNotReceive().MarkOverlaysStaleAsync(_first, Arg.Any<IReadOnlyCollection<string>>());
        _queue.Received(1).QueueGenerateLibraryPosterOverlays(_second);
        _queue.DidNotReceive().QueueGenerateLibraryPosterOverlays(_first);
        _queue.DidNotReceive().QueueGenerateLibraryPosterOverlays(Guid.Empty);
    }

    [Fact]
    public async Task Moving_a_template_from_every_library_to_one_sends_the_others_posters_back()
    {
        var template = Stored("Movie", null);

        await Manager().UpdateTemplateAsync(template.Id, Moved(template, _first));

        await _media.Received(1).MarkOverlaysStaleAsync(_second, Types("Movie"));
        await _media.DidNotReceive().MarkOverlaysStaleAsync(_first, Arg.Any<IReadOnlyCollection<string>>());
    }

    [Fact]
    public async Task Editing_a_template_in_place_sends_no_poster_back()
    {
        var template = Stored("Movie", _first);

        await Manager().UpdateTemplateAsync(template.Id, Moved(template, _first));

        await _media.DidNotReceive().MarkOverlaysStaleAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<string>>());
        _queue.DidNotReceiveWithAnyArgs().QueueGenerateLibraryPosterOverlays(default);
    }

    [Fact]
    public async Task Deleting_a_librarys_own_template_sends_that_librarys_posters_back()
    {
        var template = Stored("Movie", _first);

        await Manager().DeleteTemplateAsync(template.Id);

        await _media.Received(1).MarkOverlaysStaleAsync(_first, Types("Movie"));
        _queue.Received(1).QueueGenerateLibraryPosterOverlays(_first);
    }

    [Fact]
    public async Task Deleting_a_template_for_every_library_redraws_with_the_default_of_the_same_type()
    {
        var everyLibrary = Stored("Movie", null);
        Stored("Movie", Guid.Empty);

        await Manager().DeleteTemplateAsync(everyLibrary.Id);

        await _media.Received(1).MarkOverlaysStaleAsync(_first, Types("Movie"));
        await _media.Received(1).MarkOverlaysStaleAsync(_second, Types("Movie"));
        _queue.Received(1).QueueGenerateLibraryPosterOverlays(_first);
        _queue.Received(1).QueueGenerateLibraryPosterOverlays(_second);
    }

    [Fact]
    public async Task Deleting_a_default_leaves_a_library_with_templates_of_its_own_alone()
    {
        var fallback = Stored("Movie", Guid.Empty);
        Stored("TvShow", _first);

        await Manager().DeleteTemplateAsync(fallback.Id);

        await _media.DidNotReceive().MarkOverlaysStaleAsync(_first, Arg.Any<IReadOnlyCollection<string>>());
        await _media.Received(1).MarkOverlaysStaleAsync(_second, Types("Movie"));
    }

    [Fact]
    public async Task Creating_a_librarys_own_template_sends_back_what_its_templates_now_change_and_leaves_the_pass_to_the_admin()
    {
        Stored("Movie", Guid.Empty);

        await Manager().CreateTemplateAsync(new OverlayTemplateDto { TargetMediaType = "Season", TargetLibraryId = _first, ConfigurationJson = Layout });

        await _media.Received(1).MarkOverlaysStaleAsync(_first, Types("Movie", "Season"));
        _queue.DidNotReceiveWithAnyArgs().QueueGenerateLibraryPosterOverlays(default);
        await _media.DidNotReceive().MarkOverlaysStaleAsync(_second, Arg.Any<IReadOnlyCollection<string>>());
    }

    [Fact]
    public async Task Copying_a_layout_to_several_canvases_queues_no_pass_of_its_own()
    {
        await Manager().CreateTemplateAsync(new OverlayTemplateDto { TargetMediaType = "Movie", ConfigurationJson = Layout });
        await Manager().CreateTemplateAsync(new OverlayTemplateDto { TargetMediaType = "TvShow", ConfigurationJson = Layout });

        await _media.Received(1).MarkOverlaysStaleAsync(_first, Types("Movie"));
        await _media.Received(1).MarkOverlaysStaleAsync(_first, Types("TvShow"));
        _queue.DidNotReceiveWithAnyArgs().QueueGenerateLibraryPosterOverlays(default);
    }

    [Fact]
    public async Task Editing_a_templates_layout_queues_no_pass_of_its_own()
    {
        var template = Stored("Movie", null);
        var edited = Moved(template, null);
        edited.ConfigurationJson = """[{"type":"content_rating"}]""";

        await Manager().UpdateTemplateAsync(template.Id, edited);

        _queue.DidNotReceiveWithAnyArgs().QueueGenerateLibraryPosterOverlays(default);
    }

    [Fact]
    public async Task Saving_a_default_from_the_editor_counts_as_an_edit_and_queues_no_pass()
    {
        var fallback = Stored("Movie", Guid.Empty);

        await Manager().UpdateTemplateAsync(fallback.Id, Moved(fallback, null));

        _queue.DidNotReceiveWithAnyArgs().QueueGenerateLibraryPosterOverlays(default);
    }

    [Fact]
    public async Task A_library_with_no_video_gets_no_pass_and_nothing_sent_back()
    {
        var music = Guid.NewGuid();
        var template = Stored("Movie", music);

        await Manager().DeleteTemplateAsync(template.Id);

        await _media.DidNotReceive().MarkOverlaysStaleAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<string>>());
        _queue.DidNotReceiveWithAnyArgs().QueueGenerateLibraryPosterOverlays(default);
    }

    [Fact]
    public async Task Deleting_a_template_for_every_library_queues_only_the_libraries_with_video()
    {
        var everyLibrary = Stored("Movie", null);
        Stored("Movie", Guid.Empty);

        await Manager().DeleteTemplateAsync(everyLibrary.Id);

        _queue.Received(2).QueueGenerateLibraryPosterOverlays(Arg.Any<Guid>());
        _queue.DidNotReceive().QueueGenerateLibraryPosterOverlays(Guid.Empty);
    }
}
