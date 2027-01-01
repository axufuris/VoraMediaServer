using System.Text.Json;
using Vora.Application.Books;
using Vora.Application.Comics.Names;
using Vora.Application.Libraries;
using Vora.Application.Requests.Approval;
using Vora.Application.Requests.Dtos;
using Vora.Application.Requests.ViewModels;
using Vora.Application.Users;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Requests;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Requests;

public interface IReadingRequestManager
{
    Task<IReadOnlyList<ReadingRequestTypeVM>> GetTypesAsync(Guid profileId);
    Task<RequestableTitlesVM?> SearchAsync(Guid profileId, string type, string query, CancellationToken cancellationToken = default);
    Task<RequestableMatchVM?> MatchAsync(Guid profileId, string type, string title, string? author, CancellationToken cancellationToken = default);
    Task<RequestableTitlesVM?> GetMissingIssuesAsync(Guid profileId, Guid runId, CancellationToken cancellationToken = default);
    Task<WatchlistRequestVM?> RequestAsync(Guid profileId, CreateReadingRequestDto dto, CancellationToken cancellationToken = default);
}

public sealed class ReadingRequestManager(
    IRequestManager requests,
    IRequestRepository repository,
    IRequestedBookRepository books,
    IUserRepository users,
    ILibraryRepository libraries,
    IRequestApprovalManager approval,
    IReadingWatchlist watchlist,
    IComicIssueListings listings,
    IEnumerable<IVoraPlugin> plugins) : IReadingRequestManager
{
    private const int LongestId = 64;
    private const int LongestTitle = 500;
    private const int LongestAddress = 1024;
    private static readonly string[] Types = [RequestTypes.EBook, RequestTypes.Audiobook, RequestTypes.Comic];

    private sealed record Taker(string Type, RequestServerVM Server, IReadingRequestProvider Plugin);

    public async Task<IReadOnlyList<ReadingRequestTypeVM>> GetTypesAsync(Guid profileId)
    {
        var takers = await TakersAsync(profileId);
        return takers.Select(taker => new ReadingRequestTypeVM
        {
            Type = taker.Type,
            LetsPersonChoose = LetsPersonChoose(taker) && TakesBoth(takers, taker),
            StartsOnBoth = Setting(taker.Server, taker.Type == RequestTypes.EBook ? "ebookRequestAddsAudiobook" : "audiobookRequestAddsEbook")
        }).ToList();
    }

    public async Task<RequestableTitlesVM?> SearchAsync(Guid profileId, string type, string query, CancellationToken cancellationToken = default)
    {
        if (await TakerAsync(profileId, type) is not { } taker) return null;
        if (string.IsNullOrWhiteSpace(query)) return new RequestableTitlesVM();

        var answer = await taker.Plugin.FindTitlesAsync(Connection(taker.Server), query.Trim(), cancellationToken);
        if (answer.Value == null) return new RequestableTitlesVM { Message = answer.Message };

        var formats = RequestTypes.Formats(taker.Type);
        var titles = answer.Value
            .Where(title => title.Id.Length <= LongestId && (formats.Count == 0 || title.Formats.Contains(formats[0])))
            .ToList();
        var requested = await repository.GetRequestsAsync(titles.Select(title => title.Id), taker.Type);
        var withOther = RequestTypes.IsBook(taker.Type)
            ? await repository.GetRequestsAsync(titles.Select(title => title.Id), OtherFormat(taker.Type))
            : [];

        var found = new List<RequestableTitleVM>();
        foreach (var title in titles)
        {
            found.Add(new RequestableTitleVM
            {
                ExternalId = title.Id,
                Title = title.Title,
                Author = title.Creator,
                Year = title.Year,
                Publisher = title.Publisher,
                Description = title.Description,
                IssueCount = title.IssueCount,
                CoverUrl = title.CoverUrl,
                HasBothFormats = title.Formats.Distinct().Count() > 1,
                MediaItemId = await OnShelfAsync(taker.Type, title.Id, title.Title, title.Creator, title.Year, cancellationToken),
                RequestStatus = (requested.GetValueOrDefault(title.Id) ?? OpenForBoth(withOther.GetValueOrDefault(title.Id)))?.Status
            });
        }
        return new RequestableTitlesVM { Titles = found };
    }

    public async Task<RequestableMatchVM?> MatchAsync(Guid profileId, string type, string title, string? author, CancellationToken cancellationToken = default)
    {
        string[] queries = string.IsNullOrWhiteSpace(author) ? [title] : [$"{title} {author}", title];
        RequestableTitlesVM? found = null;
        foreach (var query in queries)
        {
            found = await SearchAsync(profileId, type, query, cancellationToken);
            if (found == null) return null;
            if (found.Message != null) break;
            if (found.Titles.FirstOrDefault(candidate => IsSameTitle(type, title, author, candidate)) is { } match) return new RequestableMatchVM { Title = match };
        }
        return new RequestableMatchVM { Message = found?.Message };
    }

    public async Task<RequestableTitlesVM?> GetMissingIssuesAsync(Guid profileId, Guid runId, CancellationToken cancellationToken = default)
    {
        if (await TakerAsync(profileId, RequestTypes.Comic) is not { } taker || await books.GetComicRunAsync(runId, cancellationToken) is not { } run) return null;
        if (run.Issues.Count == 0) return new RequestableTitlesVM();

        var listing = await listings.GetAsync(run, taker.Plugin, Connection(taker.Server), cancellationToken);
        if (listing.RunId is not { } comicVineId) return new RequestableTitlesVM { Message = listing.Message };
        var missing = listing.Issues
            .Where(issue => !issue.IsOnServer)
            .Select(issue => (Number: ComicIssueRequest.Clean(issue.Number), Issue: issue))
            .Where(listed => listed.Number is { } number && !run.Issues.Any(shelved => shelved.Holds(number)))
            .DistinctBy(listed => listed.Number)
            .OrderBy(listed => ComicFileNames.OrderOf(listed.Number) ?? decimal.MaxValue)
            .ThenBy(listed => listed.Number, StringComparer.Ordinal)
            .Select(listed => new RequestableTitleVM
            {
                ExternalId = ComicIssueRequest.IdOf(comicVineId, listed.Number ?? string.Empty),
                Title = ComicIssueRequest.TitleOf(run.SeriesTitle, listed.Number ?? string.Empty),
                IssueNumber = listed.Number,
                Year = run.Year,
                Description = listed.Issue.Title,
                ReleaseDate = listed.Issue.Date,
                CoverUrl = listed.Issue.CoverUrl,
                RequestStatus = listed.Issue.IsWanted ? RequestStatus.Processing : null
            })
            .ToList();
        var requested = await repository.GetRequestsAsync(missing.Select(title => title.ExternalId), taker.Type);
        foreach (var title in missing) title.RequestStatus = requested.GetValueOrDefault(title.ExternalId)?.Status ?? title.RequestStatus;
        return new RequestableTitlesVM { Titles = missing };
    }

    private static bool IsSameTitle(string type, string title, string? author, RequestableTitleVM candidate)
    {
        if (!RequestTypes.IsBook(type)) return BookNames.TitleKey(title) is { Length: > 0 } key && key == BookNames.TitleKey(candidate.Title);
        var format = RequestTypes.Canonical(type) == RequestTypes.EBook ? Vora.Domain.Enums.BookFormat.EBook : Vora.Domain.Enums.BookFormat.Audiobook;
        return RequestedBook.Of(string.Empty, title, type, new ReadingRequestDetails { Author = author })
            .Is(new BookOnShelf(Guid.Empty, format, candidate.Title, candidate.Author, null, null));
    }

    public async Task<WatchlistRequestVM?> RequestAsync(Guid profileId, CreateReadingRequestDto dto, CancellationToken cancellationToken = default)
    {
        var takers = await TakersAsync(profileId);
        if (takers.FirstOrDefault(known => known.Type == RequestTypes.Canonical(dto.Type)) is not { } taker) return null;
        if (dto.ProviderId is { Length: > 0 } provider && provider != taker.Server.ProviderId) return null;
        if (string.IsNullOrWhiteSpace(dto.ExternalId) || dto.ExternalId.Length > LongestId || string.IsNullOrWhiteSpace(dto.Title)) return null;

        var isOneIssue = taker.Type == RequestTypes.Comic && dto.ExternalId.Contains('#');
        if (isOneIssue && ComicIssueRequest.Read(dto.ExternalId).Number == null) return null;

        var chooses = LetsPersonChoose(taker);
        var wanted = chooses && dto.BothFormats && TakesBoth(takers, taker) ? new[] { taker.Type, OtherFormat(taker.Type) } : [taker.Type];

        var missing = new List<string>();
        foreach (var type in wanted)
        {
            if (await OnShelfAsync(type, dto.ExternalId.Trim(), dto.Title, dto.Author, dto.Year, cancellationToken) == null) missing.Add(type);
        }
        if (missing.Count == 0) return new WatchlistRequestVM { RequestStatus = RequestStatus.Available };

        var asked = new List<MediaRequest?>();
        foreach (var type in missing)
        {
            asked.Add(await HeldByAsync(dto.ExternalId.Trim(), type));
        }

        var outcome = missing.Count == 2 && asked.All(request => request == null)
            ? await SendAsync(profileId, dto, taker, taker.Type, bothFormats: true, chooses)
            : await SendEachAsync(profileId, dto, taker, missing.Zip(asked, (type, request) => request?.Type ?? type).Distinct(), chooses);

        if (outcome != null && !isOneIssue) await KeepOnWatchlistAsync(profileId, dto, taker, cancellationToken);
        return outcome;
    }

    private Task KeepOnWatchlistAsync(Guid profileId, CreateReadingRequestDto dto, Taker taker, CancellationToken cancellationToken) =>
        watchlist.AddAsync(profileId, new WatchlistRequest
        {
            ExternalId = dto.ExternalId.Trim(),
            ProviderId = taker.Server.ProviderId,
            Type = taker.Type,
            Title = dto.Title,
            Author = dto.Author,
            PosterUrl = WebAddress(dto.CoverUrl),
            Year = dto.Year
        }, cancellationToken);

    private async Task<WatchlistRequestVM?> SendEachAsync(Guid profileId, CreateReadingRequestDto dto, Taker taker, IEnumerable<string> types, bool chooses)
    {
        WatchlistRequestVM? outcome = null;
        foreach (var type in types)
        {
            var sent = await SendAsync(profileId, dto, taker, type, bothFormats: false, chooses);
            if (outcome == null || sent?.CouldNotSend == true) outcome = sent;
        }
        return outcome;
    }

    private async Task<MediaRequest?> HeldByAsync(string externalId, string type)
    {
        if (await repository.GetRequestAsync(externalId, type) is { } own) return own;
        return RequestTypes.IsBook(type) ? OpenForBoth(await repository.GetRequestAsync(externalId, OtherFormat(type))) : null;
    }

    private static MediaRequest? OpenForBoth(MediaRequest? request) =>
        request is { Status: RequestStatus.Pending or RequestStatus.Approved or RequestStatus.Processing } && ReadingRequestDetails.Read(request.DetailsJson).BothFormats ? request : null;

    private static bool LetsPersonChoose(Taker taker) => RequestTypes.IsBook(taker.Type) && Setting(taker.Server, "letPersonChoose");

    private static bool TakesBoth(IReadOnlyList<Taker> takers, Taker taker) =>
        takers.Any(other => other.Type == OtherFormat(taker.Type) && other.Server.Id == taker.Server.Id);

    private static string OtherFormat(string type) => type == RequestTypes.EBook ? RequestTypes.Audiobook : RequestTypes.EBook;

    private Task<WatchlistRequestVM?> SendAsync(Guid profileId, CreateReadingRequestDto dto, Taker taker, string type, bool bothFormats, bool onlyAskedFormats) =>
        requests.ProcessWatchlistAdditionAsync(
            dto.ExternalId.Trim(),
            taker.Server.ProviderId,
            Shorten(dto.Title.Trim(), LongestTitle),
            type,
            WebAddress(dto.CoverUrl),
            profileId,
            null,
            new ReadingRequestDetails
            {
                Author = string.IsNullOrWhiteSpace(dto.Author) ? null : Shorten(dto.Author.Trim(), LongestTitle),
                Year = dto.Year,
                BothFormats = bothFormats,
                OnlyAskedFormats = onlyAskedFormats
            });

    private Task<Guid?> OnShelfAsync(string type, string externalId, string title, string? author, int? year, CancellationToken cancellationToken) =>
        books.FindOnShelfAsync(type, externalId, title, new ReadingRequestDetails { Author = author, Year = year }, cancellationToken);

    private async Task<Taker?> TakerAsync(Guid profileId, string type) =>
        (await TakersAsync(profileId)).FirstOrDefault(taker => taker.Type == RequestTypes.Canonical(type));

    private async Task<IReadOnlyList<Taker>> TakersAsync(Guid profileId)
    {
        if (await users.GetProfileByIdAsync(profileId) is not { } profile || await users.GetUserByIdAsync(profile.UserId) is not { CanRequestMedia: true } account) return [];
        if (!ReadingRequestLimits.MayRequest(account, profile)) return [];
        if ((await approval.ForAccountAsync(account)).Mode == RequestApprovalMode.Disabled) return [];

        var kept = (await libraries.GetAllProjectedAsync(library => library.Type)).Select(type => type.ToString()).ToHashSet(StringComparer.Ordinal);
        var servers = await repository.GetAllServersAsync();
        var readers = plugins.OfType<IReadingRequestProvider>().ToList();
        return Types
            .Where(kept.Contains)
            .Select(type => RequestTypes.ServersFor(servers, type).FirstOrDefault(server => server.IsDefault) is { } server
                && readers.FirstOrDefault(plugin => plugin.Id == server.ProviderId) is { } plugin
                    ? new Taker(type, server, plugin)
                    : null)
            .OfType<Taker>()
            .ToList();
    }

    private static RequestServerConnection Connection(RequestServerVM server) =>
        RequestServerConnection.To(server.Hostname, server.Port, server.UseSsl, server.UrlBase, server.ApiKey);

    private static bool Setting(RequestServerVM server, string name)
    {
        try
        {
            using var settings = JsonDocument.Parse(string.IsNullOrWhiteSpace(server.ProviderSettingsJson) ? "{}" : server.ProviderSettingsJson);
            return settings.RootElement.ValueKind == JsonValueKind.Object
                && settings.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string WebAddress(string? address) =>
        address is { Length: <= LongestAddress } && Uri.TryCreate(address, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? address : string.Empty;

    private static string Shorten(string text, int longest) => text.Length > longest ? text[..longest] : text;
}
