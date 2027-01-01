using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Books.ReadAlong;

namespace Vora.Application.Tests.Books.ReadAlong;

public sealed class SpeechModelStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vora-models-").FullName;
    private readonly byte[] _content = Enumerable.Range(0, 300_000).Select(number => (byte)(number * 31 >> 3)).ToArray();
    private readonly SpeechModel _model;
    private readonly Site _site;
    private readonly SpeechModelStore _store;

    public SpeechModelStoreTests()
    {
        _model = new SpeechModel("test", "test.bin", _content.Length, Convert.ToHexStringLower(SHA256.HashData(_content)), "base");
        _site = new Site(_content);
        _store = new SpeechModelStore(_site, NullLogger<SpeechModelStore>.Instance);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string ModelPath => Path.Combine(_folder, "test.bin");

    private Task<string> Get() => _store.GetAsync(_model, _folder, cancellationToken: TestContext.Current.CancellationToken);

    [Fact]
    public async Task Downloads_once()
    {
        _store.IsReady(_model, _folder).Should().BeFalse();
        var paths = await Task.WhenAll(Get(), Get());

        paths.Should().OnlyContain(path => path == ModelPath);
        (await Get()).Should().Be(ModelPath);
        File.ReadAllBytes(ModelPath).Should().Equal(_content);
        File.Exists(ModelPath + ".part").Should().BeFalse();
        _store.IsReady(_model, _folder).Should().BeTrue();
        _site.Asked.Should().Equal((long?)null);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Goes_on_where_a_broken_download_stopped(bool canResume)
    {
        _site.StopsAfter = 100_000;
        await ((Func<Task>)Get).Should().ThrowAsync<SpeechModelException>();
        File.Exists(ModelPath).Should().BeFalse();

        _site.StopsAfter = null;
        _site.CanResume = canResume;
        await Get();

        File.ReadAllBytes(ModelPath).Should().Equal(_content);
        _site.Asked[1].Should().Be(100_000);
    }

    [Fact]
    public async Task Throws_a_damaged_download_away()
    {
        _site.Content = _content.Select(value => (byte)(value ^ 1)).ToArray();
        await ((Func<Task>)Get).Should().ThrowAsync<SpeechModelException>();

        Directory.GetFiles(_folder).Should().BeEmpty();
    }

    [Fact]
    public async Task Accepts_a_model_copied_by_hand_and_replaces_a_wrong_one()
    {
        File.WriteAllBytes(ModelPath, _content);
        await Get();
        _site.Asked.Should().BeEmpty();

        File.WriteAllBytes(ModelPath, new byte[_content.Length]);
        File.SetLastWriteTimeUtc(ModelPath, DateTime.UtcNow.AddMinutes(5));
        await Get();
        File.ReadAllBytes(ModelPath).Should().Equal(_content);
    }

    [Fact]
    public async Task Says_where_to_get_the_model_when_the_site_is_out_of_reach()
    {
        _site.Status = HttpStatusCode.Forbidden;
        (await ((Func<Task>)Get).Should().ThrowAsync<SpeechModelException>()).WithMessage($"*{_model.Address}*{_model.Sha256}*");
    }

    [Fact]
    public async Task A_site_that_never_answers_counts_as_out_of_reach()
    {
        _site.TimesOut = true;
        await ((Func<Task>)Get).Should().ThrowAsync<SpeechModelException>();
    }

    private sealed class Site(byte[] content) : HttpMessageHandler, IHttpClientFactory
    {
        public byte[] Content { get; set; } = content;
        public int? StopsAfter { get; set; }
        public bool CanResume { get; set; } = true;
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public bool TimesOut { get; set; }
        public List<long?> Asked { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (TimesOut) throw new TaskCanceledException("The request timed out.");
            var from = request.Headers.Range?.Ranges.Single().From;
            Asked.Add(from);
            if (Status != HttpStatusCode.OK) return Task.FromResult(new HttpResponseMessage(Status));
            var start = CanResume ? (int)(from ?? 0) : 0;
            var body = new ByteArrayContent(Content[start..(StopsAfter ?? Content.Length)]);
            var response = new HttpResponseMessage(start > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = body };
            if (start > 0) body.Headers.ContentRange = new ContentRangeHeaderValue(start, Content.Length - 1, Content.Length);
            return Task.FromResult(response);
        }
    }
}
