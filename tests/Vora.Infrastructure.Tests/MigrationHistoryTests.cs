using Microsoft.EntityFrameworkCore;
using Vora.Infrastructure.Persistence;

namespace Vora.Infrastructure.Tests;

public class MigrationHistoryTests
{
    public const string Initial = "20260927181700_Initial";
    public const string ChangesSinceInitial = "20261229114303_ChangesSinceInitial";
    public const string AddAudiobooks = "20270101000645_AddAudiobooks";
    public const string AddEbooks = "20270101013953_AddEbooks";
    public const string AddRequestDetails = "20270101024238_AddRequestDetails";
    public const string AddComics = "20270101035450_AddComics";
    public const string AddBooksToWatchlist = "20270101042806_AddBooksToWatchlist";
    public const string AddCatalogDetails = "20270101051123_AddCatalogDetails";
    public const string AddComicPageEdits = "20270101062816_AddComicPageEdits";
    public const string AddFavorites = "20270101072208_AddFavorites";
    public const string AddReadAlong = "20270101084001_AddReadAlong";
    public const string AddReadingRows = "20270101094506_AddReadingRows";
    public const string AddReadingForYouRows = "20270101095028_AddReadingForYouRows";
    public const string AddReadingVoices = "20270101101534_AddReadingVoices";
    public const string AddReaderApps = "20270101124701_AddReaderApps";
    public const string AddReadingSettings = "20270101142445_AddReadingSettings";
    public const string AddBookRecaps = "20270101154034_AddBookRecaps";
    public const string AddOtherReadingNames = "20270101164016_AddOtherReadingNames";
    public const string AddEReaderAddress = "20270101181045_AddEReaderAddress";
    public const string AddProtectedBookSetting = "20270101185618_AddProtectedBookSetting";
    public const string AddScheduleTimeZones = "20270101194747_AddScheduleTimeZones";
    public const string AddBookTranslation = "20270101202649_AddBookTranslation";
    public const string AddOfflineDownloads = "20270101211441_AddOfflineDownloads";
    public const string AddVideoRotation = "20270101230318_AddVideoRotation";
    public const string AddOfflineCopies = "20270102023559_AddOfflineCopies";
    public const string JoinAuthorsAndSeries = "20270102033758_JoinAuthorsAndSeries";

    public const string TrackSeriesSource = "20270102063523_TrackSeriesSource";
    public const string ReadComicTextAhead = "20270102081628_ReadComicTextAhead";
    public const string AddVideoPeople = "20270102093632_AddVideoPeople";
    public const string ComicPictureLinks = "20270102100700_ComicPictureLinks";
    public const string AddReadAloudSpeed = "20270102183903_AddReadAloudSpeed";

    [Fact]
    public void The_history_is_initial_then_changes_since_then_plain_migrations()
    {
        using var db = new VoraDbContext(new DbContextOptionsBuilder<VoraDbContext>()
            .UseNpgsql("Host=unused", npgsql => npgsql.UseVector())
            .Options);

        db.Database.GetMigrations().Should().Equal(Initial, ChangesSinceInitial, AddAudiobooks, AddEbooks, AddRequestDetails, AddComics, AddBooksToWatchlist, AddCatalogDetails, AddComicPageEdits, AddFavorites, AddReadAlong, AddReadingRows, AddReadingForYouRows, AddReadingVoices, AddReaderApps, AddReadingSettings, AddBookRecaps, AddOtherReadingNames, AddEReaderAddress, AddProtectedBookSetting, AddScheduleTimeZones, AddBookTranslation, AddOfflineDownloads, AddVideoRotation, AddOfflineCopies, JoinAuthorsAndSeries, TrackSeriesSource, ReadComicTextAhead, AddVideoPeople, ComicPictureLinks, AddReadAloudSpeed);
    }
}
