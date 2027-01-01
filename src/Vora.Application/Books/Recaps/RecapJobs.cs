using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Vora.Application.Books.Recaps;

public enum RecapState
{
    None = 0,
    Making = 1,
    Ready = 2,
    Failed = 3
}

public sealed record RecapJob(RecapState State, double ReadTo, double Done = 0, FinishedRecap? Recap = null, string? Problem = null)
{
    public static readonly RecapJob None = new(RecapState.None, 0);
}

public interface IRecapJobs
{
    RecapJob Find(Guid profileId, Guid bookId);
    void Start(Guid profileId, Guid bookId, string? locator, double readTo);
    void Forget(Guid profileId);
}

public sealed class RecapJobs(IServiceScopeFactory scopes, IHostApplicationLifetime lifetime, ILogger<RecapJobs> logger) : IRecapJobs
{
    public const int MostKept = 200;
    public const string NoReply = "The AI can't be reached right now. Try again later.";
    public const string LimitReached = "This server has used up its AI allowance for this month.";

    private readonly Lock _gate = new();
    private readonly LinkedList<Entry> _entries = [];

    public RecapJob Find(Guid profileId, Guid bookId)
    {
        lock (_gate) return _entries.FirstOrDefault(entry => entry.IsFor(profileId, bookId))?.Job ?? RecapJob.None;
    }

    public void Start(Guid profileId, Guid bookId, string? locator, double readTo)
    {
        Entry entry;
        lock (_gate)
        {
            if (_entries.Any(other => other.IsFor(profileId, bookId) && other.Job.State == RecapState.Making)) return;
            foreach (var other in _entries.Where(other => other.ProfileId == profileId && (other.BookId == bookId || other.Job.State == RecapState.Making)).ToList()) Remove(other);
            entry = new Entry(profileId, bookId, CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping)) { Job = new RecapJob(RecapState.Making, readTo) };
            _entries.AddFirst(entry);
            while (_entries.Count > MostKept && _entries.Last is { } oldest) Remove(oldest.Value);
        }
        _ = Task.Run(() => RunAsync(entry, locator));
    }

    public void Forget(Guid profileId)
    {
        lock (_gate)
        {
            foreach (var entry in _entries.Where(entry => entry.ProfileId == profileId).ToList()) Remove(entry);
        }
    }

    private void Remove(Entry entry)
    {
        _entries.Remove(entry);
        entry.Stop.Cancel();
    }

    private async Task RunAsync(Entry entry, string? locator)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var writer = scope.ServiceProvider.GetRequiredService<IRecapWriter>();
            var recap = await writer.WriteAsync(entry.ProfileId, entry.BookId, locator, new Meter(done => Change(entry, job => job with { Done = Math.Max(job.Done, done) })), entry.Stop.Token);
            Change(entry, job => job with { State = RecapState.Ready, Done = 1, Recap = recap });
        }
        catch (OperationCanceledException) when (entry.Stop.IsCancellationRequested)
        {
        }
        catch (RecapException ex)
        {
            Fail(entry, ex.Message);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "A recap of book {BookId} could not be written.", entry.BookId);
            Fail(entry, ex.GetType() == typeof(InvalidOperationException) && ex.Message.Contains("limit", StringComparison.OrdinalIgnoreCase) ? LimitReached : NoReply);
        }
    }

    private void Fail(Entry entry, string problem) => Change(entry, job => job with { State = RecapState.Failed, Problem = problem });

    private void Change(Entry entry, Func<RecapJob, RecapJob> change)
    {
        lock (_gate) entry.Job = change(entry.Job);
    }

    private sealed class Entry(Guid profileId, Guid bookId, CancellationTokenSource stop)
    {
        public Guid ProfileId { get; } = profileId;
        public Guid BookId { get; } = bookId;
        public CancellationTokenSource Stop { get; } = stop;
        public RecapJob Job { get; set; } = RecapJob.None;

        public bool IsFor(Guid profile, Guid book) => ProfileId == profile && BookId == book;
    }

    private sealed class Meter(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
