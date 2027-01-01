namespace Vora.Application.Comics.Scanning;

public sealed class ComicVolumesOnDisk
{
    private readonly Dictionary<(string SeriesKey, int Number), int?> _volumes = [];

    public static ComicVolumesOnDisk None { get; } = new([]);

    public ComicVolumesOnDisk(IEnumerable<string> relativePaths)
    {
        foreach (var path in relativePaths)
        {
            var identity = ComicIdentities.Resolve(path, null);
            if (identity.RunNumber is not { } number) continue;
            _volumes[(identity.SeriesKey, number)] = _volumes.GetValueOrDefault((identity.SeriesKey, number)) ?? identity.RunYear;
        }
    }

    public bool Has(string seriesKey, int number, out int? year) => _volumes.TryGetValue((seriesKey, number), out year);
}
