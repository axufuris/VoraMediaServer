using Vora.Application.Media;
using Vora.Application.Posters.Dtos;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Posters;

namespace Vora.Application.Posters;

public class OverlayTemplateManager : IOverlayTemplateManager
{
    private readonly IOverlayTemplateRepository _repository;
    private readonly ISeriesMultiAudioCanvases _seriesCanvases;
    private readonly IMediaRepository _media;
    private readonly ITaskQueueManager _taskQueue;

    public OverlayTemplateManager(IOverlayTemplateRepository repository, ISeriesMultiAudioCanvases seriesCanvases, IMediaRepository media, ITaskQueueManager taskQueue)
    {
        _repository = repository;
        _seriesCanvases = seriesCanvases;
        _media = media;
        _taskQueue = taskQueue;
    }

    public async Task<IReadOnlyList<OverlayTemplateDto>> GetTemplatesAsync(Guid? libraryId)
    {
        var templates = await _repository.GetTemplatesForLibraryAsync(libraryId ?? Guid.Empty);
        return templates.Select(ToDto).ToList();
    }

    public async Task<OverlayTemplateDto> CreateTemplateAsync(OverlayTemplateDto dto)
    {
        var template = new OverlayTemplate
        {
            Name = string.IsNullOrWhiteSpace(dto.Name) ? $"{dto.TargetMediaType} Template" : dto.Name,
            TargetMediaType = dto.TargetMediaType,
            TargetLibraryId = dto.TargetLibraryId,
            ConfigurationJson = dto.ConfigurationJson,
            UpdatedAt = DateTime.UtcNow
        };

        var before = await _repository.GetAllTemplatesAsync();
        await _repository.AddTemplateAsync(template);
        _seriesCanvases.Forget();
        await RedrawWhereTemplatesChangedAsync(before, [.. before, template], [template.TargetLibraryId]);
        return ToDto(template);
    }

    public async Task<OverlayTemplateDto?> UpdateTemplateAsync(Guid id, OverlayTemplateDto dto)
    {
        var existing = await _repository.GetTemplateByIdAsync(id);
        if (existing == null)
        {
            return null;
        }

        var before = await _repository.GetAllTemplatesAsync();
        var movedFrom = existing.TargetLibraryId;
        existing.Name = string.IsNullOrWhiteSpace(dto.Name) ? existing.Name : dto.Name;
        existing.TargetMediaType = dto.TargetMediaType;
        existing.TargetLibraryId = dto.TargetLibraryId;
        existing.ConfigurationJson = dto.ConfigurationJson;
        existing.UpdatedAt = DateTime.UtcNow;

        await _repository.UpdateTemplateAsync(existing);
        _seriesCanvases.Forget();
        await RedrawWhereTemplatesChangedAsync(before, [.. before.Where(t => t.Id != existing.Id), existing], [movedFrom, existing.TargetLibraryId]);
        return ToDto(existing);
    }

    public async Task DeleteTemplateAsync(Guid id)
    {
        var before = await _repository.GetAllTemplatesAsync();
        var deleted = before.FirstOrDefault(t => t.Id == id);
        await _repository.DeleteTemplateAsync(id);
        _seriesCanvases.Forget();
        if (deleted != null) await RedrawWhereTemplatesChangedAsync(before, [.. before.Where(t => t.Id != id)], [deleted.TargetLibraryId]);
    }

    private async Task RedrawWhereTemplatesChangedAsync(List<OverlayTemplate> before, List<OverlayTemplate> after, IReadOnlyCollection<Guid?> targets)
    {
        var libraries = targets.Any(target => target is not Guid libraryId || libraryId == Guid.Empty)
            ? await _media.GetLibraryIdsAsync()
            : targets.OfType<Guid>().Distinct().ToList();

        foreach (var libraryId in libraries)
        {
            var drawnWith = OverlayLayouts.InEffect(before, libraryId);
            var drawnWithNow = OverlayLayouts.InEffect(after, libraryId);
            var changed = OverlayLayouts.MediaTypes
                .Where(type => OverlayLayouts.For(drawnWith, type)?.Id != OverlayLayouts.For(drawnWithNow, type)?.Id)
                .ToList();
            if (changed.Count == 0) continue;

            await _media.MarkOverlaysStaleAsync(libraryId, changed);
            _taskQueue.QueueGenerateLibraryPosterOverlays(libraryId);
        }
    }

    private static OverlayTemplateDto ToDto(OverlayTemplate template) => new()
    {
        Id = template.Id,
        Name = template.Name,
        TargetMediaType = template.TargetMediaType,
        TargetLibraryId = template.TargetLibraryId,
        ConfigurationJson = template.ConfigurationJson
    };
}
