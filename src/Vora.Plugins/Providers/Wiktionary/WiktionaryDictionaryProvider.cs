using System.Net.Mail;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Plugins.Providers.Wiktionary;

public sealed partial class WiktionaryDictionaryProvider : IDictionaryProvider, IPluginConnectionTest
{
    public const string PluginId = "wiktionary_dictionary";
    public const string HttpClientName = "Wiktionary";
    public const string BaseUrl = "https://en.wiktionary.org/";
    public const string ContactKey = "contact";
    public const string DefaultContact = "https://github.com/axufuris/VoraMediaServer";
    public const int MostMeanings = 12;
    public const int MostDefinitions = 10;
    public static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(3);
    private const int MostTextLength = 600;
    private const int LongestContact = 200;
    private const string NoRealLanguage = "Translingual";
    private static readonly CatalogGate SharedGate = new(new CatalogGateOptions(TimeSpan.FromMilliseconds(250)) { LongestWait = LongestWait });

    private readonly CatalogClient _client;

    private sealed record Sense(DictionaryDefinition Definition, string? FormOf);

    private sealed record Group(string Code, string? Language, string? PartOfSpeech, List<Sense> Senses);

    public string Id => PluginId;
    public string Name => "Wiktionary";
    public string Version => "1.0.0";
    public string Description => "Looks up a word while you read, in the English Wiktionary: words of many languages, explained in English. Only the word, the server's own address and the contact below are sent. No account or key.";
    public bool IsSystemPlugin => true;
    public string Type => "Dictionary";
    public string DeveloperName => "Andy Xufuris";
    public string DocumentationUrl => "https://en.wiktionary.org";
    public IEnumerable<LibraryKind> SupportedLibraryKinds => [LibraryKind.EBook];
    public CatalogCredit Credit { get; } = new("From Wiktionary, CC BY-SA 4.0", "https://creativecommons.org/licenses/by-sa/4.0/");

