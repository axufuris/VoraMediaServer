using Microsoft.Extensions.Logging;
using Vora.Application.Libraries;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Domain.Enums;

namespace Vora.Application.Metadata;

public interface IRetiredRatingsProviders
{
    Task MoveLibrariesOffAsync();
}

public sealed class RetiredRatingsProviders(
    ILibraryRepository libraries,
    ISystemSettingsRepository settings,
    ITaskQueueManager taskQueue,
    ILogger<RetiredRatingsProviders> logger) : IRetiredRatingsProviders
{
    public const string OmdbRottenTomatoes = "omdb_rotten_tomatoes";
    public const string MdbListRottenTomatoes = "mdblist_rotten_tomatoes";
    public const string OmdbMetacritic = "omdb_metacritic";

    public async Task MoveLibrariesOffAsync()
    {
        var affected = (await libraries.GetAllLibrariesAsync())
            .Where(library => library.ThirdPartyRating1ProviderId == OmdbRottenTomatoes || library.ThirdPartyRating2ProviderId == OmdbRottenTomatoes)
            .ToList();
        if (affected.Count == 0) return;

        var hasMdbListKey = !string.IsNullOrWhiteSpace(await settings.GetPluginSettingAsync("mdblist_collection_sync", "api_key"));
        var hasOmdbKey = !string.IsNullOrWhiteSpace(await settings.GetPluginSettingAsync("omdb_imdb", "api_key"));

        foreach (var library in affected)
        {
            var (slot1, slot2) = Replace(library.Type, library.ThirdPartyRating1ProviderId, library.ThirdPartyRating2ProviderId, hasMdbListKey, hasOmdbKey);
            library.ThirdPartyRating1ProviderId = slot1;
            library.ThirdPartyRating2ProviderId = slot2;
            await libraries.UpdateLibraryAsync(library);
            await libraries.ForgetRatingsChecksAsync(library.Id);
            taskQueue.QueueRefreshLibraryRatings(library.Id);

            logger.LogInformation(
                "OMDb no longer has Rotten Tomatoes scores, so library {Library} now takes its third-party ratings from {Rating1} and {Rating2}, and its titles are asked again.",
                library.Name, slot1 ?? "nothing", slot2 ?? "nothing");
        }
    }

    public static (string? Slot1, string? Slot2) Replace(LibraryType type, string? slot1, string? slot2, bool hasMdbListKey, bool hasOmdbKey)
    {
        var replacement = hasMdbListKey ? MdbListRottenTomatoes
            : type == LibraryType.Movie && hasOmdbKey ? OmdbMetacritic
            : null;

        var newSlot1 = slot1 == OmdbRottenTomatoes ? Unless(replacement, slot2) : slot1;
        var newSlot2 = slot2 == OmdbRottenTomatoes ? Unless(replacement, newSlot1) : slot2;
        return (newSlot1, newSlot2);

        static string? Unless(string? candidate, string? otherSlot) => candidate == otherSlot ? null : candidate;
    }
}
