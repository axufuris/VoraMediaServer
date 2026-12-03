using System.Diagnostics;

namespace Vora.Application.Iptv;

public sealed record LiveSubtitles(string Url, string Name, string? Language);

public sealed record LiveInput(string Url, string? AudioUrl = null, bool Hls = false, bool Joined = false, LiveSubtitles? Subtitles = null)
{
    public const int HlsReadTimeoutMicroseconds = 4_000_000;
    public const string StandardInput = "pipe:0";

    public IReadOnlyList<string> FfmpegArguments(IptvRequestPolicy policy)
    {
        if (Joined) return ["-f", "mpegts", "-i", StandardInput];

        var arguments = new List<string>();
        AddInput(arguments, Url, policy);
        if (AudioUrl is null) return arguments;

        AddInput(arguments, AudioUrl, policy);
        arguments.AddRange(["-map", "0:v:0", "-map", "1:a:0"]);
        return arguments;
    }

    public static bool ReadsStandardInput(ProcessStartInfo startInfo) => startInfo.ArgumentList.Contains(StandardInput);

    private void AddInput(List<string> arguments, string url, IptvRequestPolicy policy)
    {
        arguments.AddRange(["-reconnect", "1", "-reconnect_streamed", "1", "-reconnect_delay_max", "5"]);
        if (Hls)
        {
            arguments.AddRange(["-rw_timeout", HlsReadTimeoutMicroseconds.ToString(System.Globalization.CultureInfo.InvariantCulture), "-http_persistent", "0", "-extension_picky", "0"]);
        }
        arguments.AddRange(policy.FfmpegInputOptions());
        arguments.AddRange(["-i", policy.FfmpegInputUrl(url)]);
    }
}
