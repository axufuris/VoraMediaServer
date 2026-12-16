using System.Net;
using Vora.Transcoding.Workers;

namespace Vora.Worker.Connection;

internal sealed class ServerVersionCapture(HttpMessageHandler inner, Action<string> found) : DelegatingHandler(inner)
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);
        if (ServerVersionOf(response) is { } version) found(version);
        return response;
    }

    public static string? ServerVersionOf(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.Conflict
        && response.Headers.TryGetValues(WorkerProtocol.ServerVersionHeader, out var values)
        && values.FirstOrDefault() is { } version
        && !string.IsNullOrWhiteSpace(version)
            ? version.Trim()
            : null;
}
