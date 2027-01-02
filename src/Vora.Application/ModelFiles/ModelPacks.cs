using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Vora.Application.ModelFiles;

public sealed record ModelPackFileVM(string FileName, long SizeBytes, string Sha256, string Address);

public sealed record ModelPackVM(string Id, long SizeBytes, string Folder, bool IsReady, bool HasFiles, double? Progress, string? Error, IReadOnlyList<ModelPackFileVM> Files);

public enum ModelPackRemoval
{
    Removed = 0,
    NotFound = 1,
    Downloading = 2
}

public interface IModelPacks
{
    bool IsReady(ModelPack pack);
    string PathOf(ModelPack pack, ModelFile file);
    IReadOnlyList<ModelPackVM> List();
    bool Download(string id);
    ModelPackRemoval Remove(string id);
}

public sealed class ModelPacks(IReadOnlyList<ModelPack> packs, string folder, IModelFileStore store, ILogger<ModelPacks> logger, Action<ModelPack>? onReady = null) : BackgroundService, IModelPacks
{
    private readonly Lock _gate = new();
    private readonly Channel<ModelPack> _wanted = Channel.CreateUnbounded<ModelPack>();
    private readonly Dictionary<string, double> _progress = [];
    private readonly Dictionary<string, string> _errors = [];

    public bool IsReady(ModelPack pack) => pack.Files.All(file => store.IsReady(file, FolderOf(pack)));

    public string PathOf(ModelPack pack, ModelFile file) => Path.Combine(FolderOf(pack), file.FileName);

    public IReadOnlyList<ModelPackVM> List()
    {
        lock (_gate)
        {
            return packs.Select(pack => new ModelPackVM(
                pack.Id,
                pack.SizeBytes,
                FolderOf(pack),
                IsReady(pack),
                Directory.Exists(FolderOf(pack)) && Directory.EnumerateFiles(FolderOf(pack)).Any(),
                _progress.TryGetValue(pack.Id, out var done) ? done : null,
                _errors.GetValueOrDefault(pack.Id),
                pack.Files.Select(file => new ModelPackFileVM(file.FileName, file.SizeBytes, file.Sha256, file.Address.ToString())).ToList())).ToList();
        }
    }

    public bool Download(string id)
    {
        if (Find(id) is not { } pack) return false;
        lock (_gate)
        {
            _errors.Remove(id);
            if (_progress.TryAdd(id, 0)) _wanted.Writer.TryWrite(pack);
        }
        return true;
    }

    public ModelPackRemoval Remove(string id)
    {
        if (Find(id) is not { } pack) return ModelPackRemoval.NotFound;
        lock (_gate)
        {
            if (_progress.ContainsKey(id)) return ModelPackRemoval.Downloading;
            _errors.Remove(id);
            foreach (var file in pack.Files) store.Remove(file, FolderOf(pack));
        }
        return ModelPackRemoval.Removed;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var pack in _wanted.Reader.ReadAllAsync(stoppingToken))
        {
            string? error = null;
            try
            {
                await GetAsync(pack, stoppingToken);
            }
            catch (ModelFileException ex)
            {
                logger.LogWarning(ex, "Could not download {Pack}.", pack.Id);
                error = ex.Message;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Could not download {Pack}.", pack.Id);
                error = "The download failed. The server's log says why.";
            }
            lock (_gate)
            {
                _progress.Remove(pack.Id);
                if (error != null) _errors[pack.Id] = error;
            }
            if (error == null) onReady?.Invoke(pack);
        }
    }

    private async Task GetAsync(ModelPack pack, CancellationToken cancellationToken)
    {
        long before = 0;
        foreach (var file in pack.Files)
        {
            var start = before;
            await store.GetAsync(file, FolderOf(pack), new Relay(done => Report(pack, (start + done * file.SizeBytes) / pack.SizeBytes)), cancellationToken);
            before += file.SizeBytes;
            Report(pack, (double)before / pack.SizeBytes);
        }
    }

    private void Report(ModelPack pack, double done)
    {
        lock (_gate) _progress[pack.Id] = done;
    }

    private ModelPack? Find(string id) => packs.FirstOrDefault(pack => pack.Id == id);

    private string FolderOf(ModelPack pack) => Path.Combine(folder, pack.FolderName);

    private sealed class Relay(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
