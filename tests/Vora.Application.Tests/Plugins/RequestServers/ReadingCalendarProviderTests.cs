using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Chaptarr;

namespace Vora.Application.Tests.Plugins.RequestServers;

public sealed class ReadingCalendarProviderTests
{
    [Fact]
    public async Task Each_server_is_read_a_book_on_two_is_shown_once_and_a_failing_one_is_logged()
    {
        var host = new RequestServerTestHost();
        host.CalendarServers.AddRange([
            new RequestServerCredentialsDto { Name = "One", BaseUrl = "http://one.test", ApiKey = "key-one" },
            new RequestServerCredentialsDto { Name = "Two", BaseUrl = "http://two.test/", ApiKey = "key-two" },
            new RequestServerCredentialsDto { Name = "Three", BaseUrl = "http://three.test", ApiKey = "key-three" },
            new RequestServerCredentialsDto { Name = "No key", BaseUrl = "http://four.test", ApiKey = "" }]);
        const string Book = """[{"id":1,"title":"The Paper Lighthouse","foreignBookId":"hc:77","mediaType":"audiobook","hasFiles":false,"releaseDate":"2026-03-05T00:00:00Z","author":{"authorName":"Ada Example"}}]""";
        host.Answer("http://one.test/api/v1/calendar", Book).Answer("http://two.test/api/v1/calendar", Book.Replace("\"hasFiles\":false", "\"hasFiles\":true"));
        var provider = new ChaptarrCalendarProvider(host, host, host.Logger<ChaptarrCalendarProvider>(), host.Logger<ChaptarrRequestProvider>());

        var events = await provider.GetEventsAsync(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 3, 31, 0, 0, 0, DateTimeKind.Utc), TestContext.Current.CancellationToken);

        events.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Id = "chaptarr_calendar_hc:77_audiobook", ExternalId = "hc:77", ExternalProviderId = "chaptarr_requester", Title = "The Paper Lighthouse", SubTitle = "Ada Example", MediaType = "Book", ReleaseType = "Audiobook", ReleaseDate = new DateTime(2026, 3, 5, 0, 0, 0, DateTimeKind.Utc), IsInLibrary = true });
        host.Sent.Should().HaveCount(3);
        host.Warnings.Should().ContainSingle().Which.Should().Contain("Three").And.NotContain("key-three");
    }
}
