namespace Vora.Application.Streaming;

public static class DirectPlayContentType
{
    public const string Unknown = "application/octet-stream";

    public static string For(string filePath) =>
        Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".mp4" => "video/mp4",
            ".m4v" => "video/x-m4v",
            ".mov" => "video/quicktime",
            ".mkv" => "video/x-matroska",
            ".webm" => "video/webm",
            ".avi" => "video/x-msvideo",
            ".mts" or ".m2ts" => "video/mp2t",
            ".mpg" or ".mpeg" => "video/mpeg",
            ".wmv" => "video/x-ms-wmv",
            ".3gp" => "video/3gpp",
            _ => Unknown
        };
}
