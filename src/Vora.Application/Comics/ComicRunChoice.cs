using Vora.Domain.Entities.Comics;

namespace Vora.Application.Comics;

public static class ComicRunChoice
{
    public static ComicRun? From(IReadOnlyList<ComicRun> runs, int? year, int? number) =>
        runs.FirstOrDefault(r => year != null && r.StartYear == year && Agrees(r.VolumeNumber, number))
        ?? runs.FirstOrDefault(r => number != null && r.VolumeNumber == number && Agrees(r.StartYear, year))
        ?? runs.FirstOrDefault(r => r.StartYear == null && r.VolumeNumber == null)
        ?? (year == null && number == null && runs.Count == 1 ? runs[0] : null);

    private static bool Agrees(int? one, int? other) => one == null || other == null || one == other;
}
