namespace Vora.Application.Maintenance;

public interface IDatabaseSizeReader
{
    Task<long> GetSizeBytesAsync(CancellationToken cancellationToken = default);
}
