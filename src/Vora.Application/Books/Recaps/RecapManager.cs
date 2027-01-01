using Vora.Application.Ai;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Books.Recaps;

public interface IRecapManager
{
    Task<BookRecapVM?> GetAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<BookRecapVM?> StartAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<BookCharactersVM?> GetCharactersAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<BookCharactersVM?> StartCharactersAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<bool> SetOnAsync(Guid profileId, bool isOn, CancellationToken cancellationToken = default);
}

public sealed class RecapManager(IBookRepository books, IReadingManager reading, IUserRepository users, ISystemSettingsRepository settings, IRecapJobs jobs) : IRecapManager
{
    public const double HasReadOnFrom = 0.005;

    public async Task<BookRecapVM?> GetAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        DescribeRecap(await LookAsync(profileId, bookId, RecapKind.Recap, access, cancellationToken));

    public async Task<BookRecapVM?> StartAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        DescribeRecap(await MakeAsync(profileId, bookId, RecapKind.Recap, access, cancellationToken));

    public async Task<BookCharactersVM?> GetCharactersAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        DescribeCharacters(await LookAsync(profileId, bookId, RecapKind.Characters, access, cancellationToken));

    public async Task<BookCharactersVM?> StartCharactersAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        DescribeCharacters(await MakeAsync(profileId, bookId, RecapKind.Characters, access, cancellationToken));

    private async Task<Seen?> LookAsync(Guid profileId, Guid bookId, RecapKind kind, MediaAccessFilter access, CancellationToken cancellationToken) =>
        await FindAsync(profileId, bookId, access, cancellationToken) is { } found ? See(found, jobs.Find(profileId, bookId, kind)) : null;

    private async Task<Seen?> MakeAsync(Guid profileId, Guid bookId, RecapKind kind, MediaAccessFilter access, CancellationToken cancellationToken)
    {
        if (await FindAsync(profileId, bookId, access, cancellationToken) is not { } found) return null;
        if (!found.IsAvailable || !found.IsOn) return See(found, RecapJob.None);

        if (found.Locator is null && !found.IsFinished) return See(found, new RecapJob(RecapState.Failed, found.Progress, Problem: RecapWriter.TooEarly));
        jobs.Start(profileId, bookId, kind, found.IsFinished ? null : found.Locator, found.Progress);
        return See(found, jobs.Find(profileId, bookId, kind));
    }

    public async Task<bool> SetOnAsync(Guid profileId, bool isOn, CancellationToken cancellationToken = default)
    {
        if (await users.GetProfileByIdAsync(profileId) is not { } profile) return false;
        profile.BookRecapsEnabled = isOn;
        await users.UpdateProfileAsync(profile);
        if (!isOn) jobs.Forget(profileId);
        return true;
    }

    private async Task<Found?> FindAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken)
    {
        if (await books.GetFactsAsync(bookId, access, cancellationToken) is not { Format: BookFormat.EBook }) return null;
        var server = await settings.GetSettingsAsync();
        var connection = await AiConnection.LoadAsync(settings);
        var profile = await users.GetProfileByIdAsync(profileId);
        var state = await reading.GetStateAsync(profileId, bookId, access, cancellationToken);
        var finished = state is { IsFinished: true };
        return new Found(server.EnableBookRecaps && connection.CanChat, profile is { BookRecapsEnabled: true }, connection.IsOpenAi, state?.Locator, finished ? 1 : state?.Progress ?? 0, finished);
    }

    private static Seen See(Found found, RecapJob job) => new(found, found.IsAvailable && found.IsOn ? job : RecapJob.None);

    private static BookRecapVM? DescribeRecap(Seen? seen) => seen is null ? null : Describe(seen, new BookRecapVM
    {
        Recap = [.. seen.Job.Recap?.Paragraphs ?? []],
        People = (seen.Job.Recap?.People ?? []).Select(person => new RecapPersonVM { Name = person.Name, About = person.About }).ToList()
    });

    private static BookCharactersVM? DescribeCharacters(Seen? seen) => seen is null ? null : Describe(seen, new BookCharactersVM
    {
        Characters = (seen.Job.Characters ?? []).Select(one => new BookCharacterVM { Name = one.Name, AlsoCalled = [.. one.AlsoCalled], About = one.About, FirstSeen = one.FirstSeen }).ToList()
    });

    private static T Describe<T>(Seen seen, T written) where T : WrittenFromBookVM
    {
        var (found, job) = seen;
        written.IsAvailable = found.IsAvailable;
        written.IsOn = found.IsOn;
        written.IsSentToOpenAi = found.IsOpenAi;
        written.State = job.State;
        written.Done = Math.Round(job.Done, 3);
        written.ReadTo = job.ReadTo;
        written.HasReadOn = job.State == RecapState.Ready && found.Progress > job.ReadTo + HasReadOnFrom;
        written.Problem = job.Problem;
        return written;
    }

    private sealed record Seen(Found Found, RecapJob Job);

    private sealed record Found(bool IsAvailable, bool IsOn, bool IsOpenAi, string? Locator, double Progress, bool IsFinished);
}
