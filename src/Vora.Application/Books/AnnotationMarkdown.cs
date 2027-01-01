using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Vora.Application.Books.ViewModels;
using Vora.Domain.Enums;

namespace Vora.Application.Books;

public static partial class AnnotationMarkdown
{
    private const string NoChapter = "Other pages";

    private sealed record Placed(BookAnnotationVM Annotation, string? Chapter, double? Progress);

    public static string Write(string title, IReadOnlyCollection<string> authors, IEnumerable<BookAnnotationVM> annotations)
    {
        var text = new StringBuilder($"# {Plain(title)}\n");
        if (authors.Count > 0) text.Append($"\nby {Plain(string.Join(", ", authors))}\n");

        string? heading = null;
        foreach (var placed in annotations.Select(Place).OrderBy(placed => placed.Progress ?? 2).ThenBy(placed => placed.Annotation.CreatedAt))
        {
            var chapter = placed.Chapter ?? (heading == null ? null : NoChapter);
            if (chapter != heading) text.Append($"\n## {Plain(chapter!)}\n");
            heading = chapter;
            Append(text, placed);
        }
        return text.ToString();
    }

    private static void Append(StringBuilder text, Placed placed)
    {
        var annotation = placed.Annotation;
        var quote = Lines(annotation.QuotedText);
        var note = Lines(annotation.Note);
        if (quote.Count > 0) text.Append('\n').AppendJoin("\n>\n", quote.Select(line => $"> {Plain(line)}")).Append('\n');
        if (note.Count > 0) text.Append('\n').AppendJoin("  \n", note).Append('\n');

        var about = new[]
        {
            annotation.Kind.ToString(),
            annotation.Kind == AnnotationKind.Highlight ? annotation.Color?.ToLowerInvariant() : null,
            placed.Progress is { } progress ? $"{Math.Round(progress * 100).ToString(CultureInfo.InvariantCulture)}%" : null,
        };
        text.Append($"\n*{string.Join(" · ", about.Where(part => part != null))}*\n");
    }

    private static Placed Place(BookAnnotationVM annotation)
    {
        try
        {
            using var json = JsonDocument.Parse(annotation.Locator ?? "{}");
            if (json.RootElement.ValueKind != JsonValueKind.Object) return new Placed(annotation, null, null);
            var chapter = json.RootElement.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String ? title.GetString() : null;
            double? progress = json.RootElement.TryGetProperty("locations", out var locations) && locations.ValueKind == JsonValueKind.Object
                && locations.TryGetProperty("totalProgression", out var through) && through.ValueKind == JsonValueKind.Number ? EbookRules.Progress(through.GetDouble()) : null;
            return new Placed(annotation, string.IsNullOrWhiteSpace(chapter) ? null : chapter, progress);
        }
        catch (JsonException)
        {
            return new Placed(annotation, null, null);
        }
    }

    private static List<string> Lines(string? text) =>
        (text ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static string Plain(string text) => LineStart().Replace(Signs().Replace(text.ReplaceLineEndings(" "), @"\$0"), @"$1\$2");

    [GeneratedRegex(@"[\\`*_\[\]<>]")]
    private static partial Regex Signs();

    [GeneratedRegex(@"^(\s*\d*)([#+\-.)])(?=\s|$|#|-)")]
    private static partial Regex LineStart();
}
