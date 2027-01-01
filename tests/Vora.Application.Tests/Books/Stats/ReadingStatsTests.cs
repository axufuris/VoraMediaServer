using NSubstitute;
using Vora.Application.Books.Stats;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Domain.Entities.Settings;

namespace Vora.Application.Tests.Books.Stats;

public class ReadingStatsTests
{
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");

    private static FinishedRead Read(string title, DateTime finishedAt, ReadingKind kind = ReadingKind.EBook) =>
        new() { Id = Guid.NewGuid(), MediaItemId = Guid.NewGuid(), Kind = kind, Title = title, Progress = 1, FinishedAt = finishedAt };

    private static DateTime Utc(int year, int month, int day, int hour = 12) => new(year, month, day, hour, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_year_counts_each_kind_with_its_pages_and_hours()
    {
        var stats = ReadingStats.Build(
        [
            Read("One", Utc(2026, 1, 5)) with { PageCount = 200, LengthSeconds = 9 },
            Read("Two", Utc(2026, 3, 5)),
            Read("Heard", Utc(2026, 3, 9), ReadingKind.Audiobook) with { LengthSeconds = 7200, PageCount = 500 },
            Read("Issue", Utc(2026, 3, 10), ReadingKind.Comic) with { PageCount = 24 },
            Read("Older", Utc(2024, 3, 10))
        ], 2026, TimeZoneInfo.Utc);

        stats.Should().BeEquivalentTo(new { Year = 2026, Books = 2, Audiobooks = 1, Comics = 1, Pages = 224, AudiobookSeconds = 7200d, TotalTitles = 4 });
        stats.Years.Should().Equal(2026, 2024);
        stats.Periods.Should().HaveCount(12);
        stats.Periods[2].Should().BeEquivalentTo(new ReadingPeriodVM { Year = 2026, Month = 3, Books = 1, Audiobooks = 1, Comics = 1 });
        stats.Titles.Select(title => title.Title).Should().Equal("Issue", "Heard", "Two", "One");
    }

    [Fact]
    public void All_time_goes_year_by_year_without_gaps()
    {
        var stats = ReadingStats.Build([Read("Old", Utc(2023, 5, 1)), Read("New", Utc(2026, 5, 1))], null, TimeZoneInfo.Utc);

        stats.Periods.Select(period => (period.Year, period.Month, period.Books)).Should().Equal((2023, null, 1), (2024, null, 0), (2025, null, 0), (2026, null, 1));
    }

    [Fact]
    public void Nothing_read_gives_an_empty_answer()
    {
        var stats = ReadingStats.Build([], null, TimeZoneInfo.Utc);

        stats.Periods.Should().BeEmpty();
        stats.Years.Should().BeEmpty();
        stats.TotalTitles.Should().Be(0);
    }

    [Fact]
    public void A_book_finished_on_New_Years_Eve_belongs_to_the_readers_own_year()
    {
        var lateEvening = Read("Late", Utc(2027, 1, 1, 4));

        ReadingStats.Build([lateEvening], 2026, Chicago).Periods[11].Books.Should().Be(1);
        ReadingStats.Build([lateEvening], 2026, TimeZoneInfo.Utc).Books.Should().Be(0);
    }

    [Fact]
    public void A_book_read_and_heard_together_counts_once_and_a_later_reread_counts_again()
    {
        var work = Guid.NewGuid();
        var read = Read("Both", Utc(2026, 2, 1, 10)) with { WorkId = work, Progress = 0.4 };
        var heard = Read("Both", Utc(2026, 2, 1, 11), ReadingKind.Audiobook) with { WorkId = work };
        var again = Read("Both", Utc(2026, 9, 1)) with { WorkId = work };

        var stats = ReadingStats.Build([read, heard, again], 2026, TimeZoneInfo.Utc);

        stats.Should().BeEquivalentTo(new { Books = 1, Audiobooks = 1, TotalTitles = 2 });
        stats.Titles.Select(title => title.Id).Should().Equal(again.Id, heard.Id);
    }

    [Fact]
    public void Rankings_name_the_five_most_read_and_leave_comics_out_of_authors()
    {
        var reads = Enumerable.Range(1, 6).SelectMany(author => Enumerable.Range(0, author).Select(_ => Read("Book", Utc(2026, 1, 1)) with { Authors = $"Author {author}", Genres = ["Fantasy", "fantasy"] }))
            .Append(Read("Pair", Utc(2026, 1, 1)) with { Authors = "Author 6, Somebody Else" })
            .Append(Read("Issue", Utc(2026, 1, 1), ReadingKind.Comic) with { ComicSeries = "Night Harbour", Authors = "Comic Writer" });

        var stats = ReadingStats.Build(reads, 2026, TimeZoneInfo.Utc);

        stats.Authors.Select(author => (author.Name, author.Titles)).Should().Equal(("Author 6", 7), ("Author 5", 5), ("Author 4", 4), ("Author 3", 3), ("Author 2", 2));
        stats.Genres.Should().ContainSingle().Which.Titles.Should().Be(21);
        stats.ComicSeries.Should().ContainSingle().Which.Name.Should().Be("Night Harbour");
    }

    [Theory]
    [InlineData("America/Chicago", 2026)]
    [InlineData("Not/AZone", 2027)]
    [InlineData("../../etc/passwd", 2027)]
    [InlineData("", 2027)]
    [InlineData(null, 2027)]
    public async Task The_viewers_time_zone_is_used_when_it_is_one(string? timeZone, int expectedYear)
    {
        var profile = Guid.NewGuid();
        var repository = Substitute.For<IReadingStatsRepository>();
        repository.GetFinishedAsync(profile, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns([Read("Late", Utc(2027, 1, 1, 4))]);
        repository.CountFinishedWithoutDateAsync(profile, Arg.Any<MediaAccessFilter>(), Arg.Any<CancellationToken>()).Returns(3);
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(new ServerSetting { ScheduleTimeZone = "Etc/UTC" });

        var stats = await new ReadingStatsManager(repository, settings).GetAsync(profile, null, timeZone, MediaAccessFilter.Everything, TestContext.Current.CancellationToken);

        stats.Years.Should().Equal(expectedYear);
        stats.WithoutDate.Should().Be(3);
    }
}
