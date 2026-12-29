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

        await _repository.AddTemplateAsync(template);
        _seriesCanvases.Forget();
        return ToDto(template);
    }

    public async Task<OverlayTemplateDto?> UpdateTemplateAsync(Guid id, OverlayTemplateDto dto)
    {
        var existing = await _repository.GetTemplateByIdAsync(id);
        if (existing == null)
        {
            return null;
        }

        var movedFrom = existing.TargetLibraryId;
        existing.Name = string.IsNullOrWhiteSpace(dto.Name) ? existing.Name : dto.Name;
        existing.TargetMediaType = dto.TargetMediaType;
        existing.TargetLibraryId = dto.TargetLibraryId;
        existing.ConfigurationJson = dto.ConfigurationJson;
        existing.UpdatedAt = DateTime.UtcNow;

        await _repository.UpdateTemplateAsync(existing);
        _seriesCanvases.Forget();
        if (movedFrom != existing.TargetLibraryId) await RedrawLibrariesAsync([movedFrom, existing.TargetLibraryId]);
        return ToDto(existing);
    }

    public async Task DeleteTemplateAsync(Guid id)
    {
        var library = (await _repository.GetTemplateByIdAsync(id))?.TargetLibraryId;
        await _repository.DeleteTemplateAsync(id);
        _seriesCanvases.Forget();
        if (library is Guid libraryId && libraryId != Guid.Empty) await RedrawLibrariesAsync([libraryId]);
    }

    private async Task RedrawLibrariesAsync(IReadOnlyCollection<Guid?> targets)
    {
        if (targets.Any(target => target is not Guid libraryId || libraryId == Guid.Empty))
        {
            await _media.MarkOverlaysStaleAsync(null);
            _taskQueue.QueueGenerateLibraryPosterOverlays(Guid.Empty);
            return;
        }

        var libraries = targets.OfType<Guid>().Distinct().ToList();
        await _media.MarkOverlaysStaleAsync(libraries);
        foreach (var libraryId in libraries) _taskQueue.QueueGenerateLibraryPosterOverlays(libraryId);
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