    public WiktionaryDictionaryProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, ILogger<WiktionaryDictionaryProvider> logger)
        : this(httpClientFactory, scopeFactory, logger, SharedGate)
    {
    }

    internal WiktionaryDictionaryProvider(IHttpClientFactory httpClientFactory, IServiceScopeFactory scopeFactory, ILogger<WiktionaryDictionaryProvider> logger, CatalogGate gate)
    {
        _client = new CatalogClient(PluginId, Name, HttpClientName, httpClientFactory, scopeFactory, logger, gate);
    }

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() =>
    [
        new()
        {
            Key = ContactKey,
            Label = "Contact",
            DefaultValue = DefaultContact,
            Placeholder = DefaultContact,
            Description = "Wikimedia, which runs Wiktionary, asks programs to say how someone can be reached if they cause trouble, and answers them more often in return. Vora's own page is filled in, so you don't have to change anything. To be reached yourself, enter a web address or an email address. It is sent with every look-up."
        }
    ];

    public Task<bool> IsConfiguredAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

    public async Task<CatalogAnswer<DictionaryEntry>> LookUpAsync(string word, string language, CancellationToken cancellationToken = default)
    {
        DictionaryEntry? elsewhere = null;
        foreach (var spelling in Spellings(word))
        {
            var answer = await GetAsync(spelling, cancellationToken);
            if (answer.Status == CatalogStatus.Unavailable) return CatalogAnswer<DictionaryEntry>.Unavailable(answer.Problem, answer.RetryAtUtc);
            if (answer.Value is not { } groups) continue;

            var wanted = groups.Where(group => group.Code == language).ToList();
            if (wanted.Count > 0)
            {
                var (meanings, whole) = await WithRootsAsync(spelling, wanted, language, cancellationToken);
                return CatalogAnswer<DictionaryEntry>.Found(Entry(spelling, meanings) with { IsWhole = whole });
            }
            elsewhere ??= Entry(spelling, groups.Select(group => Meaning(spelling, group)));
        }
        return elsewhere == null ? CatalogAnswer<DictionaryEntry>.NotFound() : CatalogAnswer<DictionaryEntry>.Found(elsewhere);
    }

    public Task<PluginConnectionTestResult> TestConnectionAsync(IReadOnlyDictionary<string, string> settings, CancellationToken cancellationToken = default) =>
        settings.GetValueOrDefault(ContactKey)?.Trim() is { Length: > 0 } entered && UsableContact(entered) == null
            ? Task.FromResult(PluginConnectionTestResult.Fail("Enter a full web address, such as https://example.com, or an email address as the contact."))
            : _client.TestAsync(new CatalogRequest(Address("book"), "wiktionary") { Contact = UsableContact(settings.GetValueOrDefault(ContactKey)) ?? DefaultContact }, cancellationToken);

    private async Task<(List<DictionaryMeaning> Meanings, bool Whole)> WithRootsAsync(string word, List<Group> groups, string language, CancellationToken cancellationToken)
    {
        var meanings = new List<DictionaryMeaning>();
        string? root = null;
        var whole = true;
        List<Group> rootGroups = [];
        foreach (var group in groups)
        {
            meanings.Add(Meaning(word, group));
            if (group.Senses[0].FormOf is not { } formOf || formOf == word) continue;
            if (root == null)
            {
                root = formOf;
                var answer = await GetAsync(formOf, cancellationToken);
                whole = answer.Status != CatalogStatus.Unavailable;
                rootGroups = answer.Value?.Where(other => other.Code == language).ToList() ?? [];
            }
            if (root != formOf) continue;
            meanings.AddRange(rootGroups.Where(other => other.PartOfSpeech == group.PartOfSpeech).Select(other => Meaning(formOf, other)));
            rootGroups.RemoveAll(other => other.PartOfSpeech == group.PartOfSpeech);
        }
        return (meanings, whole);
    }

    private async Task<CatalogAnswer<List<Group>>> GetAsync(string word, CancellationToken cancellationToken)
    {
        var contact = UsableContact(await _client.SettingAsync(ContactKey)) ?? DefaultContact;
        var answer = await _client.GetAsync(new CatalogRequest(Address(word), "wiktionary") { Contact = contact }, cancellationToken);
        return answer.Map(json =>
        {
            var groups = Read(json.Root);
            return groups.Count > 0 ? groups : null;
        });
    }

    private static List<Group> Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return [];
        var groups = new List<Group>();
        foreach (var language in root.EnumerateObject().Where(property => property.Value.ValueKind == JsonValueKind.Array))
        {
            foreach (var part in language.Value.EnumerateArray())
            {
                if (part.Text("language") == NoRealLanguage) continue;
                var senses = part.Items("definitions").Select(ReadSense).OfType<Sense>().DistinctBy(sense => sense.Definition.Text).Take(MostDefinitions).ToList();
                if (senses.Count > 0) groups.Add(new Group(language.Name, part.Text("language"), part.Text("partOfSpeech"), senses));
            }
        }
        return groups;
    }

    private static Sense? ReadSense(JsonElement definition)
    {
        if (definition.Text("definition") is not { } html || FirstLine(html) is not { } text) return null;
        var example = definition.Items("parsedExamples").Select(item => item.Text("example")).OfType<string>().Select(FirstLine).OfType<string>().FirstOrDefault();
        return new Sense(new DictionaryDefinition(text, example), FormOf().Match(html) is { Success: true } match ? Uri.UnescapeDataString(match.Groups[1].Value).Replace('_', ' ') : null);
    }

    private static string? FirstLine(string html)
    {
        var text = CatalogText.FromHtml(Comment().Replace(html, string.Empty))?.Split('\n')[0].Trim();
        if (string.IsNullOrEmpty(text)) return null;
        return text.Length <= MostTextLength ? text : $"{text[..MostTextLength].TrimEnd()}…";
    }

    private static DictionaryMeaning Meaning(string word, Group group) =>
        new(word, group.Language, group.PartOfSpeech, group.Senses.ConvertAll(sense => sense.Definition));

    private static DictionaryEntry Entry(string word, IEnumerable<DictionaryMeaning> meanings) =>
        new(word, meanings.Take(MostMeanings).ToList(), $"{BaseUrl}wiki/{Uri.EscapeDataString(word)}");

    private static IEnumerable<string> Spellings(string word)
    {
        var owner = word.EndsWith("'s", StringComparison.OrdinalIgnoreCase) ? word[..^2] : word;
        return new[] { word, word.ToLowerInvariant(), owner, owner.ToLowerInvariant() }.Where(spelling => spelling.Length > 0).Distinct(StringComparer.Ordinal);
    }

    private static string? UsableContact(string? entered)
    {
        if (entered?.Trim() is not { Length: > 0 and <= LongestContact } contact || contact.Any(letter => letter is <= ' ' or > '~' or '(' or ')' or '\\')) return null;
        var isWebAddress = Uri.TryCreate(contact, UriKind.Absolute, out var address) && (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps);
        return isWebAddress || MailAddress.TryCreate(contact, out _) ? contact : null;
    }

    private static string Address(string word) => $"{BaseUrl}api/rest_v1/page/definition/{Uri.EscapeDataString(word)}";

    [GeneratedRegex("""form-of-definition-link[^>]*>(?:<[^a][^>]*>)*<a\b[^>]*\bhref="/wiki/([^"#]+)""", RegexOptions.NonBacktracking)]
    private static partial Regex FormOf();

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline | RegexOptions.NonBacktracking)]
    private static partial Regex Comment();
}
