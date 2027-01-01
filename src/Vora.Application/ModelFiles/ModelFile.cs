namespace Vora.Application.ModelFiles;

public record ModelFile(string FileName, long SizeBytes, string Sha256, Uri Address);

public sealed record ModelPack(string Id, string FolderName, IReadOnlyList<ModelFile> Files)
{
    public long SizeBytes { get; } = Files.Sum(file => file.SizeBytes);
}
