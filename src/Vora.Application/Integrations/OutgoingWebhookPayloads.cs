using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Vora.Application.Requests.ViewModels;
using Vora.Domain.Enums;

namespace Vora.Application.Integrations;

public sealed record PlaybackEventData(
    Guid SessionId,
    string Kind,
    Guid? ProfileId,
    string ProfileName,
    string? AccountName,
    string? Client,
    string? Device,
    string? Address,
    string? PlayMethod,
    double PositionSeconds,
    double DurationSeconds);

public sealed record ItemAddedData(string Kind);

public sealed record AlbumAddedData(Guid AlbumId, string Title, string? Artist, int? Year, Guid LibraryId, string LibraryName);

public sealed record ScanFinishedData(Guid LibraryId, string LibraryName, string LibraryType, double DurationSeconds, bool Forced);

public static class RequestFacts
{
    public static string? TmdbId(MediaRequestVM request) =>
        request.ProviderId.StartsWith("tmdb", StringComparison.OrdinalIgnoreCase) ? request.ExternalId : null;

    public static string Status(MediaRequestVM request) =>
        Enum.IsDefined(typeof(RequestStatus), request.Status) ? ((RequestStatus)request.Status).ToString() : request.Status.ToString(CultureInfo.InvariantCulture);

    public static List<string> RequestedBy(MediaRequestVM request) =>
        request.Requesters.Select(r => r.Profile?.Name ?? string.Empty).Where(n => n.Length > 0).ToList();

    public static RequestEventData EventData(MediaRequestVM request) =>
        new(request.Id, request.Title, request.Type, TmdbId(request), Status(request), request.AutoApproved, RequestedBy(request));
}

public sealed record RequestEventData(
    Guid RequestId,
    string Title,
    string Type,
    string? TmdbId,
    string Status,
    bool AutoApproved,
    IReadOnlyList<string> RequestedBy);

public sealed record RecordingEventData(
    Guid RecordingId,
    string Title,
    string? EpisodeTitle,
    int? SeasonNumber,
    int? EpisodeNumber,
    string? Channel,
    DateTime StartedAt,
    DateTime EndedAt);

public sealed record UpdateEventData(string Version, string CurrentVersion, string? ReleasePage);

public sealed record SignInFailedData(string Login, string? Address);

public sealed record TestEventData(string Message);

public sealed record OutgoingWebhookServer(string Id, string Name, string Version);

public sealed class OutgoingWebhookEnvelope
{
    public string Event { get; init; } = string.Empty;
    public Guid Id { get; init; }
    public DateTime OccurredAt { get; init; }
    public OutgoingWebhookServer Server { get; init; } = new(string.Empty, string.Empty, string.Empty);
    public ApiMediaVM? Media { get; init; }
    public object? Data { get; init; }
}

public static class OutgoingWebhookPayloads
{
    public const string EventHeader = "X-Vora-Event";
    public const string DeliveryHeader = "X-Vora-Delivery";
    public const string TimestampHeader = "X-Vora-Timestamp";
    public const string SignatureHeader = "X-Vora-Signature";
    public const string SignaturePrefix = "sha256=";

    private const int DiscordColour = 0xD4A23A;
    private const int DiscordTextLimit = 4000;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static string Body(OutgoingWebhookFormat format, OutgoingWebhookEnvelope envelope) => format switch
    {
        OutgoingWebhookFormat.Discord => DiscordBody(envelope),
        _ => JsonSerializer.Serialize(envelope, Json)
    };

