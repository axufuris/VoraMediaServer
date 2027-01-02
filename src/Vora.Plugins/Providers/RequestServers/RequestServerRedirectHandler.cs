using Microsoft.Extensions.Logging;

namespace Vora.Plugins.Providers.RequestServers;

public sealed class RequestServerRedirectHandler(ILogger<RequestServerRedirectHandler> logger, bool followsItsOwnHost) : DelegatingHandler
{
    public const string FollowingClientName = "ArrServers";
    private const int MostHops = 5;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        for (var hop = 0; ; hop++)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (RequestServerRedirect.Of(response) is not { } redirect) return response;
            if (hop == MostHops || !followsItsOwnHost || !redirect.StaysOnItsHost || redirect.IsSignIn || !KeepsItsMethod(request, response))
            {
                logger.LogWarning("The request server at {From} sent Vora on to {To}{SignIn}, and Vora didn't follow", redirect.From, redirect.To, redirect.IsSignIn ? " (a sign-in page)" : string.Empty);
                return response;
            }
            response.Dispose();
            request.RequestUri = redirect.Target;
        }
    }

    private static bool KeepsItsMethod(HttpRequestMessage request, HttpResponseMessage response) => request.Method == HttpMethod.Get || (int)response.StatusCode is 307 or 308;
}
