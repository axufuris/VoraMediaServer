using Microsoft.AspNetCore.Http.Features;
using Vora.Application.Workers;
using Vora.Plugins;
using Vora.Transcoding.Workers;

namespace Vora.Api.Endpoints;

public static class WorkerJobEndpoints
{
    private const string SourceContentType = "application/octet-stream";

    public static RouteGroupBuilder MapWorkerJobEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup(WorkerProtocol.JobsPath + "/{jobId:guid}").WithTags("Workers").AllowAnonymous().ExcludeFromDescription();

        group.MapPut("/segments/{fileName}", ReceiveSegmentAsync)
            .WithName("ReceiveWorkerSegment")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status503ServiceUnavailable);

        group.MapGet("/source", ServeSource)
            .WithName("ServeWorkerSource")
            .Produces(StatusCodes.Status200OK, contentType: SourceContentType)
            .Produces(StatusCodes.Status206PartialContent, contentType: SourceContentType)
            .Produces(StatusCodes.Status404NotFound);

        return group;
    }

    private static async Task<IResult> ReceiveSegmentAsync(Guid jobId, string fileName, HttpContext context, IWorkerJobs jobs, CancellationToken cancellationToken)
    {
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodyLimit)
        {
            bodyLimit.MaxRequestBodySize = WorkerProtocol.MaxSegmentBytes;
        }

        var receipt = await jobs.ReceiveSegmentAsync(jobId, JobToken(context.Request), fileName, context.Request.Body, cancellationToken);
        return receipt switch
        {
            SegmentReceipt.Stored => Results.NoContent(),
            SegmentReceipt.BadName => Results.BadRequest(),
            SegmentReceipt.TooLarge => Results.StatusCode(StatusCodes.Status413PayloadTooLarge),
            SegmentReceipt.Failed => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
            _ => Results.NotFound()
        };
    }

    private static IResult ServeSource(Guid jobId, HttpRequest request, IWorkerJobs jobs)
    {
        var path = jobs.SourceFor(jobId, JobToken(request));
        return path is not null && File.Exists(path)
            ? Results.File(SymbolicLinks.FinalPath(path), SourceContentType, enableRangeProcessing: true)
            : Results.NotFound();
    }

    private static string? JobToken(HttpRequest request) => request.Headers[WorkerProtocol.JobTokenHeader].ToString() is { Length: > 0 } token ? token : null;
}
