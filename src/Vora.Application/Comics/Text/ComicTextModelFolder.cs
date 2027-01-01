using Vora.Application.ModelFiles;

namespace Vora.Application.Comics.Text;

public sealed class ComicTextModelFolder(IModelPacks packs) : IComicTextModels
{
    private const string Publisher = "https://huggingface.co/PaddlePaddle/";
    private const string FinderRoot = Publisher + "PP-OCRv6_small_det_onnx/resolve/28fe5895c24fd108c19eb3e8479f4ab385fbfc62/";
    private const string ReaderRoot = Publisher + "PP-OCRv6_small_rec_onnx/resolve/b8f84f0b80c529de40b4fbb3544b84fa7233a513/";

    private static readonly ModelFile Finder = new(
        "finder.onnx", 9_880_512, "d73e0058b7a8086bbd57f3d10b8bcd4ff95363f67e06e2762b5e814fe9c9410e", new Uri(FinderRoot + "inference.onnx"));

    private static readonly ModelFile Reader = new(
        "reader.onnx", 21_159_378, "5435fd747c9e0efe15a96d0b378d5bd157e9492ed8fd80edf08f30d02fa24634", new Uri(ReaderRoot + "inference.onnx"));

    private static readonly ModelFile Letters = new(
        "letters.yml", 150_579, "ab078671bb49f06228eadccd34f1bb501e157f7a047095ffb943ba81512c77d1", new Uri(ReaderRoot + "inference.yml"));

    public static readonly ModelPack Pack = new("comic-text", "comic-text", [Finder, Reader, Letters]);

    public bool AreReady => packs.IsReady(Pack);

    public Task<ComicTextModelFiles> GetAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new ComicTextModelFiles(packs.PathOf(Pack, Finder), packs.PathOf(Pack, Reader), packs.PathOf(Pack, Letters)));
}
