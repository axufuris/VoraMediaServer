namespace Vora.Application.Downloads;

public static class OfflineContentTypes
{
    public const string Zip = "application/zip";
    public const string WebVtt = "text/vtt";
    private const string Unknown = "application/octet-stream";

    private static readonly Dictionary<string, string> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp3"] = "audio/mpeg",
        [".m4a"] = "audio/mp4",
        [".m4b"] = "audio/mp4",
        [".aac"] = "audio/aac",
        [".flac"] = "audio/flac",
        [".ogg"] = "audio/ogg",
        [".oga"] = "audio/ogg",
        [".opus"] = "audio/opus",
        [".wav"] = "audio/wav",
        [".wma"] = "audio/x-ms-wma",
        [".mp4"] = "video/mp4",
        [".m4v"] = "video/mp4",
        [".mov"] = "video/quicktime",
        [".mkv"] = "video/x-matroska",
        [".webm"] = "video/webm",
        [".avi"] = "video/x-msvideo",
        [".ts"] = "video/mp2t",
        [".m2ts"] = "video/mp2t",
        [".mts"] = "video/mp2t",
        [".3gp"] = "video/3gpp",
        [".wmv"] = "video/x-ms-wmv",
        [".zip"] = Zip,
        [".vtt"] = WebVtt
    };

    public static string For(string path) => ByExtension.GetValueOrDefault(Path.GetExtension(path), Unknown);
}
