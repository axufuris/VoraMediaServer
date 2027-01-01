using Vora.Application.Books;
using Vora.Application.Comics;
using Vora.Application.Analysis;
using Vora.Application.Collections;
using Vora.Application.Collections.Requests;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Library;

namespace Vora.Application.Tests.Collections;

public class CollectionManagerInvalidationTests
{
    private readonly ICollectionRepository _repo;
    private readonly ITaskQueueManager _tasks;
    private readonly IClientNotifier _notifier;
    private readonly CollectionManager _manager;

    public CollectionManagerInvalidationTests()
    {
        _repo = Substitute.For<ICollectionRepository>();
        _tasks = Substitute.For<ITaskQueueManager>();
        _notifier = Substitute.For<IClientNotifier>();
        _manager = new CollectionManager(_repo, _tasks, _notifier, Substitute.For<IServerCalendar>(), Substitute.For<IBookRepository>(), Substitute.For<IComicRepository>());
    }

    private static Collection Existing(string? provider, string? externalId) => new()
    {
        Id = Guid.NewGuid(),
        Title = "MCU",
        SortProviderId = provider,
        ExternalListId = externalId
    };

    private static UpdateCollectionRequest Request(string? provider, string? externalId) => new()
    {
        Title = "MCU",
        SortProviderId = provider,
        ExternalListId = externalId
    };

    [Fact]
    public async Task Removing_an_item_excludes_it_from_future_syncs()
    {
        var collectionId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();

        await _manager.RemoveMediaFromCollectionAsync(collectionId, mediaId);

        await _repo.Received(1).RemoveItemFromCollectionAsync(collectionId, mediaId);
        await _repo.Received(1).AddExcludedMediaIdAsync(collectionId, mediaId);
    }

    [Fact]
    public async Task Manually_adding_an_item_clears_any_prior_exclusion()
    {
        var collectionId = Guid.NewGuid();
        var mediaId = Guid.NewGuid();

        await _manager.AddMediaToCollectionAsync(collectionId, mediaId);

        await _repo.Received(1).AddItemToCollectionAsync(collectionId, mediaId);
        await _repo.Received(1).RemoveExcludedMediaIdAsync(collectionId, mediaId);
    }

    [Fact]
    public async Task UpdateCollectionAsync_resets_cached_years_when_ordering_description_changes()
    {
        var collection = Existing("openai_chronology", "MCU in release order");
        _repo.GetForUpdateAsync(collection.Id).Returns(collection);

        await _manager.UpdateCollectionAsync(collection.Id, Request("openai_chronology", "MCU in chronological order"));

        await _repo.Received(1).ResetChronologyCacheAsync(collection.Id);
    }

    [Fact]
    public async Task UpdateCollectionAsync_resets_cached_years_when_sort_provider_changes()
    {
        var collection = Existing("trakt_list", "abc");
        _repo.GetForUpdateAsync(collection.Id).Returns(collection);

        await _manager.UpdateCollectionAsync(collection.Id, Request("openai_chronology", "abc"));

        await _repo.Received(1).ResetChronologyCacheAsync(collection.Id);
    }

    [Fact]
    public async Task UpdateCollectionAsync_keeps_cached_years_when_ordering_is_unchanged()
    {
        var collection = Existing("openai_chronology", "MCU in chronological order");
        _repo.GetForUpdateAsync(collection.Id).Returns(collection);

        await _manager.UpdateCollectionAsync(collection.Id, Request("openai_chronology", "MCU in chronological order"));

        await _repo.DidNotReceive().ResetChronologyCacheAsync(Arg.Any<Guid>());
    }
}
