using Microsoft.Extensions.Logging.Abstractions;
using System.Linq.Expressions;
using Vora.Application.Analysis;
using Vora.Application.Books;
using Vora.Application.Libraries;
using Vora.Application.Media;
using Vora.Application.Notifications;
using Vora.Application.Requests;
using Vora.Application.Requests.Approval;
using Vora.Application.Requests.Dtos;
using Vora.Application.Requests.ViewModels;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Requests;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using BookFormat = Vora.Domain.Enums.BookFormat;
using Asked = Vora.Plugins.Dtos.BookFormat;

namespace Vora.Application.Tests.Requests;

public class ReadingRequestTests
{
    private const string Title = "The Paper Lighthouse";
    private const string Author = "Ada Example";
    private readonly IRequestRepository _requests = Substitute.For<IRequestRepository>();
    private readonly IRequestedBookRepository _books = Substitute.For<IRequestedBookRepository>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly ILibraryRepository _libraries = Substitute.For<ILibraryRepository>();
    private readonly IRequestNotificationService _email = Substitute.For<IRequestNotificationService>();
    private readonly IAdminNotificationManager _notices = Substitute.For<IAdminNotificationManager>();
    private readonly IReadingRequestProvider _plugin = Substitute.For<IReadingRequestProvider>();
    private readonly IReadingWatchlist _watchlist = Substitute.For<IReadingWatchlist>();
    private readonly ServerSetting _settings = new() { RequestApprovalMode = RequestApprovalMode.Automatic };
    private readonly User _account = new() { Email = "sam@example.com", DisplayName = "Sam", CanRequestMedia = true, HasAllLibraryAccess = true };
    private readonly UserProfile _profile;
    private readonly List<MediaRequest> _saved = [];
    private readonly RequestServerVM _server;
    private readonly RequestManager _manager;
    private readonly ReadingRequestManager _reading;
    private readonly IComicIssueListings _listings = Substitute.For<IComicIssueListings>();
    private readonly IReadingApprovalRepository _shelf = Substitute.For<IReadingApprovalRepository>();

