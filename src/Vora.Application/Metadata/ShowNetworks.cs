using Vora.Domain.Entities.Media;
using Vora.Plugins.Dtos;

namespace Vora.Application.Metadata;

public sealed record ShowNetworkLinks(IReadOnlyList<Network> Linked, IReadOnlyList<Network> Added);

public static class ShowNetworks
{
    public static bool AnyNamed(IEnumerable<NetworkResult> given) =>
        given.Any(n => !string.IsNullOrWhiteSpace(n.Name));

    public static List<int> TmdbIds(IEnumerable<NetworkResult> given) =>
        given.Where(n => n.Id > 0 && !string.IsNullOrWhiteSpace(n.Name)).Select(n => n.Id).Distinct().ToList();

    public static List<string> NamesWithoutTmdbIds(IEnumerable<NetworkResult> given) =>
        given.Where(n => n.Id <= 0 && !string.IsNullOrWhiteSpace(n.Name)).Select(n => n.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static ShowNetworkLinks Resolve(IEnumerable<NetworkResult> given, IEnumerable<Network> known, int lowestKnownId)
    {
        var byId = new Dictionary<int, Network>();
        var byName = new Dictionary<string, Network>(StringComparer.OrdinalIgnoreCase);
        foreach (var network in known.OrderByDescending(n => n.Id > 0).ThenBy(n => n.Id))
        {
            byId.TryAdd(network.Id, network);
            byName.TryAdd(network.Name.Trim(), network);
        }

        var nextOwnId = Math.Min(lowestKnownId, 0);
        var linked = new List<Network>();
        var added = new List<Network>();
        foreach (var result in given)
        {
            var name = result.Name.Trim();
            if (name.Length == 0) continue;

            Network? network;
            if (result.Id > 0)
            {
                if (byId.TryGetValue(result.Id, out network))
                {
                    network.Name = name;
                    network.LogoPath = result.LogoPath ?? network.LogoPath;
                    network.OriginCountry = result.OriginCountry ?? network.OriginCountry;
                }
                else
                {
                    network = New(result.Id, name, result);
                    byId[result.Id] = network;
                    added.Add(network);
                }
                byName.TryAdd(name, network);
            }
            else if (!byName.TryGetValue(name, out network))
            {
                nextOwnId--;
                network = New(nextOwnId, name, result);
                byName[name] = network;
                added.Add(network);
            }

            if (!linked.Contains(network)) linked.Add(network);
        }

        return new ShowNetworkLinks(linked, added);
    }

    private static Network New(int id, string name, NetworkResult result) =>
        new() { Id = id, Name = name, LogoPath = result.LogoPath, OriginCountry = result.OriginCountry };
}
