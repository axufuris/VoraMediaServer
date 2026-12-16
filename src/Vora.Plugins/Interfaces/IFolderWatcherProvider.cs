namespace Vora.Plugins.Interfaces;

public interface IFolderWatcherProvider : IVoraPlugin
{
    void StartWatching(Guid libraryId, IEnumerable<string> directories, int pollingInterval, Func<string, Task> onFileAdded, Func<string, Task> onFileDeleted);

    void StartWatching(Guid libraryId, IEnumerable<string> directories, int pollingInterval, Func<string, Task> onFileAdded, Func<string, Task> onFileDeleted, Func<Task> onChangesMissed) =>
        StartWatching(libraryId, directories, pollingInterval, onFileAdded, onFileDeleted);
    void StopWatching(Guid libraryId);
    bool IsWatching(Guid libraryId);
}