    public ReadingRequestTests()
    {
        _profile = new UserProfile { Name = "Sam", UserId = _account.Id, HasAllLibraryAccess = true };
        _server = Server("Book");
        _plugin.Id.Returns("made_up_books");
        _plugin.SupportedMediaTypes.Returns(["Book", "EBook", "Audiobook"]);
        Accepts();
        _users.GetProfileByIdAsync(_profile.Id).Returns(_profile);
        _users.GetUserByIdAsync(_account.Id).Returns(_account);
        _requests.GetAllServersAsync().Returns(_ => [_server]);
        _requests.GetServerAsync(Arg.Any<Guid?>(), Arg.Any<string>()).Returns(_ => _server);
        _requests.GetRequestAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(call => _saved.FirstOrDefault(r => r.ExternalId == call.ArgAt<string>(0) && r.Type == call.ArgAt<string>(1)));
        _requests.GetRequestByIdAsync(Arg.Any<Guid>()).Returns(call => _saved.FirstOrDefault(r => r.Id == call.Arg<Guid>()));
        _requests.GetRequestsAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<string>()).Returns(call => _saved.Where(r => r.Type == call.Arg<string>()).ToDictionary(r => r.ExternalId));
        _requests.GetOpenRequestsAsync().Returns(_ => _saved.Where(r => r.Status is RequestStatus.Pending or RequestStatus.Processing).ToList());
        _requests.When(r => r.AddRequestAsync(Arg.Any<MediaRequest>())).Do(call => _saved.Add(call.Arg<MediaRequest>()));
        _books.FindCandidatesAsync(Arg.Any<RequestedBook>(), Arg.Any<CancellationToken>()).Returns([]);
        _libraries.GetAllProjectedAsync(Arg.Any<Expression<Func<MediaLibrary, LibraryType>>>()).Returns([LibraryType.EBook, LibraryType.Audiobook]);

        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(_ => _settings);
        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(IEnumerable<IVoraPlugin>)).Returns(new IVoraPlugin[] { _plugin });
        services.GetService(typeof(IAdminNotificationManager)).Returns(_notices);
        var approval = new RequestApprovalManager(settings, _users, _requests, new ReadingApprovalFacts(_shelf, _requests, services, NullLogger<ReadingApprovalFacts>.Instance), services, NullLogger<RequestApprovalManager>.Instance);
        _manager = new RequestManager(_requests, Substitute.For<IMediaRepository>(), _users, _email, Substitute.For<IClientNotifier>(), NullLogger<RequestManager>.Instance, services, approval, _books);
        _shelf.GetAuthorsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([]);
        _shelf.GetSeriesBeingReadAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns([]);
        _reading = new ReadingRequestManager(_manager, _requests, _books, _users, _libraries, approval, _watchlist, _listings, [_plugin]);
    }

    private void AsksConditionally(Action<RequestApprovalRules>? change = null, params SeriesPlace[] series)
    {
        var rules = RequestApprovalRules.Recommended();
        rules.AutoApproveEBooks = false;
        change?.Invoke(rules);
        _settings.RequestApprovalMode = RequestApprovalMode.Conditional;
        _settings.RequestApprovalRules = rules.ToJson();
        _plugin.FindTitlesAsync(Arg.Any<RequestServerConnection>(), "hc:501", Arg.Any<CancellationToken>())
            .Returns(RequestAnswer<IReadOnlyList<RequestTitle>>.Of([new RequestTitle { Id = "hc:501", Title = Title, Creator = Author, Series = series }]));
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(2, true)]
    [InlineData(5, false)]
    public async Task Sends_the_next_book_of_a_series_the_profile_is_reading(int position, bool isSent)
    {
        AsksConditionally(rules => rules.ApproveKnownAuthors = false, new SeriesPlace("Harbour Tales", position));
        _shelf.GetSeriesBeingReadAsync(_profile.Id, Arg.Any<CancellationToken>()).Returns([new SeriesOnShelf("The Harbour Tales", Author, 3)]);

        (await RequestAsync(Ask("EBook")))?.RequestStatus.Should().Be(isSent ? RequestStatus.Processing : RequestStatus.Pending);
    }

    [Fact]
    public async Task Finds_the_servers_own_entry_for_a_book_seen_elsewhere()
    {
        _plugin.FindTitlesAsync(Arg.Any<RequestServerConnection>(), Title, Arg.Any<CancellationToken>()).Returns(RequestAnswer<IReadOnlyList<RequestTitle>>.Of([
            new RequestTitle { Id = "hc:1", Title = Title, Creator = "Bo Sample", Formats = [Asked.EBook] },
            new RequestTitle { Id = "hc:2", Title = "Paper Lighthouse", Creator = Author, Formats = [Asked.EBook] }]));
        _plugin.FindTitlesAsync(Arg.Any<RequestServerConnection>(), $"{Title} {Author}", Arg.Any<CancellationToken>()).Returns(RequestAnswer<IReadOnlyList<RequestTitle>>.Of([]));

        (await _reading.MatchAsync(_profile.Id, "EBook", Title, Author, TestContext.Current.CancellationToken))?.Title?.ExternalId.Should().Be("hc:2");
        (await _reading.MatchAsync(_profile.Id, "Comic", Title, null, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task Does_not_take_another_authors_series_of_the_same_name_for_it()
    {
        AsksConditionally(null, new SeriesPlace("Harbour Tales", 4));
        _shelf.GetSeriesBeingReadAsync(_profile.Id, Arg.Any<CancellationToken>()).Returns([new SeriesOnShelf("Harbour Tales", "Bo Sample", 3)]);

        (await RequestAsync(Ask("EBook")))?.RequestStatus.Should().Be(RequestStatus.Pending);
    }

    [Theory]
    [InlineData(Author, true)]
    [InlineData("Ada Example Smith", false)]
    public async Task Sends_a_book_by_an_author_in_the_library(string shelved, bool isSent)
    {
        AsksConditionally();
        _shelf.GetAuthorsAsync("Example", Arg.Any<CancellationToken>()).Returns([shelved]);

        (await RequestAsync(Ask("EBook")))?.RequestStatus.Should().Be(isSent ? RequestStatus.Processing : RequestStatus.Pending);
    }

    [Fact]
    public async Task Believes_the_request_server_and_not_the_app_about_the_author()
    {
        AsksConditionally();
        _shelf.GetAuthorsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(["Bo Sample"]);
        var ask = Ask("EBook");
        ask.Author = "Bo Sample";

        (await RequestAsync(ask))?.RequestStatus.Should().Be(RequestStatus.Pending);
    }

    [Theory]
    [InlineData(9, true)]
    [InlineData(10, false)]
    public async Task Holds_a_request_over_the_weekly_limit_whatever_it_is_for(int others, bool isSent)
    {
        AsksConditionally(rules => rules.AutoApproveEBooks = true);
        _shelf.CountTitlesRequestedAsync(_account.Id, Arg.Any<DateTime>(), "hc:501", Arg.Any<CancellationToken>()).Returns(others);

        (await RequestAsync(Ask("EBook")))?.RequestStatus.Should().Be(isSent ? RequestStatus.Processing : RequestStatus.Pending);
        if (!isSent) _saved.Should().ContainSingle().Which.ApprovalReasons.Should().Equal(RequestApprovalReasons.WeeklyLimitReached);
    }

    private static CreateReadingRequestDto AskForComic() => new() { Type = "Comic", ExternalId = "18166", Title = "Harbor Watch", Year = 2016 };

    private void TakesComics()
    {
        _server.MediaType = "Comic";
        _plugin.SupportedMediaTypes.Returns(["Comic"]);
        _plugin.RequestAsync(Arg.Any<RequestServerConnection>(), Arg.Any<ReadingRequest>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([new RequestPartResult()]);
        _plugin.FindTitlesAsync(Arg.Any<RequestServerConnection>(), "cv:18166", Arg.Any<CancellationToken>())
            .Returns(RequestAnswer<IReadOnlyList<RequestTitle>>.Of([new RequestTitle { Id = "18166", Title = "The Harbor Watch", Year = 2016 }]));
        _libraries.GetAllProjectedAsync(Arg.Any<Expression<Func<MediaLibrary, LibraryType>>>()).Returns([LibraryType.Comic]);
        _shelf.GetComicSeriesNameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((string?)null);
        _books.FindComicSeriesAsync(Arg.Any<RequestedComic>(), Arg.Any<CancellationToken>()).Returns((Guid?)null);
        _books.GetAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns([]);
    }

    [Fact]
    public async Task An_id_from_another_service_is_never_sent_to_the_request_app()
    {
        TakesComics();
        var ask = AskForComic();
        ask.ProviderId = "anilist_discovery";

        (await RequestAsync(ask)).Should().BeNull();

        _saved.Should().BeEmpty();
        await _watchlist.DidNotReceiveWithAnyArgs().AddAsync(default, new WatchlistRequest(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_comic_request_is_sent_and_closed_when_an_issue_of_that_run_arrives()
    {
        TakesComics();
        (await RequestAsync(AskForComic()))?.RequestStatus.Should().Be(RequestStatus.Processing);
        await _watchlist.Received(1).AddAsync(_profile.Id, Arg.Is<WatchlistRequest>(w => w.ExternalId == "18166" && w.Type == "Comic" && w.Year == 2016), Arg.Any<CancellationToken>());

        await _manager.ArrivedAsync(Guid.NewGuid(), [Guid.NewGuid()], TestContext.Current.CancellationToken);
        _saved.Single().Status.Should().Be(RequestStatus.Processing);

        var series = Guid.NewGuid();
        _books.FindComicSeriesAsync(new RequestedComic("18166", BookNames.TitleKey("Harbor Watch"), 2016), Arg.Any<CancellationToken>()).Returns(series);
        await _manager.ArrivedAsync(Guid.NewGuid(), [Guid.NewGuid()], TestContext.Current.CancellationToken);

        _saved.Single().Status.Should().Be(RequestStatus.Available);
        await _email.Received(1).NotifyRequestAvailableAsync(_saved.Single(), series, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task One_missing_issue_is_asked_for_alone_and_done_when_that_issue_arrives()
    {
        TakesComics();
        AsksConditionally(rules => rules.ApproveKnownComics = true);
        _shelf.GetComicSeriesNameAsync(BookNames.TitleKey("Harbor Watch"), Arg.Any<CancellationToken>()).Returns("Harbor Watch");
        var ask = AskForComic();
        (ask.ExternalId, ask.Title) = ("18166#3", "Harbor Watch #3");

        (await RequestAsync(ask))?.RequestStatus.Should().Be(RequestStatus.Processing);

        await _plugin.Received(1).RequestAsync(Arg.Any<RequestServerConnection>(), Arg.Is<ReadingRequest>(r => r.Id == "18166" && r.IssueNumbers.SequenceEqual(new[] { "3" })), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _watchlist.DidNotReceiveWithAnyArgs().AddAsync(default, new WatchlistRequest(), Arg.Any<CancellationToken>());

        _books.FindComicSeriesAsync(new RequestedComic("18166", BookNames.TitleKey("Harbor Watch"), 2016), Arg.Any<CancellationToken>()).Returns(Guid.NewGuid());
        await _manager.ArrivedAsync(Guid.NewGuid(), [Guid.NewGuid()], TestContext.Current.CancellationToken);
        _saved.Single().Status.Should().Be(RequestStatus.Processing);

        _books.FindComicSeriesAsync(new RequestedComic("18166", BookNames.TitleKey("Harbor Watch"), 2016, "3"), Arg.Any<CancellationToken>()).Returns(Guid.NewGuid());
        await _manager.ArrivedAsync(Guid.NewGuid(), [Guid.NewGuid()], TestContext.Current.CancellationToken);
        _saved.Single().Status.Should().Be(RequestStatus.Available);
    }

    [Fact]
    public async Task Missing_issues_leave_out_what_the_library_or_the_request_app_has()
    {
        TakesComics();
        var run = new ComicRunToComplete(Guid.NewGuid(), "Harbor Watch", "18166", 2016, [new("001", null), new("4", "6")]);
        _books.GetComicRunAsync(run.Id, Arg.Any<CancellationToken>()).Returns(run);
        _listings.GetAsync(run, _plugin, Arg.Any<RequestServerConnection>(), Arg.Any<CancellationToken>()).Returns(new ComicIssueListing("18166",
        [
            new("10", "Last light", null, null, false, false), new("1", null, null, null, false, false), new("2", null, null, null, false, true),
            new("3", null, null, null, true, true), new("5", null, null, null, false, false), new("1.MU", null, null, null, false, false)
        ]));
        _saved.Add(new MediaRequest { ExternalId = "18166#10", Type = "Comic", Title = "Harbor Watch #10", Status = RequestStatus.Pending });

        var missing = await _reading.GetMissingIssuesAsync(_profile.Id, run.Id, TestContext.Current.CancellationToken);

        missing?.Titles.Select(title => (title.ExternalId, title.Title, title.RequestStatus)).Should().Equal(
            ("18166#1.MU", "Harbor Watch #1.MU", null), ("18166#2", "Harbor Watch #2", RequestStatus.Processing), ("18166#10", "Harbor Watch #10", RequestStatus.Pending));
        _profile.HasAllLibraryAccess = false;
        (await _reading.GetMissingIssuesAsync(_profile.Id, run.Id, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Theory]
    [InlineData("Harbor Watch", true, true)]
    [InlineData("Harbor Watch", false, false)]
    [InlineData(null, true, false)]
    public async Task Sends_more_of_a_comic_in_the_library_while_that_rule_is_on(string? shelved, bool isOn, bool isSent)
    {
        TakesComics();
        AsksConditionally(rules => rules.ApproveKnownComics = isOn);
        _shelf.GetComicSeriesNameAsync(BookNames.TitleKey("Harbor Watch"), Arg.Any<CancellationToken>()).Returns(shelved);

        (await RequestAsync(AskForComic()))?.RequestStatus.Should().Be(isSent ? RequestStatus.Processing : RequestStatus.Pending);
    }

    private static RequestServerVM Server(string type, string settings = "{}") => new()
    {
        Id = Guid.NewGuid(), Name = "Made-up books", ProviderId = "made_up_books", MediaType = type, Hostname = "books.test", Port = 1234, ApiKey = "k",
        UrlBase = "", IsEnabled = true, IsDefault = true, ProviderSettingsJson = settings
    };

    private void Accepts() => _plugin.RequestAsync(Arg.Any<RequestServerConnection>(), Arg.Any<ReadingRequest>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
        .Returns(call => call.Arg<ReadingRequest>().Formats.Select(format => new RequestPartResult { Format = format }).ToList());

    private void Refuses(string reason) => _plugin.RequestAsync(Arg.Any<RequestServerConnection>(), Arg.Any<ReadingRequest>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
        .Returns([new RequestPartResult { Problem = RequestProblem.Refused, Message = reason }]);

    private void OnShelf(params BookOnShelf[] shelf)
    {
        _books.FindCandidatesAsync(Arg.Any<RequestedBook>(), Arg.Any<CancellationToken>()).Returns(shelf.ToList());
        _books.GetAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(call => shelf.Where(b => call.Arg<IReadOnlyCollection<Guid>>().Contains(b.Id)).ToList());
    }

    private static BookOnShelf Shelved(BookFormat format, string title = Title, string authors = Author, string? asin = null) => new(Guid.NewGuid(), format, title, authors, asin, null);

    private static CreateReadingRequestDto Ask(string type, bool both = false, string id = "hc:501") => new() { Type = type, ExternalId = id, Title = Title, Author = Author, BothFormats = both };

    private Task<WatchlistRequestVM?> RequestAsync(CreateReadingRequestDto ask) => _reading.RequestAsync(_profile.Id, ask, TestContext.Current.CancellationToken);

    private async Task SentFormatsAsync(params Asked[] formats) => await _plugin.Received(1).RequestAsync(
        Arg.Any<RequestServerConnection>(), Arg.Is<ReadingRequest>(r => r.Formats.SequenceEqual(formats)), Arg.Any<string>(), Arg.Any<CancellationToken>());

    [Theory]
    [InlineData("EBook", Asked.EBook)]
    [InlineData("audiobook", Asked.Audiobook)]
    public async Task A_book_request_goes_to_the_book_server_in_its_own_format(string type, Asked format)
    {
        var outcome = await RequestAsync(Ask(type));

        outcome!.RequestStatus.Should().Be(RequestStatus.Processing);
        outcome.CouldNotSend.Should().BeFalse();
        _saved.Should().ContainSingle().Which.Type.Should().Be(format.ToString());
        await SentFormatsAsync(format);
        await _watchlist.Received(1).AddAsync(_profile.Id, Arg.Is<WatchlistRequest>(w => w.ExternalId == "hc:501" && w.ProviderId == "made_up_books" && w.Type == format.ToString() && w.Author == Author), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_refused_request_keeps_the_reason_and_tells_the_admins_and_a_later_success_clears_it()
    {
        Refuses("Pick a root folder first.");

        var outcome = await RequestAsync(Ask("EBook"));

        outcome!.CouldNotSend.Should().BeTrue();
        outcome.RequestStatus.Should().Be(RequestStatus.Pending);
        var request = _saved.Single();
        request.ApprovalReasons.Should().Equal(RequestApprovalReasons.CouldNotSend);
        request.ApprovalNotes.Should().Equal("Pick a root folder first.");
        await _notices.Received(1).RaiseAsync(AdminNotificationSeverity.Warning, Arg.Any<string>(), Arg.Is<string>(text => text.Contains(Title) && text.Contains("root folder")), Arg.Any<string>(), true);

        Accepts();
        (await _manager.SendRequestAsync(request.Id, cancellationToken: TestContext.Current.CancellationToken)).IsSent.Should().BeTrue();
        request.ApprovalReasons.Should().BeEmpty();
        request.ApprovalNotes.Should().BeEmpty();
        request.Status.Should().Be(RequestStatus.Processing);
    }

    [Fact]
    public async Task Both_formats_are_one_request_only_when_the_server_lets_the_person_choose()
    {
        await RequestAsync(Ask("EBook", both: true));
        await SentFormatsAsync(Asked.EBook);

        _saved.Clear();
        _server.ProviderSettingsJson = """{"letPersonChoose":true}""";
        await RequestAsync(Ask("EBook", both: true));

        _saved.Should().ContainSingle();
        await SentFormatsAsync(Asked.EBook, Asked.Audiobook);
    }

    [Fact]
    public async Task A_request_for_both_formats_counts_for_each_of_them()
    {
        _plugin.FindTitlesAsync(Arg.Any<RequestServerConnection>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(RequestAnswer<IReadOnlyList<RequestTitle>>.Of([
            new RequestTitle { Id = "hc:501", Title = Title, Creator = Author, Formats = [Asked.EBook, Asked.Audiobook] }]));
        _server.ProviderSettingsJson = """{"letPersonChoose":true}""";
        await RequestAsync(Ask("EBook", both: true));

        (await _reading.SearchAsync(_profile.Id, "Audiobook", "paper", TestContext.Current.CancellationToken))!.Titles.Single().RequestStatus.Should().Be(RequestStatus.Processing);
        (await RequestAsync(Ask("Audiobook")))!.RequestStatus.Should().Be(RequestStatus.Processing);
        _saved.Should().ContainSingle();

        _saved.Single().Status = RequestStatus.Available;
        await RequestAsync(Ask("Audiobook"));
        _saved.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_format_already_on_the_shelf_is_not_asked_for_again()
    {
        _server.ProviderSettingsJson = """{"letPersonChoose":true}""";
        OnShelf(Shelved(BookFormat.EBook));

        (await RequestAsync(Ask("EBook")))!.RequestStatus.Should().Be(RequestStatus.Available);
        _saved.Should().BeEmpty();

        await RequestAsync(Ask("EBook", both: true));
        _saved.Should().ContainSingle().Which.Type.Should().Be("Audiobook");
        await SentFormatsAsync(Asked.Audiobook);
    }

    public static TheoryData<string> Limits => ["libraries", "account libraries", "book ratings", "film ratings", "unrated"];

    [Theory]
    [MemberData(nameof(Limits))]
    public async Task A_limited_account_can_neither_search_nor_request(string limit)
    {
        switch (limit)
        {
            case "libraries": _profile.HasAllLibraryAccess = false; break;
            case "account libraries": _account.HasAllLibraryAccess = false; break;
            case "book ratings": _profile.AllowedBookRatings = ["Everyone"]; break;
            case "film ratings": _profile.AllowedMovieRatings = ["PG"]; break;
            default: _profile.BlockUnratedContent = true; break;
        }

        (await _reading.GetTypesAsync(_profile.Id)).Should().BeEmpty();
        (await _reading.SearchAsync(_profile.Id, "EBook", "paper", TestContext.Current.CancellationToken)).Should().BeNull();
        (await RequestAsync(Ask("EBook"))).Should().BeNull();
        (await _manager.ProcessWatchlistAdditionAsync("hc:501", "made_up_books", Title, "EBook", "", _profile.Id, null)).Should().BeNull();
        _saved.Should().BeEmpty();
    }

    [Fact]
    public async Task Only_types_with_a_library_and_a_server_are_offered()
    {
        _libraries.GetAllProjectedAsync(Arg.Any<Expression<Func<MediaLibrary, LibraryType>>>()).Returns([LibraryType.Movie, LibraryType.Audiobook, LibraryType.Comic]);

        (await _reading.GetTypesAsync(_profile.Id)).Select(type => type.Type).Should().Equal("Audiobook");

        _settings.RequestApprovalMode = RequestApprovalMode.Disabled;
        (await _reading.GetTypesAsync(_profile.Id)).Should().BeEmpty();
    }

    [Fact]
    public async Task Both_formats_are_offered_only_when_the_library_keeps_both()
    {
        _server.ProviderSettingsJson = """{"letPersonChoose":true}""";
        (await _reading.GetTypesAsync(_profile.Id)).Should().OnlyContain(type => type.LetsPersonChoose);

        _libraries.GetAllProjectedAsync(Arg.Any<Expression<Func<MediaLibrary, LibraryType>>>()).Returns([LibraryType.Audiobook]);
        (await _reading.GetTypesAsync(_profile.Id)).Should().ContainSingle().Which.LetsPersonChoose.Should().BeFalse();
        await RequestAsync(Ask("Audiobook", both: true));
        await SentFormatsAsync(Asked.Audiobook);
    }

    [Fact]
    public async Task A_search_marks_what_is_requested_and_passes_on_why_it_failed()
    {
        _plugin.FindTitlesAsync(Arg.Any<RequestServerConnection>(), "paper", Arg.Any<CancellationToken>()).Returns(RequestAnswer<IReadOnlyList<RequestTitle>>.Of([
            new RequestTitle { Id = "hc:501", Title = Title, Creator = Author, Formats = [Asked.EBook, Asked.Audiobook] },
            new RequestTitle { Id = "hc:502", Title = "Only To Hear", Creator = Author, Formats = [Asked.Audiobook] }]));
        await RequestAsync(Ask("EBook"));

        var found = await _reading.SearchAsync(_profile.Id, "EBook", " paper ", TestContext.Current.CancellationToken);

        var title = found!.Titles.Should().ContainSingle().Subject;
        title.RequestStatus.Should().Be(RequestStatus.Processing);
        title.HasBothFormats.Should().BeTrue();

        _plugin.FindTitlesAsync(Arg.Any<RequestServerConnection>(), "down", Arg.Any<CancellationToken>()).Returns(RequestAnswer<IReadOnlyList<RequestTitle>>.Failed(RequestProblem.Unreachable, "It didn't answer."));
        (await _reading.SearchAsync(_profile.Id, "EBook", "down", TestContext.Current.CancellationToken))!.Message.Should().Be("It didn't answer.");
    }

    [Fact]
    public async Task A_book_that_arrives_closes_its_request_and_tells_the_requester()
    {
        await RequestAsync(Ask("Audiobook"));
        var (wrongFormat, other, right) = (Shelved(BookFormat.EBook), Shelved(BookFormat.Audiobook, authors: "Someone Else"), Shelved(BookFormat.Audiobook, "The Paper Lighthouse: A Novel", "Ada Example; Bo Sample"));
        OnShelf(wrongFormat, other, right);

        await _manager.ArrivedAsync(Guid.NewGuid(), [wrongFormat.Id, other.Id], TestContext.Current.CancellationToken);
        _saved.Single().Status.Should().Be(RequestStatus.Processing);

        await _manager.ArrivedAsync(Guid.NewGuid(), [right.Id], TestContext.Current.CancellationToken);
        _saved.Single().Status.Should().Be(RequestStatus.Available);
        await _email.Received(1).NotifyRequestAvailableAsync(_saved.Single(), right.Id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_request_for_both_formats_waits_for_both()
    {
        _server.ProviderSettingsJson = """{"letPersonChoose":true}""";
        await RequestAsync(Ask("EBook", both: true));
        var (book, recording) = (Shelved(BookFormat.EBook), Shelved(BookFormat.Audiobook));

        OnShelf(book);
        await _manager.ArrivedAsync(Guid.NewGuid(), [book.Id], TestContext.Current.CancellationToken);
        _saved.Single().Status.Should().Be(RequestStatus.Processing);

        OnShelf(book, recording);
        await _manager.ArrivedAsync(Guid.NewGuid(), [recording.Id], TestContext.Current.CancellationToken);
        _saved.Single().Status.Should().Be(RequestStatus.Available);
    }

    [Fact]
    public async Task A_failure_while_matching_never_reaches_the_scan()
    {
        _requests.GetOpenRequestsAsync().Returns<List<MediaRequest>>(_ => throw new InvalidOperationException("down"));

        var act = () => _manager.ArrivedAsync(Guid.NewGuid(), [Guid.NewGuid()], TestContext.Current.CancellationToken);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Progress_comes_from_the_server_the_request_was_sent_to()
    {
        await RequestAsync(Ask("EBook"));
        _plugin.GetStateAsync(Arg.Any<RequestServerConnection>(), Arg.Any<ReadingRequest>(), Arg.Any<CancellationToken>())
            .Returns(RequestAnswer<IReadOnlyList<RequestPartState>>.Of([new RequestPartState { Stage = RequestStage.Downloading, Percent = 40 }]));

        var progress = await _manager.GetProgressAsync(_saved.Single().Id, TestContext.Current.CancellationToken);

        progress!.Stage.Should().Be(RequestStage.Downloading);
        progress.Percent.Should().Be(40);
    }

    [Theory]
    [InlineData(RequestStage.Available, RequestStage.NotRequested, RequestStage.NotRequested)]
    [InlineData(RequestStage.Searching, RequestStage.NeedsAttention, RequestStage.NeedsAttention)]
    public async Task Progress_of_both_formats_is_the_one_furthest_behind(RequestStage first, RequestStage second, RequestStage shown)
    {
        await RequestAsync(Ask("EBook"));
        _plugin.GetStateAsync(Arg.Any<RequestServerConnection>(), Arg.Any<ReadingRequest>(), Arg.Any<CancellationToken>())
            .Returns(RequestAnswer<IReadOnlyList<RequestPartState>>.Of([new RequestPartState { Stage = first }, new RequestPartState { Stage = second }]));

        (await _manager.GetProgressAsync(_saved.Single().Id, TestContext.Current.CancellationToken))!.Stage.Should().Be(shown);
    }

    [Theory]
    [InlineData("The Paper Lighthouse", "Ada Example", true)]
    [InlineData("Paper Lighthouse", "ada example", true)]
    [InlineData("The Paper Lighthouse: A Novel", "Ada Example", true)]
    [InlineData("The Paper Lighthouse 2", "Ada Example", false)]
    [InlineData("The Paper Lighthouse", "Bo Sample", false)]
    [InlineData("The Paper Lighthouse", "", false)]
    public void Without_a_shared_id_the_title_and_an_author_have_to_agree(string title, string authors, bool isIt)
    {
        RequestedBook.Of("hc:501", Title, "EBook", new ReadingRequestDetails { Author = Author }).Is(Shelved(BookFormat.EBook, title, authors)).Should().Be(isIt);
    }

    [Fact]
    public void A_shared_id_is_enough_on_its_own()
    {
        var wanted = RequestedBook.Of("az:B0ABCDEFGH", "Another Name", "Audiobook", new ReadingRequestDetails());

        wanted.Is(Shelved(BookFormat.Audiobook, asin: "B0ABCDEFGH")).Should().BeTrue();
        wanted.Is(Shelved(BookFormat.EBook, asin: "B0ABCDEFGH")).Should().BeFalse();
    }

    [Theory]
    [InlineData("EBook", true)]
    [InlineData("Audiobook", true)]
    [InlineData("Comic", false)]
    public void The_recommended_rules_send_books_and_hold_comics(string type, bool approves)
    {
        var decision = RequestApprovalPolicy.Decide(RequestApprovalMode.Conditional, RequestApprovalRules.Recommended(), RequestedTitle.Of(type));

        decision.Approve.Should().Be(approves);
        decision.Reasons.Should().Equal(approves ? [] : [RequestApprovalReasons.ComicsRequireApproval]);
    }

    [Theory]
    [InlineData("Book", "EBook", true)]
    [InlineData("Book", "Audiobook", true)]
    [InlineData("Book", "Comic", false)]
    [InlineData("EBook", "Audiobook", false)]
    [InlineData("movie", "Movie", true)]
    public void A_book_server_takes_both_book_formats(string server, string request, bool serves) =>
        RequestTypes.Serves(server, request).Should().Be(serves);
}
