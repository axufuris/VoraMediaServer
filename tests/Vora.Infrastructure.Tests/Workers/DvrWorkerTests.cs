using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Iptv;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Enums;
using Vora.Infrastructure.Workers;

namespace Vora.Infrastructure.Tests.Workers;

public class DvrWorkerTests
{
    private static readonly DateTime Now = new(2026, 12, 19, 19, 5, 0, DateTimeKind.Utc);

    private readonly IIptvRepository _repo = Substitute.For<IIptvRepository>();
    private readonly IDvrRecordingService _recordings = Substitute.For<IDvrRecordingService>();
    private readonly DvrWorker _worker;

    public DvrWorkerTests()
    {
        _repo.GetActiveSessionsToStopAsync(Arg.Any<DateTime>()).Returns([]);
        _repo.GetRecordingSessionIdsStillAiringAsync(Arg.Any<DateTime>()).Returns([]);
        var services = new ServiceCollection()
            .AddSingleton(_repo)
            .AddSingleton(_recordings)
            .BuildServiceProvider();
        _worker = new DvrWorker(services.GetRequiredService<IServiceScopeFactory>(), NullLogger<DvrWorker>.Instance);
    }

    private void Pending(IptvRecordingSession session) =>
        _repo.GetPendingSessionsToStartAsync(Arg.Any<DateTime>()).Returns([session]);

    private static IptvRecordingSession Session(TimeSpan startsIn, TimeSpan endsIn) => new()
    {
        Title = "Traitor",
        Status = IptvRecordingSessionStatus.Pending,
        StartTime = Now + startsIn,
        EndTime = Now + endsIn,
    };

    [Fact]
    public async Task Starts_a_programme_that_began_hours_ago_and_is_still_on()
    {
        var session = Session(TimeSpan.FromHours(-2.5), TimeSpan.FromMinutes(13));
        Pending(session);

        await _worker.ProcessRecordingsAsync(Now, CancellationToken.None);

        await _recordings.Received(1).StartRecordingAsync(session.Id);
        await _repo.DidNotReceive().UpdateSessionStatusAsync(session.Id, IptvRecordingSessionStatus.Failed, Arg.Any<string?>(), Arg.Any<string?>());
    }

    [Fact]
    public async Task Starts_a_programme_due_now()
    {
        var session = Session(TimeSpan.FromSeconds(-20), TimeSpan.FromMinutes(30));
        Pending(session);

        await _worker.ProcessRecordingsAsync(Now, CancellationToken.None);

        await _recordings.Received(1).StartRecordingAsync(session.Id);
    }

    [Fact]
    public async Task Fails_a_session_whose_window_ended_before_it_started()
    {
        var session = Session(TimeSpan.FromMinutes(-60), TimeSpan.FromMinutes(-1));
        Pending(session);

        await _worker.ProcessRecordingsAsync(Now, CancellationToken.None);

        await _recordings.DidNotReceive().StartRecordingAsync(Arg.Any<Guid>());
        await _repo.Received(1).UpdateSessionStatusAsync(session.Id, IptvRecordingSessionStatus.Failed, Arg.Any<string?>(), Arg.Any<string?>());
    }

    [Fact]
    public async Task A_recording_that_cannot_be_stopped_does_not_hold_up_the_rest()
    {
        var stuck = Session(TimeSpan.FromHours(-2), TimeSpan.FromMinutes(-5));
        var finished = Session(TimeSpan.FromHours(-1), TimeSpan.FromMinutes(-1));
        var due = Session(TimeSpan.Zero, TimeSpan.FromMinutes(30));
        _repo.GetActiveSessionsToStopAsync(Arg.Any<DateTime>()).Returns([stuck, finished]);
        _recordings.StopRecordingAsync(stuck.Id).Returns(Task.FromException(new IOException("disk")));
        Pending(due);

        await _worker.ProcessRecordingsAsync(Now, CancellationToken.None);

        await _recordings.Received(1).StopRecordingAsync(finished.Id);
        await _recordings.Received(1).StartRecordingAsync(due.Id);
    }

    [Fact]
    public async Task A_recording_still_on_goes_on_before_a_new_one_takes_its_tuner()
    {
        var failing = Guid.NewGuid();
        var airing = Guid.NewGuid();
        var due = Session(TimeSpan.Zero, TimeSpan.FromMinutes(30));
        _repo.GetRecordingSessionIdsStillAiringAsync(Now).Returns([failing, airing]);
        _recordings.ResumeRecordingAsync(failing).Returns(Task.FromException(new IOException("disk")));
        Pending(due);

        await _worker.ProcessRecordingsAsync(Now, CancellationToken.None);

        Received.InOrder(() =>
        {
            _recordings.ResumeRecordingAsync(airing);
            _recordings.StartRecordingAsync(due.Id);
        });
    }
}