    public static string Signature(string secret, long timestamp, string body)
    {
        var signed = Encoding.UTF8.GetBytes(timestamp.ToString(CultureInfo.InvariantCulture) + "." + body);
        return SignaturePrefix + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), signed));
    }

    public static string MediaLabel(ApiMediaVM media) => media.Type switch
    {
        ApiMediaType.Episode => $"{DiscordText.Escape(media.ShowTitle)} {EpisodeCode(media)} · {DiscordText.Escape(media.Title)}",
        ApiMediaType.Season => $"{DiscordText.Escape(media.ShowTitle)} · {DiscordText.Escape(media.Title)}",
        ApiMediaType.Track => string.IsNullOrWhiteSpace(media.Artist) ? DiscordText.Escape(media.Title) : $"{DiscordText.Escape(media.Artist)} – {DiscordText.Escape(media.Title)}",
        _ => media.Year is { } year ? $"{DiscordText.Escape(media.Title)} ({year})" : DiscordText.Escape(media.Title)
    };

    public static (string Title, string Description) Describe(OutgoingWebhookEnvelope envelope)
    {
        var media = envelope.Media is { } m ? MediaLabel(m) : null;
        var title = OutgoingWebhookEvents.All.FirstOrDefault(e => e.Id == envelope.Event)?.Name ?? "Test";
        var description = envelope.Data switch
        {
            PlaybackEventData play when envelope.Event == OutgoingWebhookEvents.MediaWatched =>
                $"{DiscordText.Escape(play.ProfileName)} finished {media ?? "a title"}{On(play.Device)}.",
            PlaybackEventData play => $"{DiscordText.Escape(play.ProfileName)} · {media ?? "Unknown title"}{On(play.Device)}",
            AlbumAddedData album => $"New in {DiscordText.Escape(album.LibraryName)}: {(string.IsNullOrWhiteSpace(album.Artist) ? DiscordText.Escape(album.Title) : $"{DiscordText.Escape(album.Artist)} – {DiscordText.Escape(album.Title)}")}",
            ScanFinishedData scan => $"{DiscordText.Escape(scan.LibraryName)} finished scanning in {FormatDuration(scan.DurationSeconds)}.",
            RequestEventData request when envelope.Event == OutgoingWebhookEvents.RequestCreated =>
                $"{Requesters(request)} requested {DiscordText.Escape(request.Title)}.",
            RequestEventData request when envelope.Event == OutgoingWebhookEvents.RequestAvailable =>
                $"{DiscordText.Escape(request.Title)} is ready to watch.",
            RequestEventData request => $"{DiscordText.Escape(request.Title)} was sent to be downloaded{(request.AutoApproved ? " (approved automatically)" : string.Empty)}.",
            RecordingEventData recording => $"Recorded {DiscordText.Escape(recording.Title)}{(string.IsNullOrWhiteSpace(recording.EpisodeTitle) ? string.Empty : $" · {DiscordText.Escape(recording.EpisodeTitle)}")}{(string.IsNullOrWhiteSpace(recording.Channel) ? string.Empty : $" from {DiscordText.Escape(recording.Channel)}")}.",
            UpdateEventData update => $"Vora {DiscordText.Escape(update.Version)} is out. This server runs {DiscordText.Escape(update.CurrentVersion)}.",
            SignInFailedData failed => $"A sign-in as {DiscordText.Escape(failed.Login)}{(string.IsNullOrWhiteSpace(failed.Address) ? string.Empty : $" from {DiscordText.Escape(failed.Address)}")} failed.",
            TestEventData test => DiscordText.Escape(test.Message),
            _ when media != null => $"New in {DiscordText.Escape(envelope.Media?.LibraryName)}: {media}",
            _ => title
        };
        return (title, description);
    }

    private static string DiscordBody(OutgoingWebhookEnvelope envelope)
    {
        var (title, description) = Describe(envelope);
        var message = new
        {
            username = "Vora",
            allowed_mentions = new { parse = Array.Empty<string>() },
            embeds = new[]
            {
                new
                {
                    title,
                    description = description.Length > DiscordTextLimit ? description[..DiscordTextLimit] : description,
                    timestamp = envelope.OccurredAt.ToString("o", CultureInfo.InvariantCulture),
                    color = DiscordColour,
                    footer = new { text = envelope.Server.Name }
                }
            }
        };
        return JsonSerializer.Serialize(message);
    }

    private static string EpisodeCode(ApiMediaVM media)
    {
        var code = $"S{media.SeasonNumber ?? 0:00}E{media.EpisodeNumber ?? 0:00}";
        return media.EndEpisodeNumber is { } end && end != media.EpisodeNumber ? $"{code}-E{end:00}" : code;
    }

    private static string On(string? device) => string.IsNullOrWhiteSpace(device) ? string.Empty : $" on {DiscordText.Escape(device)}";

    private static string Requesters(RequestEventData request) =>
        request.RequestedBy.Count == 0 ? "Someone" : string.Join(", ", request.RequestedBy.Select(DiscordText.Escape));

    private static string FormatDuration(double seconds)
    {
        var span = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return span.TotalHours >= 1 ? $"{(int)span.TotalHours} h {span.Minutes} min"
            : span.TotalMinutes >= 1 ? $"{span.Minutes} min {span.Seconds} s"
            : $"{span.Seconds} s";
    }
}

public static class DiscordText
{
    public const char LinkBreak = '\u200B';

    private const string Markdown = "\\*_~`|<>[]()#";

    public static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;

        var text = new StringBuilder(value.Length + 8);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c is '\r' or '\n')
            {
                text.Append(' ');
                continue;
            }
            if (Markdown.Contains(c) || (c == '-' && text.Length == 0) || (c == '.' && IsLeadingNumber(text) && StartsListItem(value, i))) text.Append('\\');
            text.Append(c);
            if (StartsLink(value, i)) text.Append(LinkBreak);
        }
        return text.ToString();
    }

    private static bool StartsLink(string value, int index)
    {
        var rest = value.AsSpan(index + 1);
        if (value[index] == ':') return rest.StartsWith("//", StringComparison.Ordinal);
        return index >= 2
            && rest.StartsWith(".", StringComparison.Ordinal)
            && value.AsSpan(index - 2, 3).Equals("www", StringComparison.OrdinalIgnoreCase);
    }

    private static bool StartsListItem(string value, int index) => index + 1 == value.Length || char.IsWhiteSpace(value[index + 1]);

    private static bool IsLeadingNumber(StringBuilder text)
    {
        if (text.Length == 0) return false;
        for (var i = 0; i < text.Length; i++)
        {
            if (!char.IsAsciiDigit(text[i])) return false;
        }
        return true;
    }
}
