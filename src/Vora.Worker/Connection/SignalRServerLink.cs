using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Vora.Transcoding.Workers;
using Vora.Worker.Jobs;

namespace Vora.Worker.Connection;

internal sealed class SignalRServerLink : IServerLink
{
    private readonly HubConnection _connection;
    private readonly TaskCompletionSource<Exception?> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public SignalRServerLink(Uri hubUrl, string joinToken, Action<HttpConnectionOptions>? configure = null)
    {
        _connection = new HubConnectionBuilder()
            .WithUrl(hubUrl, options =>
            {
                options.AccessTokenProvider = () => Task.FromResult<string?>(joinToken);
                configure?.Invoke(options);
            })
            .AddJsonProtocol(options => options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .Build();
        _connection.Closed += error =>
        {
            _closed.TrySetResult(error);
            return Task.CompletedTask;
        };
    }

    public Task<Exception?> Closed => _closed.Task;

    public void Receive(IJobHost jobs)
    {
        _connection.On<StartJob>(WorkerProtocol.StartJobMethod, job => jobs.Accept(job, this));
        _connection.On<PauseJob, bool>(WorkerProtocol.PauseJobMethod, message => jobs.SetPausedAsync(message.JobId, true));
        _connection.On<ResumeJob, bool>(WorkerProtocol.ResumeJobMethod, message => jobs.SetPausedAsync(message.JobId, false));
        _connection.On<StopJob>(WorkerProtocol.StopJobMethod, message => jobs.Stop(message.JobId));
    }

    public Task StartAsync(CancellationToken cancellationToken) => _connection.StartAsync(cancellationToken);

    public Task JobStartedAsync(JobStarted started, CancellationToken cancellationToken) =>
        _connection.InvokeAsync(WorkerProtocol.JobStartedMethod, started, cancellationToken);

    public Task JobProgressAsync(JobProgress progress, CancellationToken cancellationToken) =>
        _connection.SendAsync(WorkerProtocol.JobProgressMethod, progress, cancellationToken);

    public Task JobExitedAsync(JobExited exited, CancellationToken cancellationToken) =>
        _connection.InvokeAsync(WorkerProtocol.JobExitedMethod, exited, cancellationToken);

    public Task<WorkerRegistrationResult> RegisterAsync(WorkerRegistration registration, CancellationToken cancellationToken) =>
        _connection.InvokeAsync<WorkerRegistrationResult>(WorkerProtocol.RegisterMethod, registration, cancellationToken);

    public Task HeartbeatAsync(WorkerHeartbeat heartbeat, CancellationToken cancellationToken) =>
        _connection.InvokeAsync(WorkerProtocol.HeartbeatMethod, heartbeat, cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => _connection.StopAsync(cancellationToken);

    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}
