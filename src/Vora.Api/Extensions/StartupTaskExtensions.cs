using System.Runtime.ExceptionServices;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Vora.Application.Iptv;
using Vora.Application.Libraries;
using Vora.Application.Plugins;
using Vora.Application.Settings;
using Vora.Application.Watchers;
using Vora.Infrastructure.FileSystem;
using Vora.Infrastructure.Persistence;
using Vora.Transcoding.Hosting;

namespace Vora.Api.Extensions;

public static class StartupTaskExtensions
{
    public static async Task RunVoraStartupTasksAsync(this WebApplication app)
    {
        if (VoraHostOptions.StartupTasksRunAtHostStart)
        {
            return;
        }

        await RunAsync(app.Services, app.Environment);
    }

    internal static async Task RunAsync(IServiceProvider services, IHostEnvironment environment)
    {
        if (environment.IsEnvironment("Testing"))
        {
            return;
        }

        EnterChildProcessJob(services);
        await MigrateDatabaseAsync(services);
        await EnsureServerSettingsAsync(services);
        await CheckStorageFoldersAsync(services);
        await SeedPluginSettingsFromEnvironmentAsync(services);
        await MoveOffRetiredAiModelsAsync(services);
        await KeepRetiredTemplatesAsync(services);
        await DecideAllowedHoursNoticeAsync(services);
        await MoveLibrariesOffRetiredRatingsProvidersAsync(services);
        await RefreshSeasonRatingsAsync(services);
        await RemoveUnwantedLinkedVideosAsync(services);
        await RestoreMeasuredLengthsAsync(services);
        await ForgetOverlaysOfOtherTitlesAsync(services);
        await FillInMissingResolutionsAsync(services);
        await MergeEpisodeRangeTitlesAsync(services);
        await RefreshVoraPosterAddressesAsync(services);
        await UseReadableDeviceNamesAsync(services);
        await RemoveEmbeddingsKeptFromAiAsync(services);
        await QueueScrubSheetSplitAsync(services);
        await QueueBooksToReadAgainAsync(services);
        await QueueComicsToReadAgainAsync(services);
        await RemoveOnlineEndMarkersFromEpisodeRangesAsync(services);
        await PreloadIptvEpgCacheAsync(services);
    }

    private static async Task KeepRetiredTemplatesAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        try
        {
            await scope.ServiceProvider.GetRequiredService<Vora.Application.Templates.IRetiredTemplateKeeper>().KeepInUseAsync();
        }
        catch (Exception ex)
        {
            scope.ServiceProvider.GetRequiredService<ILogger<Program>>().LogError(ex, "Could not keep the client templates that are no longer built in; it is tried again at the next start.");
        }
    }

    private static async Task DecideAllowedHoursNoticeAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        try
        {
            await scope.ServiceProvider.GetRequiredService<Vora.Application.Users.AccessHours.IAllowedHoursNotice>().DecideAsync();
        }
        catch (Exception ex)
        {
            scope.ServiceProvider.GetRequiredService<ILogger<Program>>().LogWarning(ex, "Could not check whether profiles already have allowed hours; it is tried again at the next start.");
        }
    }

    private static async Task QueueScrubSheetSplitAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        try
        {
            if (await scope.ServiceProvider.GetRequiredService<Vora.Application.Thumbnails.IVideoThumbnailManager>().HasSpritesToSplitAsync())
            {
                scope.ServiceProvider.GetRequiredService<Vora.Application.Tasks.ITaskQueueManager>().QueueSplitVideoThumbnailSheets();
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not check for scrub-bar sprites to split into sheets; they are checked again at the next start.");
        }
    }

    private static async Task QueueBooksToReadAgainAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        try
        {
            var tasks = scope.ServiceProvider.GetRequiredService<Vora.Application.Tasks.ITaskQueueManager>();
            var books = scope.ServiceProvider.GetRequiredService<Vora.Application.Books.Scanning.IBookScanRepository>();
            var rules = scope.ServiceProvider.GetRequiredService<Vora.Application.Books.Scanning.IReadingRulesHistory>();
            var readThisWaySince = await rules.InUseSinceAsync(Vora.Application.Books.Scanning.ReadingRules.Books);
            foreach (var libraryId in await books.GetLibrariesReadBeforeAsync(readThisWaySince)) tasks.QueueScanLibrary(libraryId);

            var details = scope.ServiceProvider.GetRequiredService<Vora.Application.Books.Details.IBookDetailsManager>();
            foreach (var libraryId in await books.GetLibrariesAsync()) if (await details.HasWorkAsync(libraryId)) tasks.QueueLookUpBookDetails(libraryId);
            tasks.QueueJoinBooks();
        }
        catch (Exception ex)
        {
            scope.ServiceProvider.GetRequiredService<ILogger<Program>>().LogWarning(ex, "Could not check for books to read again; they are checked at the next start.");
        }
    }

    private static async Task QueueComicsToReadAgainAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        try
        {
            var tasks = scope.ServiceProvider.GetRequiredService<Vora.Application.Tasks.ITaskQueueManager>();
            var comics = scope.ServiceProvider.GetRequiredService<Vora.Application.Comics.Scanning.IComicScanRepository>();
            var rules = scope.ServiceProvider.GetRequiredService<Vora.Application.Books.Scanning.IReadingRulesHistory>();
            var readThisWaySince = await rules.InUseSinceAsync(Vora.Application.Books.Scanning.ReadingRules.Comics);
            foreach (var libraryId in await comics.GetLibrariesReadBeforeAsync(readThisWaySince)) tasks.QueueScanLibrary(libraryId);
            foreach (var libraryId in await scope.ServiceProvider.GetRequiredService<Vora.Application.Comics.Details.IComicDetailsManager>().GetLibrariesWithWorkAsync()) tasks.QueueLookUpBookDetails(libraryId);
        }
        catch (Exception ex)
        {
            scope.ServiceProvider.GetRequiredService<ILogger<Program>>().LogWarning(ex, "Could not check for comics to read again; they are checked at the next start.");
        }
    }

    private static void EnterChildProcessJob(IServiceProvider services)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var logger = services.GetRequiredService<ILogger<Program>>();
        foreach (var leftover in ChildProcessJob.EndLeftoverTools(AppContext.BaseDirectory))
        {
            logger.LogWarning("Ended {Process}, left running by an earlier run of Vora.", leftover);
        }

        if (!ChildProcessJob.Enter())
        {
            logger.LogWarning("Could not put Vora in a Windows job object, so a transcode may keep running if Vora stops unexpectedly.");
        }
    }

    private static async Task UseReadableDeviceNamesAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        try
        {
            var renamed = await scope.ServiceProvider.GetRequiredService<Vora.Application.Devices.IDeviceRepository>().UseReadableNamesAsync();
            if (renamed > 0)
            {
                logger.LogInformation("Gave {Count} devices a name that says what they are instead of their model code.", renamed);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not rename devices saved under their model code; each one is renamed the next time it connects.");
        }
    }

    private static async Task RemoveEmbeddingsKeptFromAiAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        try
        {
            var removed = await scope.ServiceProvider.GetRequiredService<Vora.Application.Recommendations.IOpenAiRecommendationRepository>().RemoveEmbeddingsKeptFromAiAsync();
            if (removed > 0)
            {
                logger.LogInformation("Removed what the AI connection had returned for {Count} personal videos; they are no longer sent to it.", removed);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not remove the stored AI data of personal videos; it is tried again at the next start.");
        }
    }

    private static async Task RefreshVoraPosterAddressesAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        try
        {
            await scope.ServiceProvider.GetRequiredService<Vora.Application.Artwork.IVoraPosterAddressRefresher>().RefreshAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not move collections to the current version of their Vora poster; they keep the address they have.");
        }
    }

    private static async Task MoveLibrariesOffRetiredRatingsProvidersAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        try
        {
            await scope.ServiceProvider.GetRequiredService<Vora.Application.Metadata.IRetiredRatingsProviders>().MoveLibrariesOffAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not move libraries off the retired OMDb Rotten Tomatoes ratings provider; pick a new Third Party Rating in each library's settings.");
        }
    }

    private static async Task MoveOffRetiredAiModelsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        try
        {
            await scope.ServiceProvider.GetRequiredService<Vora.Application.Ai.IRetiredAiModelMover>().MoveAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not replace a retired OpenAI model in the saved AI settings; requests use its replacement anyway.");
        }
    }

    private static async Task RefreshSeasonRatingsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        try
        {
            await scope.ServiceProvider.GetRequiredService<Vora.Application.Metadata.ISeasonRatingsRefresher>().RefreshAllAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not set the seasons' ratings from their own scores; they are set at the next start or at their library's next ratings refresh.");
        }
    }

    private static async Task RestoreMeasuredLengthsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        try
        {
            var restored = await scope.ServiceProvider.GetRequiredService<Vora.Application.Media.IMediaRepository>().RestoreMeasuredLengthsAsync();
            if (restored > 0)
            {
                logger.LogInformation("Set {Count} titles back to the length measured from their files in place of the runtime their metadata gave.", restored);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not set titles back to the length measured from their files; this is tried again at the next start.");
        }
    }

    private static async Task ForgetOverlaysOfOtherTitlesAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        try
        {
            var forgotten = await scope.ServiceProvider.GetRequiredService<Vora.Application.Media.IMediaRepository>().ForgetOverlaysOfOtherTitlesAsync();
            if (forgotten > 0)
            {
                logger.LogInformation("Took the show's poster off {Count} seasons and episodes that an edit had given it to; the overlay check after startup queues the pass that draws their own.", forgotten);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not take other titles' posters off seasons and episodes; this is tried again at the next start.");
        }
    }

    private static async Task FillInMissingResolutionsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        try
        {
            var filledIn = await scope.ServiceProvider.GetRequiredService<Vora.Application.Media.IPartResolutionManager>().FillInMissingAsync();
            var filled = filledIn.Labelled.Count - filledIn.Corrected;
            if (filled > 0)
            {
                logger.LogInformation("Gave {Count} files without a resolution in their name the one measured from their video.", filled);
            }
            if (filledIn.Corrected > 0)
            {
                logger.LogInformation("Corrected the resolution of {Count} files whose name says something else than their video.", filledIn.Corrected);
            }
            if (filledIn.Unmeasured > 0)
            {
                logger.LogInformation("{Count} files have no resolution in their name and were analyzed before Vora measured the picture; their library's next scan reads them again.", filledIn.Unmeasured);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not fill in or correct the resolution of files; this is tried again at the next start.");
        }
    }

    private static async Task MergeEpisodeRangeTitlesAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        try
        {
            await scope.ServiceProvider.GetRequiredService<Vora.Application.Metadata.IEpisodeRangeTitles>().QueueMergeAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not queue the refresh that gives files holding more than one episode every episode title; this is tried again at the next start.");
        }
    }

    private static async Task RemoveUnwantedLinkedVideosAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        try
        {
            var removed = await scope.ServiceProvider.GetRequiredService<ILibraryRepository>().RemoveUnwantedLinkedVideosAsync();
            if (removed > 0)
            {
                logger.LogInformation("Removed {Count} linked videos that their library's Find extras or Only show trailers setting leaves out.", removed);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not remove the linked videos that their library's extras settings leave out; saving the library's settings removes them.");
        }
    }

    private static async Task EnsureServerSettingsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ISystemSettingsRepository>().GetSettingsForUpdateAsync();
    }

    private static async Task CheckStorageFoldersAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        try
        {
            var paths = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<StoragePathsOptions>>().Value;
            var settings = await scope.ServiceProvider.GetRequiredService<ISystemSettingsRepository>().GetSettingsAsync();
            var folders = StorageRoots.All(paths, settings.DvrStoragePath)
                .Append((nameof(StoragePathsOptions.Subtitles), Vora.Application.Subtitles.SubtitleStorePath.Resolve(paths)))
                .ToList();

            logger.LogInformation("Storage folders: {Folders}", string.Join(", ", folders.Select(f => $"{f.Item1}={f.Item2}")));

            var notifications = scope.ServiceProvider.GetRequiredService<Vora.Application.Notifications.IAdminNotificationManager>();
            foreach (var problem in StorageFolderCheck.FindUnwritable(folders))
            {
                logger.LogError(
                    "Vora can't write to {Folder} (StoragePaths__{Setting}): {Reason} Fix the folder's permissions, or set StoragePaths__{Setting} to a folder Vora can write to, then restart.",
                    problem.Folder, problem.Setting, problem.Reason, problem.Setting);

                await notifications.RaiseAsync(
                    Vora.Domain.Enums.AdminNotificationSeverity.Error,
                    "A storage folder can't be written to",
                    $"Vora can't write to \"{problem.Folder}\" (StoragePaths__{problem.Setting}). Features that save files there will fail. Fix the folder's permissions, or point the setting at a folder Vora can write to, then restart.",
                    $"{{\"storageFolder\":\"{problem.Setting}\"}}",
                    deduplicateByContext: true);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not check the storage folders.");
        }
    }

    private static async Task SeedPluginSettingsFromEnvironmentAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        try
        {
            var seeder = scope.ServiceProvider.GetRequiredService<IPluginSettingsEnvSeeder>();
            await seeder.SeedAsync();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to seed plugin settings from environment.");
        }
    }

    internal static async Task MigrateDatabaseAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

        try
        {
            var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
            var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
            var connectionString = VoraConnectionString.WithJitOff(configuration.GetConnectionString("DefaultConnection"));
            var reach = DatabaseReach.Unreachable;
            ExceptionDispatchInfo? refused = null;

            var reached = await DatabaseStartupWait.UntilReachableAsync(
                async ct =>
                {
                    try
                    {
                        reach = await VoraDatabase.ReachAsync(connectionString, ct);
                    }
                    catch (NpgsqlException ex)
                    {
                        refused = ExceptionDispatchInfo.Capture(ex);
                        return true;
                    }
                    return reach != DatabaseReach.Unreachable;
                },
                DatabaseStartupWait.Limit,
                DatabaseStartupWait.Interval,
                () => logger.LogWarning("The database server is not accepting connections yet. Waiting up to {Seconds} seconds for it before migrating.", (int)DatabaseStartupWait.Limit.TotalSeconds));

            refused?.Throw();
            if (!reached)
            {
                var server = new NpgsqlConnectionStringBuilder(connectionString);
                throw new InvalidOperationException(
                    $"The database server at {server.Host}:{server.Port} did not accept connections within {(int)DatabaseStartupWait.Limit.TotalSeconds} seconds.");
            }

            if (reach == DatabaseReach.Missing)
            {
                logger.LogInformation("The database {Database} does not exist yet, so Vora is creating it.", VoraDatabase.NameIn(connectionString));
                await VoraDatabase.CreateAsync(db);
            }

            await VoraDatabase.EnsureMigrationHistoryAsync(db);

            var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();

            if (pending.Count == 0)
            {
                logger.LogInformation("Database schema is up to date.");
                return;
            }

            logger.LogInformation("Applying {Count} pending database migration(s): {Migrations}", pending.Count, string.Join(", ", pending));
            await db.Database.MigrateAsync();
            logger.LogInformation("Database migrations applied successfully.");
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "Database migration failed. Aborting startup.");
            throw;
        }
    }

    // Folder watching is started by StartupWatcherService, the hosted service, and
    // used to ALSO be started here. StartWatching reconciles the library against
    // disk, so booting ran that sweep twice and could queue two library scans for
    // the same library — which is what put two "Scan Library" tasks in the queue
    // on every restart.

    private static async Task RemoveOnlineEndMarkersFromEpisodeRangesAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        try
        {
            var cleared = await scope.ServiceProvider.GetRequiredService<Vora.Application.Media.IMediaRepository>().RemoveOnlineEndMarkersFromEpisodeRangesAsync();
            if (cleared > 0)
            {
                logger.LogInformation("Removed online credits and preview markers from {Count} files holding more than one episode, which were timed for their first episode alone; their markers are detected again at the next analysis.", cleared);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not remove the online credits markers timed for the first episode of files holding more than one episode; this is tried again at the next start.");
        }
    }

    private static async Task PreloadIptvEpgCacheAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var epgService = scope.ServiceProvider.GetRequiredService<IIptvEpgService>();
        await epgService.LoadCacheIntoMemoryAsync();
    }
}
