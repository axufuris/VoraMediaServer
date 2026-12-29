using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace Vora.Api.Tests.Infra;

internal sealed class ChunkedContent : HttpContent
{
    private readonly byte[] _body;

    public ChunkedContent(string body, string? contentType)
    {
        _body = Encoding.UTF8.GetBytes(body);
        if (contentType != null) Headers.ContentType = new MediaTypeHeaderValue(contentType);
    }

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(_body).AsTask();

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }
}
