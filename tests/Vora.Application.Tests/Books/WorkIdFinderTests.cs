using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Vora.Application.Books.Joining;
using Vora.Application.Requests;
using Vora.Application.Requests.ViewModels;
using Vora.Plugins;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Books;

public class WorkIdFinderTests
{
    private readonly IWorkIdRepository _books = Substitute.For<IWorkIdRepository>();
    private readonly IRequestRepository _requests = Substitute.For<IRequestRepository>();
    private readonly IReadingRequestProvider _plugin = Substitute.For<IReadingRequestProvider>();
    private readonly Dictionary<Guid, List<string>> _saved = [];

    public WorkIdFinderTests()
    {
        _plugin.Id.Returns("server");
        _plugin.SupportedLibraryKinds.Returns([LibraryKind.EBook]);
        _requests.GetAllServersAsync().Returns([new RequestServerVM { ProviderId = "server", Hostname = "books.test", IsEnabled = true }]);
        _books.SaveAsync(Arg.Do<IReadOnlyDictionary<Guid, List<string>>>(ids => { foreach (var (id, found) in ids) _saved[id] = found; }), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
    }

    private Task FindAsync() => new WorkIdFinder(_books, _requests, [_plugin], NullLogger<WorkIdFinder>.Instance).FindAsync(TestContext.Current.CancellationToken);

    private static BookFilesToFind Book(string path, long? size = 10, bool wasAsked = false) => new(Guid.NewGuid(), [(path, size)], wasAsked);

    private void Wanted(params BookFilesToFind[] books) => _books.GetWithoutIdsAsync(Arg.Any<CancellationToken>()).Returns([.. books]);

    private void Server(params ServerBookFile[] files) => _plugin.GetBookFilesAsync(Arg.Any<RequestServerConnection>(), Arg.Any<CancellationToken>()).Returns(RequestAnswer<IReadOnlyList<ServerBookFile>>.Of(files));

    [Fact]
    public async Task A_book_is_known_by_its_file_wherever_the_folders_are_mounted()
    {
        var (same, other, unclear, retried) = (Book("/media/ebooks/Ann Lee/Whale/whale.epub"), Book("/media/ebooks/Ann Lee/Voyage/voyage.epub"), Book("/media/ebooks/Bo Ray/Dune/dune.epub"), Book("/media/Cy/Fox/fox.epub", wasAsked: true));
        Wanted(same, other, unclear, retried);
        Server(new(@"D:\Books\Ann Lee\Whale\Whale.epub", 10, ["gr:1"]), new("/books/Voyage/voyage.epub", 11, ["gr:2"]), new("/a/Dune/dune.epub", 10, ["gr:3"]), new("/b/Dune/dune.epub", 10, ["gr:4"]));

        await FindAsync();

        _saved.Should().HaveCount(3);
        _saved[same.BookId].Should().Equal("gr:1");
        _saved[other.BookId].Should().BeEmpty();
        _saved[unclear.BookId].Should().BeEmpty();
    }

    [Fact]
    public async Task Nothing_is_kept_when_the_server_gives_no_answer_and_it_is_not_asked_without_new_books()
    {
        Wanted(Book("/a/b/c.epub"));
        _plugin.GetBookFilesAsync(Arg.Any<RequestServerConnection>(), Arg.Any<CancellationToken>()).Returns(RequestAnswer<IReadOnlyList<ServerBookFile>>.Failed(RequestProblem.Unreachable, "No answer"));
        await FindAsync();

        Wanted(Book("/a/b/c.epub", wasAsked: true));
        await FindAsync();

        _saved.Should().BeEmpty();
        await _plugin.Received(1).GetBookFilesAsync(Arg.Any<RequestServerConnection>(), Arg.Any<CancellationToken>());
    }
}
