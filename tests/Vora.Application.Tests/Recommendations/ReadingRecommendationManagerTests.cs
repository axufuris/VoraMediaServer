using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Ai;
using Vora.Application.Books;
using Vora.Application.Books.ViewModels;
using Vora.Application.Comics;
using Vora.Application.Media;
using Vora.Application.Recommendations;
using Vora.Application.Recommendations.Providers;
using Vora.Application.Recommendations.Reading;
using Vora.Application.Settings;
using Vora.Application.SmartLists;
using Vora.Plugins.Dtos;

namespace Vora.Application.Tests.Recommendations;

public class ReadingRecommendationManagerTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTime Now { get; } = new(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
    }

    private const string Local = "reading:Book";
    private const string Ai = "reading-ai:Book";

    private static readonly MediaAccessFilter Access = MediaAccessFilter.Everything;
    private static readonly ReadingShelfKind[] Everything = [ReadingShelfKind.Book, ReadingShelfKind.Audiobook, ReadingShelfKind.ComicSeries];

    private readonly IReadingTasteRepository _taste = Substitute.For<IReadingTasteRepository>();
    private readonly IReadingAiRows _ai = Substitute.For<IReadingAiRows>();
    private readonly IRecommendationSnapshotRepository _snapshots = Substitute.For<IRecommendationSnapshotRepository>();
    private readonly IForYouRebuildQueue _queue = Substitute.For<IForYouRebuildQueue>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly IBookRepository _books = Substitute.For<IBookRepository>();
    private readonly Clock _clock = new();
    private readonly Guid _profile = Guid.NewGuid();
    private readonly Guid _library = Guid.NewGuid();
    private readonly List<StoredProviderRows> _stored = [];
    private readonly List<Guid> _ids = Enumerable.Range(0, 10).Select(_ => Guid.NewGuid()).ToList();

    public ReadingRecommendationManagerTests()
    {
        _snapshots.GetAsync(_profile, Arg.Any<Guid?>(), Arg.Any<IReadOnlyCollection<string>>(), false)
            .Returns(call => new StoredRecommendations(_stored.Where(s => call.ArgAt<IReadOnlyCollection<string>>(2).Contains(s.ProviderId)).ToList(), null));
        _taste.GetLibraryKindAsync(_library, Arg.Any<CancellationToken>()).Returns(ReadingShelfKind.Book);
        _taste.GetFactsAsync(_profile, Arg.Any<ReadingShelfKind>(), Arg.Any<CancellationToken>()).Returns(new ReadingFacts([], [], new HashSet<Guid>()));
        _taste.GetOpenableAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Access, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<IReadOnlyCollection<Guid>>(0).ToHashSet());
        _books.GetItemsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), _profile, Access, Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<IReadOnlyCollection<Guid>>(0).Select(id => new BookListItemVM { Id = id, Title = id.ToString() }).ToList());
    }

    private ReadingRecommendationManager Manager => new(_taste, _ai, _snapshots, _queue, _settings, _books, Substitute.For<IComicRepository>(), _clock, NullLogger<ReadingRecommendationManager>.Instance);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private void Store(string provider, string title, int hoursAgo, bool isAi = false) =>
        _stored.Add(new StoredProviderRows(provider, [new RecommendationListDto { Title = title, Weight = 1, LocalItemIds = _ids.ToList(), IsAi = isAi }], _clock.Now.AddHours(-hoursAgo)));

    [Fact]
    public async Task A_library_shows_the_stored_rows_with_the_ai_rows_first()
    {
        Store(Local, "Because you read", 1);
        Store(Ai, "Salt and Fog", 1, isAi: true);

        var rows = await Manager.GetForLibraryAsync(_profile, _library, Everything, Access, Token);

        rows.Select(r => (r.Title, r.IsAi, r.Weight, r.Entries.Count)).Should().Equal(("Salt and Fog", true, 1, 10), ("Because you read", false, 2, 10));
        rows[0].Entries.Select(e => e.Id).Should().Equal(_ids);
        _queue.DidNotReceiveWithAnyArgs().TryQueue(default);
    }

    [Fact]
    public async Task Rows_older_than_the_last_finish_are_shown_and_built_again_behind_the_page()
    {
        Store(Local, "Because you read", 5);
        Store(Ai, "Salt and Fog", 5, isAi: true);
        _taste.GetLastActivityAsync(_profile, Arg.Any<CancellationToken>()).Returns(_clock.Now.AddHours(-1));

        (await Manager.GetForLibraryAsync(_profile, _library, Everything, Access, Token)).Should().HaveCount(2);

        _queue.Received(1).TryQueue(new ForYouRebuild(_profile, _library, Local));
        _queue.DidNotReceive().TryQueue(new ForYouRebuild(_profile, _library, Ai));
    }

    [Fact]
    public async Task The_first_visit_builds_the_local_rows_at_once_and_queues_the_ai_rows()
    {
        (await Manager.GetForLibraryAsync(_profile, _library, Everything, Access, Token)).Should().BeEmpty();

        await _snapshots.Received(1).SaveAsync(_profile, _library, Local, Arg.Any<IReadOnlyList<RecommendationListDto>>(), _clock.Now);
        _queue.Received(1).TryQueue(new ForYouRebuild(_profile, _library, Ai));
        await _ai.DidNotReceiveWithAnyArgs().BuildAsync(default, default, default, Token);
    }

    [Fact]
    public async Task Home_has_a_row_per_type_the_app_shows_and_never_asks_the_ai()
    {
        Store(Local, "Because you read", 1);

        var rows = await Manager.GetForHomeAsync(_profile, [ReadingShelfKind.Book], Access, [], Token);

        rows.Should().ContainSingle().Which.Title.Should().Be("For You in Books");
        (await Manager.GetForHomeAsync(_profile, [], Access, [], Token)).Should().BeEmpty();
        _queue.DidNotReceiveWithAnyArgs().TryQueue(default);
    }

    [Fact]
    public async Task A_library_of_a_type_the_app_does_not_show_has_no_rows_and_a_provider_switched_off_gives_none()
    {
        Store(Local, "Because you read", 1);

        (await Manager.GetForLibraryAsync(_profile, _library, [ReadingShelfKind.Audiobook], Access, Token)).Should().BeEmpty();
        _settings.GetPluginSettingAsync(LocalRecommendationProvider.PluginId, "is_enabled").Returns("false");
        _settings.GetPluginSettingAsync(AiConnection.PluginId, "is_enabled").Returns("false");
        (await Manager.GetForLibraryAsync(_profile, _library, Everything, Access, Token)).Should().BeEmpty();
    }

    [Fact]
    public async Task An_empty_ai_answer_is_not_kept_and_an_unknown_build_is_refused()
    {
        _ai.BuildAsync(_profile, ReadingShelfKind.Book, null, Arg.Any<CancellationToken>()).Returns([]);

        (await Manager.RebuildAsync(new ForYouRebuild(_profile, null, Ai), Token)).Should().Be(ForYouRebuildResult.NothingKept);
        (await Manager.RebuildAsync(new ForYouRebuild(_profile, null, Local), Token)).Should().Be(ForYouRebuildResult.Stored);
        (await Manager.RebuildAsync(new ForYouRebuild(_profile, null, "reading:Nonsense"), Token)).Should().Be(ForYouRebuildResult.NoProvider);

        await _snapshots.Received(1).DeleteAsync(_profile, null, Ai);
    }

    [Fact]
    public async Task The_ai_is_told_the_titles_and_authors_only_for_an_account_that_turned_it_on()
    {
        var accounts = Substitute.For<IOpenAiRecommendationRepository>();
        var openAi = Substitute.For<IOpenAiClient>();
        var read = new ReadingTitle(Guid.NewGuid(), "Harbor Lights", ReadingShelfKind.Book, _library, Guid.NewGuid(), null, null, "Ada Example", [], []);
        var unread = new ReadingTitle(Guid.NewGuid(), "Salt Road", ReadingShelfKind.Book, _library, Guid.NewGuid(), null, null, null, [], []);
        _taste.GetFactsAsync(_profile, ReadingShelfKind.Book, Arg.Any<CancellationToken>())
            .Returns(new ReadingFacts([read, unread], [new ReadingMark(read.Id, true, _clock.Now, null, null, false)], new HashSet<Guid>()));
        _taste.GetNearestAsync(Arg.Any<float[]>(), "m", ReadingShelfKind.Book, _library, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([read.Id, unread.Id]);
        openAi.GetEmbeddingModelAsync().Returns("m");
        openAi.IsConfiguredAsync().Returns(true);
        openAi.CompleteJsonAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), Arg.Any<Guid?>())
            .Returns("""{"categories":[{"title":"Salt and Fog","description":"d","vibe_keywords":"v"}]}""");
        openAi.EmbedAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns([new float[] { 1 }]);
        var rows = new ReadingAiRows(_taste, accounts, openAi);

        (await rows.BuildAsync(_profile, ReadingShelfKind.Book, _library, Token)).Should().BeEmpty();
        await openAi.DidNotReceiveWithAnyArgs().CompleteJsonAsync(default!, default!, Token, default, default, default);

        accounts.IsAiEnabledForProfileAsync(_profile).Returns(true);
        var row = (await rows.BuildAsync(_profile, ReadingShelfKind.Book, _library, Token)).Should().ContainSingle().Subject;
        row.LocalItemIds.Should().Equal(unread.Id);
        row.IsAi.Should().BeTrue();
        await openAi.Received(1).CompleteJsonAsync(AiConnection.PluginId, Arg.Is<string>(p => p.Contains("Harbor Lights by Ada Example")), Arg.Any<CancellationToken>(), Arg.Any<double?>(), Arg.Any<string?>(), _profile);
    }
}
