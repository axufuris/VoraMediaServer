namespace Vora.Application.Streaming;

public sealed record DolbyVisionConfiguration(int Profile, int Level, int Compatibility, bool RpuPresent = true, bool EnhancementLayerPresent = false, bool BaseLayerPresent = true)
{
    public const int RecordLength = 24;
    public const int BoxLength = 8 + RecordLength;

    public bool HasCompatibleBaseLayer => Compatibility is 1 or 2 or 4 or 6;

    public string BoxType => Profile switch
    {
        <= 7 => "dvcC",
        <= 10 => "dvvC",
        _ => "dvwC"
    };

    public string SampleEntry => HasCompatibleBaseLayer ? "hvc1" : "dvh1";

    public string CodecString => $"dvh1.{Profile:00}.{Level:00}";

    public string? CompatibilityBrand => Compatibility switch
    {
        1 => "db1p",
        2 => "db2g",
        4 => "db4h",
        _ => null
    };

    public string VideoRange => Compatibility switch
    {
        2 => "SDR",
        4 => "HLG",
        _ => "PQ"
    };

    public byte[] Box()
    {
        var box = new byte[BoxLength];
        box[3] = BoxLength;
        box[4] = (byte)BoxType[0];
        box[5] = (byte)BoxType[1];
        box[6] = (byte)BoxType[2];
        box[7] = (byte)BoxType[3];
        box[8] = 1;
        box[9] = 0;
        int bits = (Profile & 0x7F) << 9 | (Level & 0x3F) << 3 | (RpuPresent ? 1 : 0) << 2 | (EnhancementLayerPresent ? 1 : 0) << 1 | (BaseLayerPresent ? 1 : 0);
        box[10] = (byte)(bits >> 8);
        box[11] = (byte)bits;
        box[12] = (byte)((Compatibility & 0x0F) << 4);
        return box;
    }
}
