using Vora.Plugins.Dtos;

namespace Vora.Plugins.Interfaces;

public interface IMediaWebhookProvider : IVoraPlugin
{
    string DefaultConnectionName { get; }

    string SetupInstructions { get; }

    string? RequestServerProviderId => null;

    IEnumerable<MediaWebhookSettingDefinition> GetConnectionSettingDefinitions() => Array.Empty<MediaWebhookSettingDefinition>();

    string RootFolderApiPath => "api/v3/rootfolder";

    LibraryKind? ResolveLibraryKind(IReadOnlyDictionary<string, string> settings);

    IReadOnlyList<LibraryKind> ResolveLibraryKinds(IReadOnlyDictionary<string, string> settings) =>
        ResolveLibraryKind(settings) is { } kind ? [kind] : [];

    MediaWebhookParseResult Parse(string body, IReadOnlyDictionary<string, string> settings);
}
