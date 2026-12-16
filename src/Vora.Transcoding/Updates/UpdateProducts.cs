namespace Vora.Transcoding.Updates;

public static class UpdateProducts
{
    public const string Server = "server";
    public const string Worker = "worker";

    public static bool IsKnown(string? product) => product is Server or Worker;

    public static string InstallerName(string product, string version) =>
        product == Worker ? $"Vora-Worker-Setup-{version}.exe" : $"Vora-Server-Setup-{version}.exe";

    public static string ManifestName(string product) => $"update-manifest-{product}.json";

    public static string SignatureName(string product) => ManifestName(product) + ".sig";
}
