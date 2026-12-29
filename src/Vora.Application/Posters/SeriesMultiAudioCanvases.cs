using Microsoft.Extensions.Caching.Memory;
using Vora.Domain.Entities.Posters;

namespace Vora.Application.Posters;

public readonly record struct SeriesCanvases(bool Shows, bool Seasons)
{
    public static readonly SeriesCanvases None = new(false, false);

    public bool Any => Shows || Seasons;

    public static SeriesCanvases InLibrary(IEnumerable<OverlayTemplate> allTemplates, Guid libraryId)
    {
        var inEffect = OverlayLayouts.InEffect(allTemplates, libraryId);
        return new SeriesCanvases(
            OverlayLayouts.DrawnOn(inEffect, OverlayAudioLanguages.ShowCanvas, OverlayAudioLanguages.ElementType),
            OverlayLayouts.DrawnOn(inEffect, OverlayAudioLanguages.SeasonCanvas, OverlayAudioLanguages.ElementType));
    }
}

public interface ISeriesMultiAudioCanvases
{
    Task<SeriesCanvases> InLibraryAsync(Guid libraryId);
    Task<bool> AnyAsync();
    void Forget();
}

public sealed class SeriesMultiAudioCanvases : ISeriesMultiAudioCanvases
{
    private const string CacheKey = "overlay-templates:series-multi-audio";
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);

    private readonly IOverlayTemplateRepository _templates;
    private readonly IMemoryCache _cache;

    public SeriesMultiAudioCanvases(IOverlayTemplateRepository templates, IMemoryCache cache)
    {
        _templates = templates;
        _cache = cache;
    }

    public async Task<SeriesCanvases> InLibraryAsync(Guid libraryId) =>
        SeriesCanvases.InLibrary(await TemplatesAsync(), libraryId);

    public async Task<bool> AnyAsync() =>
        (await TemplatesAsync()).Any(template =>
            (template.TargetMediaType == OverlayAudioLanguages.ShowCanvas || template.TargetMediaType == OverlayAudioLanguages.SeasonCanvas)
            && OverlayLayouts.Draws(template, OverlayAudioLanguages.ElementType));

    public void Forget() => _cache.Remove(CacheKey);

    private async Task<List<OverlayTemplate>> TemplatesAsync() =>
        await _cache.GetOrCreateAsync(CacheKey, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = Lifetime;
            return _templates.GetAllTemplatesAsync();
        }) ?? [];
}
