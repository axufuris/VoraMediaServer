namespace Vora.Plugins.Dtos;

public sealed record NextBookSeries(string Name, IReadOnlyList<string> OtherNames, string PageUrl);

public sealed record BookSeriesFacts(int? Books, NextBookSeries? Next);
