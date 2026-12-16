namespace Vora.Application.Updates;

public interface IServerUpdateHost
{
    string UpdateLogFolder { get; }

    long FreeBytes(string folder);

    Task<string?> SnapshotDatabaseAsync(string destination, CancellationToken cancellationToken);

    void StartUpdateService();
}
