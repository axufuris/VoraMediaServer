namespace Vora.Application.Iptv;

public sealed record LiveInput(string Url, string? AudioUrl = null)
{
    public IReadOnlyList<string> FfmpegArguments(IptvRequestPolicy policy)
    {
        var arguments = new List<string>();
        AddInput(arguments, Url, policy);
        if (AudioUrl is null) return arguments;

        AddInput(arguments, AudioUrl, policy);
        arguments.AddRange(["-map", "0:v:0", "-map", "1:a:0"]);
        return arguments;
    }

    private static void AddInput(List<string> arguments, string url, IptvRequestPolicy policy)
    {
        arguments.AddRange(["-reconnect", "1", "-reconnect_streamed", "1", "-reconnect_delay_max", "5"]);
        arguments.AddRange(policy.FfmpegInputOptions());
        arguments.AddRange(["-i", policy.FfmpegInputUrl(url)]);
    }
}
