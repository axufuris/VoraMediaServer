using System.Text.Json;
using Vora.Plugins.Providers.Tvdb;

namespace Vora.Application.Tests.Metadata;

public class TvdbNetworksTests
{
    private static JsonElement Series(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void A_series_names_its_original_network_then_its_latest()
    {
        var series = Series("""
            {
              "name": "Brooklyn Nine-Nine",
              "originalNetwork": { "id": 21, "name": "FOX", "country": "usa", "companyType": { "companyTypeId": 1, "companyTypeName": "Network" } },
              "latestNetwork": { "id": 4, "name": "NBC", "country": "usa", "companyType": { "companyTypeId": 1, "companyTypeName": "Network" } }
            }
            """);

        var networks = TvdbNetworks.From(series);

        networks.Select(n => n.Name).Should().Equal("FOX", "NBC");
        networks.Should().OnlyContain(n => n.Id == 0);
    }

    [Fact]
    public void A_series_that_never_moved_has_one_network()
    {
        var series = Series("""
            { "originalNetwork": { "id": 8, "name": "HBO" }, "latestNetwork": { "id": 8, "name": " hbo " } }
            """);

        TvdbNetworks.From(series).Select(n => n.Name).Should().Equal("HBO");
    }

    [Fact]
    public void Missing_null_or_unnamed_networks_are_left_out()
    {
        TvdbNetworks.From(Series("""{ "name": "Unknown" }""")).Should().BeEmpty();
        TvdbNetworks.From(Series("""{ "originalNetwork": null, "latestNetwork": { "id": 3, "name": "" } }""")).Should().BeEmpty();
        TvdbNetworks.From(Series("""{ "originalNetwork": { "id": 3, "name": null }, "latestNetwork": { "id": 5, "name": "AMC" } }"""))
            .Select(n => n.Name).Should().Equal("AMC");
    }

    [Fact]
    public void The_companies_list_is_not_read_as_networks()
    {
        var series = Series("""
            {
              "originalNetwork": { "id": 21, "name": "FOX" },
              "companies": [
                { "id": 21, "name": "FOX", "companyType": { "companyTypeId": 1, "companyTypeName": "Network" } },
                { "id": 900, "name": "E4", "companyType": { "companyTypeId": 1, "companyTypeName": "Network" } },
                { "id": 901, "name": "Universal Television", "companyType": { "companyTypeId": 3, "companyTypeName": "Production Company" } }
              ]
            }
            """);

        TvdbNetworks.From(series).Select(n => n.Name).Should().Equal("FOX");
    }
}
