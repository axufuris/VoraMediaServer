using Vora.Application.Requests.ViewModels;
using Vora.Plugins.Dtos;

namespace Vora.Application.Requests;

public static class RequestTypes
{
    public const string EBook = "EBook";
    public const string Audiobook = "Audiobook";
    public const string Comic = "Comic";
    public const string AnyBook = "Book";

    public static bool IsReading(string type) => IsBook(type) || Same(type, Comic);

    public static bool IsBook(string type) => Same(type, EBook) || Same(type, Audiobook);

    public static string Canonical(string type) =>
        Same(type, EBook) ? EBook : Same(type, Audiobook) ? Audiobook : Same(type, Comic) ? Comic : type;

    public static string InASentence(string type) => Canonical(type) switch
    {
        EBook => "e-book",
        Audiobook => "audiobook",
        Comic => "comic",
        _ => type
    };

    public static string LookUpTerm(string type, string externalId) => Same(type, Comic) ? $"cv:{externalId}" : externalId;

    public static string Invitation(string type) => Canonical(type) switch
    {
        EBook or Comic => "Read",
        Audiobook => "Listen",
        _ => "Watch"
    };

    public static bool Serves(string serverType, string requestType) =>
        Same(serverType, requestType) || Same(serverType, AnyBook) && IsBook(requestType);

    public static IReadOnlyList<BookFormat> Formats(string type) =>
        Same(type, EBook) ? [BookFormat.EBook] : Same(type, Audiobook) ? [BookFormat.Audiobook] : [];

    public static IEnumerable<RequestServerVM> ServersFor(IEnumerable<RequestServerVM> servers, string type) => servers
        .Where(server => server.IsEnabled && Serves(server.MediaType, type))
        .OrderByDescending(server => server.IsDefault)
        .ThenByDescending(server => Same(server.MediaType, type));

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
}
