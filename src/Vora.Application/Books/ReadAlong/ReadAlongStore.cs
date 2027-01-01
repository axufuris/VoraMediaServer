using System.Text.Json.Serialization;

namespace Vora.Application.Books.ReadAlong;

public interface IReadAlongStore
{
    ReadAlongMap? Find(string bookPath, string bookFingerprint, string audioFingerprint, string folder);
    void Save(ReadAlongMap map, string folder);
    void SaveBeside(string bookPath, ReadAlongMap map);
    bool RemoveBeside(string bookPath);
}

public sealed class ReadAlongStore : IReadAlongStore
{
    public const string BesideEnding = ".vora-readalong.json.gz";

    private const int MostEditions = 20;

    private readonly Lock _gate = new();

    public static string BesidePath(string bookPath) => Path.ChangeExtension(bookPath, null) + BesideEnding;

    public static string MapPath(string folder, string bookFingerprint, string audioFingerprint) =>
        Path.Combine(folder, $"{bookFingerprint}-{audioFingerprint}.map.json.gz");

    public static IReadOnlyList<string> FingerprintsIn(string fileName) =>
        fileName.EndsWith(".map.json.gz", StringComparison.Ordinal) || fileName.EndsWith(".words.json.gz", StringComparison.Ordinal) ? fileName.Split('.')[0].Split('-') : [];

    public ReadAlongMap? Find(string bookPath, string bookFingerprint, string audioFingerprint, string folder)
    {
        bool Fits(ReadAlongMap? map) =>
            map is { Version: ReadAlongMap.CurrentVersion } && map.Book == bookFingerprint && map.Audio == audioFingerprint && IsSound(map);

        if (ReadAlongFiles.Read<ReadAlongMap>(MapPath(folder, bookFingerprint, audioFingerprint)) is { } kept && Fits(kept)) return kept;
        return ReadAlongFiles.Read<BesideBook>(BesidePath(bookPath))?.Maps?.FirstOrDefault(Fits);
    }

    public void Save(ReadAlongMap map, string folder) => ReadAlongFiles.Write(MapPath(folder, map.Book, map.Audio), map);

    public void SaveBeside(string bookPath, ReadAlongMap map)
    {
        lock (_gate)
        {
            var path = BesidePath(bookPath);
            var others = ReadAlongFiles.Read<BesideBook>(path)?.Maps?.Where(other => other is not null && other.Book == map.Book && other.Audio != map.Audio).Take(MostEditions - 1) ?? [];
            ReadAlongFiles.Write(path, new BesideBook([map, .. others]));
        }
    }

    public bool RemoveBeside(string bookPath)
    {
        lock (_gate)
        {
            var path = BesidePath(bookPath);
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
    }

    private static bool IsSound(ReadAlongMap map)
    {
        if (map.Pages is null) return false;
        var latest = 0d;
        foreach (var page in map.Pages)
        {
            if (page?.Items is null || page.Href?.StartsWith("content/", StringComparison.Ordinal) != true) return false;
            foreach (var item in page.Items)
            {
                if (item?.Fragment?.StartsWith(SentenceMarker.IdPrefix, StringComparison.Ordinal) != true
                    || !int.TryParse(item.Fragment.AsSpan(SentenceMarker.IdPrefix.Length), System.Globalization.NumberStyles.None, null, out _)
                    || item.Begin < latest
                    || item.End < item.Begin) return false;
                latest = item.Begin;
            }
        }
        return true;
    }

    private sealed record BesideBook([property: JsonPropertyName("maps")] IReadOnlyList<ReadAlongMap>? Maps);
}
