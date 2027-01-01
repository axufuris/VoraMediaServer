using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Vora.Application.Books.Reading;

namespace Vora.Application.ReaderApps;

public sealed record EbookPlace(string Locator, double Progress);

public static partial class KoreaderPlaces
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static EbookPlace? PlaceIn(Ebook book, string progress, double percentage)
    {
        var place = PageOf(book, progress) is var (path, within) && StartOf(book, EbookAddresses.Href(path)) is { } chapter
            ? At(chapter, book.ReadBody(path) is { } body ? ProgressionOf(body, within) : 0)
            : ByPercentage(book, percentage);
        return place is null || percentage < 1 ? place : place with { Progress = 1 };
    }

    public static string? PointerTo(Ebook book, string locator)
    {
        if (Read(locator) is not var (href, progression)) return null;
        var index = book.Spine.ToList().FindIndex(path => EbookAddresses.Href(path) == href);
        if (index < 0) return null;

        var fragment = string.Create(CultureInfo.InvariantCulture, $"/body/DocFragment[{index + 1}]");
        return book.ReadBody(book.Spine[index]) is { } body && ElementAt(body, progression) is { } element
            ? fragment + "/body" + PathTo(element, body) + ".0"
            : fragment + ".0";
    }

    private static (string Path, string Within)? PageOf(Ebook book, string progress)
    {
        var match = Fragment().Match(progress);
        return match.Success
            && int.TryParse(match.Groups["page"].Value, CultureInfo.InvariantCulture, out var page)
            && page >= 1 && page <= book.Spine.Count
                ? (book.Spine[page - 1], match.Groups["rest"].Value)
                : null;
    }

    private static Chapter? StartOf(Ebook book, string href)
    {
        var starts = book.Positions.Positions.Where(position => position.Locations.Progression == 0).ToList();
        var index = starts.FindIndex(position => position.Href == href);
        return index < 0
            ? null
            : new Chapter(starts[index], starts[index].Locations.TotalProgression, index + 1 < starts.Count ? starts[index + 1].Locations.TotalProgression : 1);
    }

    private static EbookPlace? ByPercentage(Ebook book, double percentage) =>
        book.Positions.Positions.LastOrDefault(position => position.Locations.TotalProgression <= percentage) is { } position
            && StartOf(book, position.Href) is { } chapter
                ? At(chapter, chapter.End > chapter.Begin ? (percentage - chapter.Begin) / (chapter.End - chapter.Begin) : 0)
                : null;

    private static EbookPlace At(Chapter chapter, double progression)
    {
        var within = Math.Round(Math.Clamp(progression, 0, 1), 6);
        var total = Math.Round(chapter.Begin + (chapter.End - chapter.Begin) * within, 6);
        var locator = JsonSerializer.Serialize(new
        {
            href = chapter.First.Href,
            type = chapter.First.Type,
            locations = new { progression = within, totalProgression = total }
        }, Json);
        return new EbookPlace(locator, total);
    }

    private static double ProgressionOf(XElement body, string path)
    {
        var total = Letters(body);
        if (total == 0) return 0;

        var element = body;
        var offset = 0;
        foreach (Match step in Step().Matches(path))
        {
            var name = step.Groups["name"].Value;
            var number = step.Groups["number"].Success && int.TryParse(step.Groups["number"].Value, CultureInfo.InvariantCulture, out var parsed) ? parsed : 1;
            if (name == "text()")
            {
                if (element.Nodes().OfType<XText>().Where(text => !string.IsNullOrWhiteSpace(text.Value)).ElementAtOrDefault(number - 1) is not { } text) break;
                offset = text.NodesBeforeSelf().Sum(Letters);
                if (int.TryParse(Offset().Match(path).Groups[1].Value, CultureInfo.InvariantCulture, out var characters))
                {
                    offset += text.Value.Take(characters).Count(IsLetter);
                }
                break;
            }
            if (element == body && name == "body") continue;
            if (element.Elements().Where(child => child.Name.LocalName == name).ElementAtOrDefault(number - 1) is not { } next) break;
            element = next;
        }

        var before = offset;
        for (var at = element; at != body && at is not null; at = at.Parent) before += at.NodesBeforeSelf().Sum(Letters);
        return (double)before / total;
    }

    private static XElement? ElementAt(XElement body, double progression)
    {
        var total = Letters(body);
        if (total == 0) return null;

        var wanted = Math.Min((int)Math.Round(total * Math.Clamp(progression, 0, 1)), total - 1);
        var passed = 0;
        foreach (var text in body.DescendantNodes().OfType<XText>())
        {
            passed += Letters(text);
            if (passed > wanted) return text.Parent == body ? null : text.Parent;
        }
        return null;
    }

    private static string PathTo(XElement element, XElement body) =>
        string.Concat(element.AncestorsAndSelf().TakeWhile(at => at != body).Reverse().Select(at =>
        {
            var alike = at.Parent?.Elements().Where(other => other.Name.LocalName == at.Name.LocalName).ToList() ?? [];
            return alike.Count > 1
                ? string.Create(CultureInfo.InvariantCulture, $"/{at.Name.LocalName}[{alike.IndexOf(at) + 1}]")
                : "/" + at.Name.LocalName;
        }));

    private static int Letters(XNode node) => node switch
    {
        XText text => text.Value.Count(IsLetter),
        XElement element => element.DescendantNodes().OfType<XText>().Sum(text => text.Value.Count(IsLetter)),
        _ => 0
    };

    private static bool IsLetter(char character) => !char.IsWhiteSpace(character);

    private static (string Href, double Progression)? Read(string locator)
    {
        try
        {
            using var json = JsonDocument.Parse(locator);
            if (json.RootElement is not { ValueKind: JsonValueKind.Object } root || !root.TryGetProperty("href", out var href) || href.ValueKind != JsonValueKind.String) return null;
            var progression = root.TryGetProperty("locations", out var locations) && locations.ValueKind == JsonValueKind.Object
                && locations.TryGetProperty("progression", out var within) && within.ValueKind == JsonValueKind.Number ? within.GetDouble() : 0;
            return ((href.GetString() ?? string.Empty).Split('#')[0], progression);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"^/body/DocFragment(?:\[(?<page>\d{1,6})\])(?<rest>/.*)?")]
    private static partial Regex Fragment();

    [GeneratedRegex(@"/(?<name>text\(\)|[A-Za-z][\w:-]*)(?:\[(?<number>\d{1,6})\])?")]
    private static partial Regex Step();

    [GeneratedRegex(@"\.(\d{1,9})$")]
    private static partial Regex Offset();

    private sealed record Chapter(EbookPosition First, double Begin, double End);
}
