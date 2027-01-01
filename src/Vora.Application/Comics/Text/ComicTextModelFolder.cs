namespace Vora.Application.Comics.Text;

public sealed class ComicTextModelFolder(string folder) : IComicTextModels
{
    public const string FolderName = "comic-text";

    private readonly ComicTextModelFiles _files = new(Path.Combine(folder, "finder.onnx"), Path.Combine(folder, "reader.onnx"), Path.Combine(folder, "letters.yml"));

    public bool AreReady => File.Exists(_files.Finder) && File.Exists(_files.Reader) && File.Exists(_files.Letters);

    public Task<ComicTextModelFiles> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult(_files);
}
