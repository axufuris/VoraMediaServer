using System.Diagnostics;
using System.Net;
using Vora.Api.Extensions;

namespace Vora.Api.Tests;

public class HostRequestPacerTests
{
    private static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(200);

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly object _lock = new();
        private int _inFlight;

        public List<(string Host, TimeSpan At)> Sent { get; } = new();
        public int MostInFlight { get; private set; }
        public Stopwatch Clock { get; } = Stopwatch.StartNew();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (_lock)
            {
                _inFlight++;
                MostInFlight = Math.Max(MostInFlight, _inFlight);
                Sent.Add((request.RequestUri?.Host ?? string.Empty, Clock.Elapsed));
            }
            await Task.Delay(20, cancellationToken);
            lock (_lock) _inFlight--;
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private static HttpClient Client(HostRequestPacer pacer, RecordingHandler inner) =>
        new(new HostPacingHandler(pacer) { InnerHandler = inner });

    [Fact]
    public async Task Requests_to_one_host_from_several_clients_are_spaced_and_never_overlap()
    {
        var pacer = new HostRequestPacer(_ => Gap);
        var inner = new RecordingHandler();
        var first = Client(pacer, inner);
        var second = Client(pacer, inner);

        await Task.WhenAll(
            first.GetAsync("https://api.listenbrainz.org/1/a", TestContext.Current.CancellationToken),
            second.GetAsync("https://api.listenbrainz.org/1/b", TestContext.Current.CancellationToken),
            first.GetAsync("https://api.listenbrainz.org/1/c", TestContext.Current.CancellationToken));

        inner.MostInFlight.Should().Be(1);
        var times = inner.Sent.Select(s => s.At).OrderBy(t => t).ToList();
        for (var i = 1; i < times.Count; i++)
        {
            (times[i] - times[i - 1]).Should().BeGreaterThanOrEqualTo(Gap - TimeSpan.FromMilliseconds(15));
        }
    }

    [Fact]
    public async Task Different_hosts_do_not_wait_for_each_other()
    {
        var pacer = new HostRequestPacer(_ => TimeSpan.FromSeconds(5));
        var inner = new RecordingHandler();
        var client = Client(pacer, inner);

        var clock = Stopwatch.StartNew();
        await Task.WhenAll(
            client.GetAsync("https://musicbrainz.org/ws/2/artist", TestContext.Current.CancellationToken),
            client.GetAsync("https://api.listenbrainz.org/1/popularity/artist", TestContext.Current.CancellationToken),
            client.GetAsync("https://en.wikipedia.org/api/rest_v1/page/summary/Radiohead", TestContext.Current.CancellationToken));

        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2));
        inner.Sent.Select(s => s.Host).Should().BeEquivalentTo("musicbrainz.org", "api.listenbrainz.org", "en.wikipedia.org");
    }

    [Fact]
    public async Task A_waiting_request_can_be_cancelled()
    {
        var pacer = new HostRequestPacer(_ => TimeSpan.FromSeconds(30));
        var inner = new RecordingHandler();
        var client = Client(pacer, inner);
        await client.GetAsync("https://musicbrainz.org/ws/2/a", TestContext.Current.CancellationToken);

        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        var waiting = () => client.GetAsync("https://musicbrainz.org/ws/2/b", cancel.Token);

        await waiting.Should().ThrowAsync<OperationCanceledException>();
        inner.Sent.Should().ContainSingle();
    }

    [Theory]
    [InlineData("musicbrainz.org", 1100)]
    [InlineData("beta.musicbrainz.org", 1100)]
    [InlineData("api.listenbrainz.org", 1000)]
    [InlineData("www.wikidata.org", 1000)]
    public void MusicBrainz_gets_a_little_more_than_a_second_and_everyone_else_a_second(string host, int milliseconds)
    {
        HostRequestPacer.IntervalFor(host).Should().Be(TimeSpan.FromMilliseconds(milliseconds));
    }
}
