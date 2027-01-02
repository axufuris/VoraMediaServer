using Vora.Application.ModelFiles;

namespace Vora.Application.Voices;

public sealed record Voice(string Id, string Name, string Language, ModelFile File)
{
    public bool IsBritish => Language == VoiceCatalog.British;
}

public static class VoiceCatalog
{
    public const string American = "en-US";
    public const string British = "en-GB";
    public const string DefaultId = "bella";
    public const string NarratorId = "michael";

    private const string SpeakerRoot = "https://huggingface.co/onnx-community/Kokoro-82M-v1.0-ONNX/resolve/1939ad2a8e416c0acfeecc08a694d14ef25f2231/voices/";
    private const long VoiceBytes = 522_240;

    public static readonly ModelFile Speaker = new(
        "speaker.onnx", 325_532_171, "651ea8291843a92276a4a003581a215cb07d15e47dde6fcfb1b768f9a1682054",
        new Uri("https://huggingface.co/onnx-community/Kokoro-82M-v1.0-ONNX-timestamped/resolve/dd4401a9add81ac692d20e240d22ec9dda82cc29/onnx/model.onnx"));

    public static readonly IReadOnlyList<Voice> All =
    [
        Of("heart", "Heart", American, "af_heart", "d583ccff3cdca2f7fae535cb998ac07e9fcb90f09737b9a41fa2734ec44a8f0b"),
        Of("bella", "Bella", American, "af_bella", "f69d836209b78eb8c66e75e3cda491e26ea838a3674257e9d4e5703cbaf55c8b"),
        Of("nicole", "Nicole", American, "af_nicole", "cd2191ab31b914ed7b318416b0e4440fdf392ddad9106a060819aa600a64f59a"),
        Of("michael", "Michael", American, "am_michael", "1d1f21dd8da39c30705cd4c75d039d265e9bc4a2a93ed09bc9e1b1225eb95ba1"),
        Of("fenrir", "Fenrir", American, "am_fenrir", "c27989f741f7ee34d273a39d8a595cc0837d35f5ced9a29b7cc162614616df43"),
        Of("puck", "Puck", American, "am_puck", "fcf73c989033e9233e0b98713eca600c8c74dcc1614b37009d5450ff4a2274a0"),
        Of("emma", "Emma", British, "bf_emma", "669fe0647f9dd04fcab92f1439a40eeb4c8b4ab1f82e4996fe3d918ce4a63b73"),
        Of("george", "George", British, "bm_george", "c4b235a4c1f2cd3b939fed08b899ce9385638b763f7b73a59616c4fc9bd6c9bc"),
        Of("fable", "Fable", British, "bm_fable", "f889083196807b4adb15e9204252165f503b8d33d3982e681c52443c49d798f1")
    ];

    public static readonly ModelPack Pack = new("voices", "voices", [Speaker, .. All.Select(voice => voice.File)]);

    public static Voice? Find(string? id) => All.FirstOrDefault(voice => voice.Id == id);

    private static Voice Of(string id, string name, string language, string file, string sha256) =>
        new(id, name, language, new ModelFile($"{file}.bin", VoiceBytes, sha256, new Uri($"{SpeakerRoot}{file}.bin")));
}
