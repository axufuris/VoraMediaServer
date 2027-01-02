using System.Text.RegularExpressions;

namespace Vora.Application.Ai;

// OpenAI's own models that it has shut down or named a shutdown date for, from
// https://developers.openai.com/api/docs/deprecations (read 2 January 2027).
// Each goes to the model OpenAI names in its place. Where that page names a
// 5.6 model, this uses the same size from the 6 series, which costs less.
public static partial class OpenAiRetiredModels
{
    // A model is replaced this many days before OpenAI turns it off, so a
    // server never has a failing day in between.
    public const int DaysAhead = 14;

    public const string Large = "gpt-6.2-sol";
    public const string Medium = "gpt-6.1-terra";
    public const string Small = "gpt-6-luna";

    private static readonly Dictionary<string, (DateOnly ShutDown, string Replacement)> Models = Build(
        (new DateOnly(2026, 7, 23), Large, ["gpt-5-chat-latest", "gpt-5.1-chat-latest"]),
        (new DateOnly(2026, 8, 10), Large, ["gpt-5.2-chat-latest", "gpt-5.3-chat-latest"]),
        (new DateOnly(2026, 9, 28), Medium, ["gpt-3.5-turbo-1106"]),
        (new DateOnly(2026, 10, 23), Medium, ["gpt-3.5-turbo", "gpt-3.5-turbo-0125", "o4-mini"]),
        (new DateOnly(2026, 10, 23), Large, ["gpt-4", "gpt-4-0613", "gpt-4-1106-preview", "gpt-4-turbo", "o1", "o3-mini"]),
        (new DateOnly(2026, 10, 23), Small, ["gpt-4.1-nano"]),
        (new DateOnly(2026, 12, 11), Large, ["gpt-5", "o3"]),
        (new DateOnly(2026, 12, 11), Medium, ["gpt-5-mini"]),
        (new DateOnly(2026, 12, 11), Small, ["gpt-5-nano"]),
        (new DateOnly(2027, 1, 14), Small, ["gpt-4o", "gpt-4o-mini", "gpt-4.1", "gpt-4.1-mini"]),
        (new DateOnly(2027, 4, 1), Large, ["gpt-5.1"]),
        (new DateOnly(2027, 4, 1), Small, ["gpt-5.4-nano"]));

    // The model to use instead, or null when this one stays: it has no
    // shutdown date, the date is further off, or Vora does not know it. A
    // dated snapshot ("gpt-5-2025-08-07") goes where its model goes.
    public static string? ReplacementFor(string? model, DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(model)) return null;

        var name = SnapshotDate().Replace(model.Trim(), string.Empty);
        return Models.TryGetValue(name, out var retired) && today >= retired.ShutDown.AddDays(-DaysAhead)
            ? retired.Replacement
            : null;
    }

    private static Dictionary<string, (DateOnly, string)> Build(params (DateOnly ShutDown, string Replacement, string[] Names)[] groups) =>
        groups
            .SelectMany(g => g.Names.Select(name => (name, g.ShutDown, g.Replacement)))
            .ToDictionary(e => e.name, e => (e.ShutDown, e.Replacement), StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"-\d{4}-\d{2}-\d{2}$")]
    private static partial Regex SnapshotDate();
}
