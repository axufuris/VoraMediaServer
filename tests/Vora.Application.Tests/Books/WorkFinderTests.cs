using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Vora.Application.Books.Joining;
using Vora.Application.Settings;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Books;

public class WorkFinderTests
{
    private readonly IWorkRepository _books = Substitute.For<IWorkRepository>();
    private readonly IBookWorkProvider _provider = Substitute.For<IBookWorkProvider>();
    private readonly BookToName _one = new(Guid.NewGuid(), "Whale Hunt", "Ann Lee");
    private readonly BookToName _two = new(Guid.NewGuid(), "Long Voyage", "Ann Lee");
    private readonly BookToName _three = new(Guid.NewGuid(), "Other", "Ann Lee");

    public WorkFinderTests()
    {
        _provider.Id.Returns("source");
        _books.GetWithoutOtherHalfAsync("source", Arg.Any<DateTime>(), WorkFinder.MostAtOnce, Arg.Any<CancellationToken>()).Returns([_one, _two, _three]);
    }

    private Task<int> FindAsync() => new WorkFinder(_books, [_provider], Substitute.For<ISystemSettingsRepository>(), NullLogger<WorkFinder>.Instance).FindAsync(TestContext.Current.CancellationToken);

    private void Answers(BookToName book, CatalogAnswer<BookWorkFacts> answer) => _provider.FindWorkAsync(book.Title, book.Author, Arg.Any<CancellationToken>()).Returns(answer);

    [Fact]
    public async Task Answers_are_kept_and_an_unreachable_source_is_asked_again_later()
    {
        Answers(_one, CatalogAnswer<BookWorkFacts>.Found(new BookWorkFacts("Q1")));
        Answers(_two, CatalogAnswer<BookWorkFacts>.NotFound());
        Answers(_three, CatalogAnswer<BookWorkFacts>.Unavailable(CatalogProblem.RateLimited));

        (await FindAsync()).Should().Be(1);

        await _books.Received(1).SaveAsync(_one.Id, "source", "Q1", Arg.Any<CancellationToken>());
        await _books.Received(1).SaveAsync(_two.Id, "source", null, Arg.Any<CancellationToken>());
        await _books.DidNotReceive().SaveAsync(_three.Id, Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_source_that_breaks_stops_the_questions_but_not_the_task()
    {
        _provider.FindWorkAsync(_one.Title, _one.Author, Arg.Any<CancellationToken>()).Returns<Task<CatalogAnswer<BookWorkFacts>>>(_ => throw new InvalidOperationException("broken"));

        (await FindAsync()).Should().Be(0);

        await _provider.Received(1).FindWorkAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
}
