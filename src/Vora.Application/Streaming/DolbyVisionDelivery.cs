using Vora.Domain.Entities.Users;

namespace Vora.Application.Streaming;

public static class DolbyVisionDelivery
{
    public const string Format = "DOLBYVISION";
    private const string Prefix = "DoVi/";

    public static readonly IReadOnlyList<int> AssumedDecoderProfiles = [5, 8];

    public static IReadOnlyCollection<int> DecoderProfiles(ClientDevice client) =>
        client.DolbyVisionProfiles is { Count: > 0 } reported ? reported : AssumedDecoderProfiles;

    public static int? ProfileOf(string? hdrType, int? profile)
    {
        if (!DynamicRange.IsDolbyVision(hdrType)) return null;
        if (profile is not null) return profile;
        return DynamicRange.HasNoKnownBaseLayer(hdrType) ? 5 : 8;
    }

    public static bool Decodes(ClientDevice client, string? hdrType, int? profile) =>
        ProfileOf(hdrType, profile) is { } known && DecoderProfiles(client).Contains(known);

    public static bool DecodesOnlyAsProfileEight(ClientDevice client, string? hdrType, int? profile)
    {
        var decoder = DecoderProfiles(client);
        return ProfileOf(hdrType, profile) == 7 && !decoder.Contains(7) && decoder.Contains(8);
    }

    public static string Delivered(string? hdrType, bool showsDolbyVision)
    {
        if (string.IsNullOrWhiteSpace(hdrType)) return "SDR";
        if (showsDolbyVision || !hdrType.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return hdrType;
        return hdrType[Prefix.Length..];
    }
}
