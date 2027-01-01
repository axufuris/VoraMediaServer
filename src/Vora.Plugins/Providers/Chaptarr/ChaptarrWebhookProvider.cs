using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.Arr;

namespace Vora.Plugins.Providers.Chaptarr;

public class ChaptarrWebhookProvider : ArrWebhookProviderBase
{
    public ChaptarrWebhookProvider() : base("Chaptarr")
    {
    }

    public override string Id => "chaptarr_webhook";
    public override string Name => "Chaptarr Webhook";
    public override string Description => "Lets Chaptarr tell Vora when an e-book or audiobook is imported, upgraded, renamed, retagged or deleted, so the library updates at once. Add a Webhook connection in Chaptarr (Settings, Connect) pointing at Vora.";
    protected override LibraryKind Kind => LibraryKind.EBook;
    public override IReadOnlyList<LibraryKind> Kinds => [LibraryKind.EBook, LibraryKind.Audiobook];
    public override string RequestServerProviderId => ChaptarrRequestProvider.PluginId;
    public override string RootFolderApiPath => "api/v1/rootfolder";
    public override string SetupInstructions =>
        "In Chaptarr, open Settings, then Connect, and add a Webhook connection.\n" +
        "Paste the address above into URL and leave Method on POST.\n" +
        "Set Username to anything (such as vora) and Password to the secret above.\n" +
        "Tick its import, upgrade, rename, retag, author delete, book delete and book file delete triggers.\n" +
        "Press Test. It should appear under Recent deliveries as a test received.";

    public override MediaWebhookParseResult Parse(string body, IReadOnlyDictionary<string, string> settings)
    {
        using var document = Open(body);
        var root = document.RootElement;
        var eventName = Text(root, "eventType") ?? string.Empty;
        var instance = Text(root, "instanceName");

        switch (eventName)
        {
            case "Test":
                return MediaWebhookParseResult.Test(instance);

            case "Download":
            {
                var added = Paths(Items(root, "bookFiles")).Distinct().ToList();
                var deleted = Paths(Items(root, "deletedFiles"));
                return MediaWebhookParseResult.Of(eventName, instance, Additions(added).Concat(Removals(deleted, added)));
            }

            case "Rename":
                return MediaWebhookParseResult.Of(eventName, instance, Renames(Items(root, "renamedBookFiles")));

            case "Retag":
                return MediaWebhookParseResult.Of(eventName, instance, Additions(Paths([Child(root, "bookFile")])));

            case "BookFileDelete":
                return MediaWebhookParseResult.Of(eventName, instance, Removals(Paths([Child(root, "bookFile")]), []));

            case "AuthorDelete":
            case "BookDelete":
                return MediaWebhookParseResult.Of(eventName, instance, Flag(root, "deletedFiles") ? FolderRemoval(Text(Child(root, "author"), "path")) : []);

            default:
                return MediaWebhookParseResult.Ignored(eventName, instance);
        }
    }
}
