using System.Globalization;
using System.Text;
using Vora.Application.Iptv.Dtos;
using Vora.Domain.Entities.Iptv;

namespace Vora.Application.Iptv;

public enum LiveTvSearchMatch
{
    Channel,
    Program
}

public sealed record LiveTvSearchHit(IptvChannel Channel, IptvProgramDto? Program, bool IsLive, LiveTvSearchMatch Match);

public static class LiveTvSearchMatcher
{
    public static IReadOnlyList<LiveTvSearchHit> Find(
        string query,
        IReadOnlyList<IptvChannel> channelsInGuideOrder,
        IReadOnlyDictionary<string, List<IptvProgramDto>> programsByChannel,
        Func<IptvProgramDto, bool> isAllowed,
        DateTime nowUtc,
        int limit)
    {
        var tokens = Tokens(query);
        if (tokens.Count == 0 || limit <= 0) return [];

        var wantedNumber = ChannelNumbers.Clean(query);
        var hits = new List<(LiveTvSearchHit Hit, int ChannelOrder, bool TitleMatch)>();

        for (var order = 0; order < channelsInGuideOrder.Count; order++)
        {
            var channel = channelsInGuideOrder[order];
            var programs = programsByChannel.TryGetValue(channel.ExternalChannelId, out var list) ? list : [];
            var onNow = programs.FirstOrDefault(p => p.StartTime <= nowUtc && p.EndTime > nowUtc);

            if (NameMatches(channel, tokens, wantedNumber))
            {
                hits.Add((new LiveTvSearchHit(channel, onNow, true, LiveTvSearchMatch.Channel), order, true));
                continue;
            }

            foreach (var program in programs)
            {
                if (program.EndTime <= nowUtc || !isAllowed(program)) continue;

                var titleMatch = ContainsAll(Fold(program.Title), tokens);
                if (!titleMatch && !ContainsAll(Fold(program.Title + " " + program.Description), tokens)) continue;

                var isLive = program.StartTime <= nowUtc;
                hits.Add((new LiveTvSearchHit(channel, program, isLive, LiveTvSearchMatch.Program), order, titleMatch));
            }
        }

        return hits
            .OrderByDescending(h => h.Hit.IsLive)
            .ThenBy(h => h.Hit.IsLive ? DateTime.MinValue : h.Hit.Program?.StartTime ?? DateTime.MinValue)
            .ThenByDescending(h => h.Hit.Match == LiveTvSearchMatch.Channel)
            .ThenByDescending(h => h.TitleMatch)
            .ThenBy(h => h.ChannelOrder)
            .Take(limit)
            .Select(h => h.Hit)
            .ToList();
    }

    public static string Fold(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;

        var decomposed = text.Normalize(NormalizationForm.FormD);
        var folded = new StringBuilder(decomposed.Length);
        var lastWasSpace = true;
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (c is '\'' or '‘' or '’') continue;

            if (char.IsWhiteSpace(c))
            {
                if (!lastWasSpace) folded.Append(' ');
                lastWasSpace = true;
                continue;
            }

            folded.Append(char.ToLowerInvariant(c));
            lastWasSpace = false;
        }

        return folded.ToString().TrimEnd();
    }

    private static List<string> Tokens(string query) =>
        Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();

    private static bool NameMatches(IptvChannel channel, List<string> tokens, string? wantedNumber)
    {
        if (wantedNumber is null) return ContainsAll(Fold(channel.Name), tokens);

        var number = ChannelNumbers.Clean(channel.ChannelNumber);
        return string.Equals(number, wantedNumber, StringComparison.Ordinal)
            || Fold(channel.Name).Split(' ').Any(word => ChannelNumbers.Clean(word) == wantedNumber);
    }

    private static bool ContainsAll(string haystack, List<string> tokens) =>
        haystack.Length > 0 && tokens.All(token => haystack.Contains(token, StringComparison.Ordinal));
}
