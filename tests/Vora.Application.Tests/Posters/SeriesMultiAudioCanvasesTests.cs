using Microsoft.Extensions.Caching.Memory;
using Vora.Application.Posters;
using Vora.Domain.Entities.Posters;

namespace Vora.Application.Tests.Posters;

public sealed class SeriesMultiAudioCanvasesTests
{
    private readonly IOverlayTemplateRepository _templates = Substitute.For<IOverlayTemplateRepository>();
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());

    private static List<OverlayTemplate> SeasonsDrawingTheTag() =>
        [new() { TargetMediaType = "Season", ConfigurationJson = """[{"type":"multi_audio"}]""" }];

    [Fact]
    public async Task A_read_that_began_before_a_template_edit_does_not_put_the_old_templates_back()
    {
        var oldRead = new TaskCompletionSource<List<OverlayTemplate>>();
        _templates.GetAllTemplatesAsync().Returns(oldRead.Task, Task.FromResult(SeasonsDrawingTheTag()));
        var reader = new SeriesMultiAudioCanvases(_templates, _cache);

        var stale = reader.AnyAsync();
        new SeriesMultiAudioCanvases(_templates, _cache).Forget();
        oldRead.SetResult([]);

        (await stale).Should().BeFalse();
        (await reader.AnyAsync()).Should().BeTrue();
        (await new SeriesMultiAudioCanvases(_templates, _cache).AnyAsync()).Should().BeTrue();
    }
}
