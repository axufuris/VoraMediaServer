using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Media;
using Vora.Application.Media.SmartPlaylists;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Playlists;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresNetworkTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static SmartPlaylistDefinition Rule(SmartPlaylistField field, SmartPlaylistOperator op, string? value = null) => new()
    {
        Root = new SmartPlaylistRuleGroup
        {
            Match = SmartPlaylistMatch.All,
            Rules = new List<SmartPlaylistRule> { new() { Field = field, Operator = op, Value = value } }
        },
        SortBy = SmartPlaylistSortBy.Title,
        SortDirection = SmartPlaylistSortDirection.Asc
    };

    [Fact]
    public async Task The_library_page_lists_each_shows_networks()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var tag = Guid.NewGuid().ToString("N")[..8];
        await using var db = database.NewContext();

        var library = new MediaLibrary { Name = "Shows " + tag, Type = LibraryType.TvShow, FolderPaths = new List<string> { "/tv/" + tag } };
        var office = new TvShow
        {
            Title = "The Office " + tag,
            LibraryId = library.Id,
            Networks = new List<Network> { new() { Id = -900001, Name = "Peacock " + tag }, new() { Id = -900002, Name = "NBC " + tag } }
        };
        var unknown = new TvShow { Title = "Home Movies " + tag, LibraryId = library.Id };
        db.AddRange(library, office, unknown);
        await db.SaveChangesAsync(cancellationToken);

        var items = await new MediaRepository(NullLogger<MediaRepository>.Instance, db)
            .GetLibraryItemsAsync(library.Id, null, true, new List<Guid>(), new List<string>(), new List<string>(), false);

        items.Single(i => i.Id == office.Id).Networks.Should().Equal("NBC " + tag, "Peacock " + tag);
        items.Single(i => i.Id == unknown.Id).Networks.Should().BeEmpty();
    }

    [Fact]
    public async Task The_library_page_lists_titles_without_their_descriptions()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var tag = Guid.NewGuid().ToString("N")[..8];
        await using var db = database.NewContext();

        var library = new MediaLibrary { Name = "Movies " + tag, Type = LibraryType.Movie, FolderPaths = new List<string> { "/movies/" + tag } };
        var arrival = new Movie { Title = "Arrival " + tag, LibraryId = library.Id, Overview = "A linguist meets visitors.", ContentRating = "PG-13" };
        db.AddRange(library, arrival);
        await db.SaveChangesAsync(cancellationToken);

        var items = await new MediaRepository(NullLogger<MediaRepository>.Instance, db)
            .GetLibraryItemsAsync(library.Id, null, true, new List<Guid>(), new List<string>(), new List<string>(), false);

        var item = items.Should().ContainSingle().Subject;
        item.Title.Should().Be(arrival.Title);
        item.ContentRating.Should().Be("PG-13");
        item.Overview.Should().BeNull();
    }

    [Fact]
    public async Task A_smart_collection_finds_titles_by_network_and_leaves_one_out()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var tag = Guid.NewGuid().ToString("N")[..8];
        await using var db = database.NewContext();

        var library = new MediaLibrary { Name = "Mixed " + tag, Type = LibraryType.TvShow, FolderPaths = new List<string> { "/mixed/" + tag } };
        var sopranos = new TvShow { Title = "The Sopranos " + tag, LibraryId = library.Id, Networks = new List<Network> { new() { Id = -900011, Name = "HBO" + tag } } };
        var severance = new TvShow { Title = "Severance " + tag, LibraryId = library.Id, Networks = new List<Network> { new() { Id = -900012, Name = "Apple TV+" + tag } } };
        var arrival = new Movie { Title = "Arrival " + tag, LibraryId = library.Id };
        var season = new Season { Title = "Season 1", TvShow = severance, SeasonNumber = 1, LibraryId = library.Id };
        var episode = new Episode { Title = "Good News About Hell " + tag, Season = season, EpisodeNumber = 1, LibraryId = library.Id };
        db.AddRange(library, sopranos, severance, arrival, season, episode);
        await db.SaveChangesAsync(cancellationToken);

        var evaluator = new SmartPlaylistEvaluator(db);
        var inLibrary = new PlaylistAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = new List<Guid> { library.Id } };

        var hbo = await evaluator.EvaluateCollectionIdsAsync(Rule(SmartPlaylistField.Network, SmartPlaylistOperator.Equals, "hbo" + tag), PlaylistMediaType.Mixed, inLibrary);
        hbo.Should().Equal(sopranos.Id);

        var notHbo = await evaluator.EvaluateCollectionIdsAsync(Rule(SmartPlaylistField.Network, SmartPlaylistOperator.NotContains, "hbo" + tag), PlaylistMediaType.Mixed, inLibrary);
        notHbo.Should().BeEquivalentTo(new[] { severance.Id, arrival.Id });

        var none = await evaluator.EvaluateCollectionIdsAsync(Rule(SmartPlaylistField.Network, SmartPlaylistOperator.IsNull), PlaylistMediaType.Mixed, inLibrary);
        none.Should().Equal(arrival.Id);

        var episodes = await evaluator.EvaluateAsync(Rule(SmartPlaylistField.Network, SmartPlaylistOperator.Contains, "apple tv+" + tag), PlaylistMediaType.Shows, Guid.NewGuid(), inLibrary);
        episodes.Select(e => e.Title).Should().Equal("Good News About Hell " + tag);
    }

    [Fact]
    public async Task A_network_new_to_the_server_is_linked_the_first_time()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var tag = Guid.NewGuid().ToString("N")[..8];
        await using var db = database.NewContext();

        var library = new MediaLibrary { Name = "Shows " + tag, Type = LibraryType.TvShow, FolderPaths = new List<string> { "/tv/" + tag } };
        var show = new TvShow { Title = "Taskmaster " + tag, LibraryId = library.Id };
        db.AddRange(library, show, new Network { Id = -900021, Name = "Channel 4 " + tag });
        await db.SaveChangesAsync(cancellationToken);

        var references = new ReferenceRepository(db);
        (await references.GetNetworksByNamesAsync(new[] { " channel 4 " + tag.ToUpperInvariant() }))
            .Select(n => n.Id).Should().Equal(-900021);
        (await references.GetLowestNetworkIdAsync()).Should().BeLessThanOrEqualTo(-900021);

        var fresh = new Network { Id = -900022, Name = "Dave " + tag };
        await references.AddNetworksAsync(new[] { fresh });
        await new MediaRepository(NullLogger<MediaRepository>.Instance, db).SetTvNetworksAsync(show.Id, new[] { fresh });

        await using var check = database.NewContext();
        var names = await check.Set<TvShow>().Where(s => s.Id == show.Id).SelectMany(s => s.Networks).Select(n => n.Name).ToListAsync(cancellationToken);
        names.Should().Equal("Dave " + tag);
    }
}
