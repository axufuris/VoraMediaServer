using Microsoft.AspNetCore.Http.Features;
using Vora.Application.Workers;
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

        var listening = routes.MapGroup(WorkerProtocol.ListeningPath + "/{jobId:guid}").WithTags("Workers").AllowAnonymous().ExcludeFromDescription();

        listening.MapGet("/sound", (Guid jobId, HttpRequest request, IWorkerListening jobs) => Serve(jobs.SoundFor(jobId, JobToken(request))))
            .WithName("ServeWorkerSound")
            .Produces(StatusCodes.Status200OK, contentType: SourceContentType)
            .Produces(StatusCodes.Status404NotFound);

        listening.MapGet("/model", (Guid jobId, HttpRequest request, IWorkerListening jobs) => Serve(jobs.ModelFor(jobId, JobToken(request))))
            .WithName("ServeWorkerSpeechModel")
            .Produces(StatusCodes.Status200OK, contentType: SourceContentType)
            .Produces(StatusCodes.Status404NotFound);

        listening.MapPut("/words", ReceiveWordsAsync)
            .WithName("ReceiveWorkerWords")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status413PayloadTooLarge);

        return group;
    }

    private static async Task<IResult> ReceiveSegmentAsync(Guid jobId, string fileName, HttpContext context, IWorkerJobs jobs, CancellationToken cancellationToken)
    {
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodyLimit)
        {
            bodyLimit.MaxRequestBodySize = WorkerProtocol.MaxSegmentBytes;
        }

        return ResultOf(await jobs.ReceiveSegmentAsync(jobId, JobToken(context.Request), fileName, context.Request.Body, cancellationToken));
    }

    private static async Task<IResult> ReceiveWordsAsync(Guid jobId, HttpContext context, IWorkerListening jobs, CancellationToken cancellationToken)
    {
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodyLimit)
        {
            bodyLimit.MaxRequestBodySize = WorkerProtocol.MaxWordsBytes;
        }
        return ResultOf(await jobs.ReceiveWordsAsync(jobId, JobToken(context.Request), context.Request.Body, cancellationToken));
    }

    private static IResult ResultOf(SegmentReceipt receipt) =>
        receipt switch
        {
            SegmentReceipt.Stored => Results.NoContent(),
            SegmentReceipt.BadName => Results.BadRequest(),
            SegmentReceipt.TooLarge => Results.StatusCode(StatusCodes.Status413PayloadTooLarge),
            SegmentReceipt.Failed => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
            _ => Results.NotFound()
        };

    private static IResult ServeSource(Guid jobId, HttpRequest request, IWorkerJobs jobs) => Serve(jobs.SourceFor(jobId, JobToken(request)));

    private static IResult Serve(string? path) =>
        path is not null && File.Exists(path)
            ? LibraryFileResult.For(path, SourceContentType)
            : Results.NotFound();

    private static string? JobToken(HttpRequest request) => request.Headers[WorkerProtocol.JobTokenHeader].ToString() is { Length: > 0 } token ? token : null;
}
