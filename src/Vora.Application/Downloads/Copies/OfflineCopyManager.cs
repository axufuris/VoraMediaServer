using Vora.Application.Settings;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Streaming;
using Vora.Domain.Enums;

namespace Vora.Application.Downloads.Copies;

public sealed record OfflineCopyOrder(MediaPart Part, Guid MediaItemId, OfflineQuality Quality, string SourceVersion, Guid ProfileId, Guid? ClientDeviceId);

public sealed record OfflineCopyPick(Guid CopyId, Guid RequestId);

public sealed record OfflineCopyAnswer(OfflineCopy? Copy, Guid RequestId, double? Progress, string? Problem)
{
    public bool IsReady => Problem == null && Copy is { Status: OfflineCopyStatus.Ready };
}

public interface IOfflineCopyManager
{
    Task<string?> WhyNotAsync(MediaPart part, OfflineQuality quality);
    Task<OfflineCopyAnswer> GetAsync(OfflineCopyOrder order, CancellationToken cancellationToken = default);
    Task<OfflineCopy?> FindAsync(Guid partId, OfflineQuality quality, string sourceVersion, CancellationToken cancellationToken = default);
    Task<string?> OpenAsync(Guid copyId, CancellationToken cancellationToken = default);
    Task SentAsync(Guid copyId, Guid requestId, bool isWhole, CancellationToken cancellationToken = default);
}

public sealed class OfflineCopyManager(
    IOfflineCopyRepository copies,
    IOfflineCopyFiles files,
    OfflineCopyProgress progress,
    ISystemSettingsRepository settings,
    TimeProvider clock) : IOfflineCopyManager
{
    public const string SwitchedOff = "This server doesn't make smaller copies, and this file is larger than that.";
    public const string NoLength = "A smaller copy can't be made, because the length of this file isn't known.";
    public const string NotEnoughRoom = "A smaller copy of this needs more room than the server sets aside for them.";

    public async Task<string?> WhyNotAsync(MediaPart part, OfflineQuality quality)
    {
        var current = await settings.GetSettingsAsync();
        if (current.DisableVideoTranscoding || current.OfflineCopyLimitGb <= 0) return SwitchedOff;
        if (part.Duration is not { TotalSeconds: > 0 }) return NoLength;
        return OfflineCopyRules.EstimateBytes(part, quality) > LimitBytes(current) ? NotEnoughRoom : null;
    }

    public async Task<OfflineCopyAnswer> GetAsync(OfflineCopyOrder order, CancellationToken cancellationToken = default)
    {
        var copy = await copies.FindAsync(order.Part.Id, order.Quality, order.SourceVersion, cancellationToken);
        if (copy is { Status: OfflineCopyStatus.Ready } && !File.Exists(files.PathOf(copy.Id)))
        {
            await copies.RemoveAsync(copy.Id, cancellationToken);
            copy = null;
        }

        if (copy is not { Status: OfflineCopyStatus.Ready } && await WhyNotAsync(order.Part, order.Quality) is { } problem) return new OfflineCopyAnswer(null, Guid.Empty, null, problem);

        copy ??= await copies.AddAsync(new OfflineCopy
        {
            MediaItemId = order.MediaItemId,
            MediaPartId = order.Part.Id,
            Quality = order.Quality,
            SourceVersion = order.SourceVersion,
            EstimatedBytes = OfflineCopyRules.EstimateBytes(order.Part, order.Quality),
            CreatedAt = clock.GetUtcNow().UtcDateTime
        }, cancellationToken);

        if (copy.Status == OfflineCopyStatus.Failed)
        {
            if (copy.FinishedAt > clock.GetUtcNow().UtcDateTime - OfflineCopyUpkeep.FailureStands) return new OfflineCopyAnswer(copy, Guid.Empty, null, copy.Problem);
            await copies.TryAgainAsync(copy.Id, cancellationToken);
            copy.Status = OfflineCopyStatus.Waiting;
        }

        var requestId = await copies.RequestAsync(copy.Id, order.ProfileId, order.ClientDeviceId, cancellationToken);
        return new OfflineCopyAnswer(copy, requestId, progress.Of(copy.Id), null);
    }

    public Task<OfflineCopy?> FindAsync(Guid partId, OfflineQuality quality, string sourceVersion, CancellationToken cancellationToken = default) =>
        copies.FindAsync(partId, quality, sourceVersion, cancellationToken);

    public async Task<string?> OpenAsync(Guid copyId, CancellationToken cancellationToken = default) =>
        await copies.GetAsync(copyId, cancellationToken) is { Status: OfflineCopyStatus.Ready } && File.Exists(files.PathOf(copyId)) ? files.PathOf(copyId) : null;

    public Task SentAsync(Guid copyId, Guid requestId, bool isWhole, CancellationToken cancellationToken = default) =>
        copies.SentAsync(copyId, requestId, isWhole, clock.GetUtcNow().UtcDateTime, cancellationToken);

    public static long LimitBytes(ServerSetting settings) => settings.OfflineCopyLimitGb * 1_000_000_000L;
}
