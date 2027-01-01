using Vora.Domain.Enums;

namespace Vora.Application.SmartLists;

public static class SmartListSources
{
    public static bool HoldsReading(this SmartListSource source) => source
        is SmartListSource.ContinueReading
        or SmartListSource.Reading
        or SmartListSource.NextInSeries
        or SmartListSource.FavoriteReading
        or SmartListSource.NewFromFavorites
        or SmartListSource.ReadingForYou;
}
