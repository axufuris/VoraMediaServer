namespace Vora.Application.Streaming;

public static class DirectPlayContentType
{
    private const string Unknown = "application/octet-stream";

    public static string For(string? container, string filePath)
    {
        var fromContainer = ForName(container);
        return fromContainer != Unknown ? fromContainer : ForName(Path.GetExtension(filePath));
    }

    private static string ForName(string? name) =>
        (name ?? string.Empty).Trim().TrimStart('.').ToLowerInvariant() switch
        {
            "mp4" => "video/mp4",
            "m4v" => "video/x-m4v",
            "mov" => "video/quicktime",
            "mkv" or "matroska" => "video/x-matroska",
            "webm" => "video/webm",
            "avi" => "video/x-msvideo",
            "ts" or "m2ts" or "mts" or "mpegts" => "video/mp2t",
            "mpg" or "mpeg" => "video/mpeg",
            "wmv" or "asf" => "video/x-ms-asf",
            "flv" => "video/x-flv",
            "3gp" => "video/3gpp",
            "ogv" or "ogg" => "video/ogg",
            _ => Unknown
        };
}
