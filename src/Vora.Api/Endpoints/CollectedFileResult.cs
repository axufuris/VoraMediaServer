using Microsoft.Net.Http.Headers;
using Vora.Application.Downloads;
using Vora.Application.Downloads.Copies;

namespace Vora.Api.Endpoints;

public sealed class CollectedFileResult(IResult file, OfflineCopyPick copy) : IResult
{
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        var services = httpContext.RequestServices;
        using (services.GetRequiredService<OfflineCopyReaders>().Begin(copy.CopyId)) await file.ExecuteAsync(httpContext);

        if (httpContext.RequestAborted.IsCancellationRequested) return;
        await services.GetRequiredService<IOfflineCopyManager>().SentAsync(copy.CopyId, copy.RequestId, ReachesEnd(httpContext.Response), CancellationToken.None);
    }

    public static bool ReachesEnd(HttpResponse response) => response.StatusCode switch
    {
        StatusCodes.Status200OK => true,
        StatusCodes.Status206PartialContent => ContentRangeHeaderValue.TryParse(response.Headers.ContentRange.ToString(), out var range) && range.To == range.Length - 1,
        _ => false
    };
}
