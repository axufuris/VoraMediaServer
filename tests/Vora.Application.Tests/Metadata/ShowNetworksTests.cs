using Vora.Application.Metadata;
using Vora.Domain.Entities.Media;
using Vora.Plugins.Dtos;

namespace Vora.Application.Tests.Metadata;

public class ShowNetworksTests
{
    private static NetworkResult Tmdb(int id, string name, string? logo = null) => new() { Id = id, Name = name, LogoPath = logo };

    private static NetworkResult Named(string name) => new() { Name = name };

    [Fact]
    public void A_known_TMDB_network_is_linked_and_takes_TMDBs_name()
    {
        var writtenByTvdb = new Network { Id = 49, Name = "AMC" };

        var links = ShowNetworks.Resolve([Tmdb(49, "HBO", "/hbo.png")], [writtenByTvdb], 0);

        links.Linked.Should().Equal(writtenByTvdb);
        links.Added.Should().BeEmpty();
        writtenByTvdb.Name.Should().Be("HBO");
        writtenByTvdb.LogoPath.Should().Be("/hbo.png");
    }

    [Fact]
    public void A_new_TMDB_network_keeps_TMDBs_id()
    {
        var links = ShowNetworks.Resolve([Tmdb(213, "Netflix")], [], 0);

        links.Added.Should().ContainSingle().Which.Id.Should().Be(213);
        links.Linked.Should().Equal(links.Added);
    }

    [Fact]
    public void A_network_without_a_TMDB_id_is_found_by_its_name()
    {
        var hbo = new Network { Id = 49, Name = "HBO" };

        var links = ShowNetworks.Resolve([Named("hbo ")], [hbo], 49);

        links.Linked.Should().Equal(hbo);
        links.Added.Should().BeEmpty();
    }

    [Fact]
    public void A_name_shared_by_two_networks_finds_TMDBs()
    {
        var ours = new Network { Id = -2, Name = "HBO" };
        var tmdbs = new Network { Id = 49, Name = "HBO" };

        var links = ShowNetworks.Resolve([Named("HBO")], [ours, tmdbs], -2);

        links.Linked.Should().Equal(tmdbs);
    }

    [Fact]
    public void A_new_network_without_a_TMDB_id_gets_an_id_below_every_other()
    {
        ShowNetworks.Resolve([Named("Fuji TV")], [], 5).Added.Single().Id.Should().Be(-1);

        var links = ShowNetworks.Resolve([Named("Fuji TV"), Named("TV Tokyo")], [], -3);

        links.Added.Select(n => n.Id).Should().Equal(-4, -5);
    }

    [Fact]
    public void Blank_names_are_left_out_and_a_network_is_linked_once()
    {
        var links = ShowNetworks.Resolve([Tmdb(49, "HBO"), Named(" "), Tmdb(49, "HBO"), Named("HBO")], [], 0);

        links.Linked.Should().ContainSingle().Which.Id.Should().Be(49);
        links.Added.Should().ContainSingle();
    }

    [Fact]
    public void The_names_to_look_up_are_the_ones_without_a_TMDB_id()
    {
        NetworkResult[] given = [Tmdb(49, "HBO"), Named("AMC"), Named("amc"), Named("")];

        ShowNetworks.TmdbIds(given).Should().Equal(49);
        ShowNetworks.NamesWithoutTmdbIds(given).Should().Equal("AMC");
    }
}
