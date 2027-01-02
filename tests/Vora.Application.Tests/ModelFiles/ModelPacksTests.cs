using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Comics.Text;
using Vora.Application.ModelFiles;
using Vora.Application.Voices;

namespace Vora.Application.Tests.ModelFiles;

public sealed class ModelPacksTests : IAsyncLifetime
{
    private static readonly ModelPack Pack = new("test", "test-files",
    [
        new("a.bin", 300, "aa", new Uri("https://models.example/a.bin")),
        new("b.bin", 100, "bb", new Uri("https://models.example/b.bin"))
    ]);

    private readonly string _folder = Directory.CreateTempSubdirectory("vora-packs-").FullName;
    private readonly Store _store = new();
    private readonly List<string> _ready = [];
    private readonly ModelPacks _packs;

    public ModelPacksTests() => _packs = new ModelPacks([Pack], _folder, _store, NullLogger<ModelPacks>.Instance, pack => _ready.Add(pack.Id));

    private ModelPackVM State => _packs.List().Single();

    public async ValueTask InitializeAsync() => await _packs.StartAsync(TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        await _packs.StopAsync(CancellationToken.None);
        _packs.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private static async Task UntilAsync(Func<bool> isTrue)
    {
        for (var i = 0; i < 500 && !isTrue(); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        isTrue().Should().BeTrue();
    }

    [Fact]
    public async Task Downloads_every_file_once_and_says_how_far_it_is()
    {
        State.Should().Match<ModelPackVM>(pack => !pack.IsReady && !pack.HasFiles && pack.Progress == null && pack.SizeBytes == 400);

        _packs.Download("test").Should().BeTrue();
        _packs.Download("test").Should().BeTrue();
        _store.Half.Release();
        await UntilAsync(() => State.Progress == 0.375);
        _packs.Remove("test").Should().Be(ModelPackRemoval.Downloading);

        _store.Rest.Release();
        await UntilAsync(() => State.Progress == null);
        State.Should().Match<ModelPackVM>(pack => pack.IsReady && pack.HasFiles && pack.Error == null);
        _store.Asked.Should().Equal("a.bin", "b.bin");
        await UntilAsync(() => _ready.Count == 1);
        _packs.PathOf(Pack, Pack.Files[1]).Should().Be(Path.Combine(_folder, "test-files", "b.bin"));

        _packs.Remove("test").Should().Be(ModelPackRemoval.Removed);
        State.Should().Match<ModelPackVM>(pack => !pack.IsReady && !pack.HasFiles);
    }

    [Fact]
    public async Task Keeps_the_reason_of_a_failed_download_and_can_try_again()
    {
        _store.Half.Release(2);
        _store.Rest.Release(2);
        _store.Failure = new ModelFileException("No way through.");
        _packs.Download("test");
        await UntilAsync(() => State.Error == "No way through.");
        State.Progress.Should().BeNull();

        _store.Failure = null;
        _packs.Download("test");
        await UntilAsync(() => State.IsReady && State.Progress == null);
        State.Error.Should().BeNull();
    }

    [Fact]
    public void Knows_only_its_own_packs()
    {
        _packs.Download("other").Should().BeFalse();
        _packs.Remove("other").Should().Be(ModelPackRemoval.NotFound);
    }

    [Fact]
    public void Every_shipped_pack_is_pinned()
    {
        ModelPack[] shipped = [ComicTextModelFolder.Pack, VoiceCatalog.Pack];

        shipped.Select(pack => pack.FolderName).Should().OnlyHaveUniqueItems();
        shipped.SelectMany(pack => pack.Files).Should().OnlyContain(file =>
            file.Sha256.Length == 64 && file.SizeBytes > 0 && file.Address.Scheme == "https" && !file.Address.AbsolutePath.Contains("/main/"));
        VoiceCatalog.Pack.Files.Should().HaveCount(VoiceCatalog.All.Count + 1);
    }

    private sealed class Store : IModelFileStore
    {
        public SemaphoreSlim Half { get; } = new(0);
        public SemaphoreSlim Rest { get; } = new(0);
        public Exception? Failure { get; set; }
        public List<string> Asked { get; } = [];

        public bool IsReady(ModelFile file, string folder) => File.Exists(Path.Combine(folder, file.FileName));

        public bool Remove(ModelFile file, string folder)
        {
            File.Delete(Path.Combine(folder, file.FileName));
            return true;
        }

        public async Task<string> GetAsync(ModelFile model, string folder, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
        {
            if (model.FileName == "a.bin")
            {
                await Half.WaitAsync(cancellationToken);
                progress?.Report(0.5);
                await Rest.WaitAsync(cancellationToken);
            }
            if (Failure != null) throw Failure;
            Asked.Add(model.FileName);
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, model.FileName);
            await File.WriteAllTextAsync(path, "x", cancellationToken);
            return path;
        }
    }
}
