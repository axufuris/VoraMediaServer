using Vora.Application.ModelFiles;

namespace Vora.Application.Books.ReadAlong;

public sealed record SpeechModel(string Id, string FileName, long SizeBytes, string Sha256, string TimingPreset)
    : ModelFile(FileName, SizeBytes, Sha256, new Uri($"https://huggingface.co/ggerganov/whisper.cpp/resolve/{SpeechModels.Revision}/{FileName}"));

public static class SpeechModels
{
    public const string Revision = "5359861c739e955e79d9a303bcbc70fb988958b1";

    public static readonly SpeechModel Small = new(
        "base", "ggml-base-q5_1.bin", 59_707_625, "422f1ae452ade6f30a004d7e5c6a43195e4433bc370bf23fac9cc591f01a8898", "base");

    public static readonly SpeechModel Medium = new(
        "small", "ggml-small-q5_1.bin", 190_085_487, "ae85e4a935d7a567bd102fe55afc16bb595bdb618e11b2fc7591bc08120411bb", "small");

    public static readonly SpeechModel Large = new(
        "large-v3-turbo", "ggml-large-v3-turbo-q5_0.bin", 574_041_195, "394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2", "large.v3.turbo");

    public static readonly IReadOnlyList<SpeechModel> All = [Small, Medium, Large];

    public static SpeechModel Default => Small;

    public static SpeechModel Find(string? id) => All.FirstOrDefault(model => model.Id == id) ?? Default;
}
