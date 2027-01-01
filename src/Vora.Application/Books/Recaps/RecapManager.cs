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
    Task<bool> SetOnAsync(Guid profileId, bool isOn, CancellationToken cancellationToken = default);
}

public sealed class RecapManager(IBookRepository books, IReadingManager reading, IUserRepository users, ISystemSettingsRepository settings, IRecapJobs jobs) : IRecapManager
{
    public const double HasReadOnFrom = 0.005;

    public async Task<BookRecapVM?> GetAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        await FindAsync(profileId, bookId, access, cancellationToken) is { } found ? Describe(found, jobs.Find(profileId, bookId)) : null;

    public async Task<BookRecapVM?> StartAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (await FindAsync(profileId, bookId, access, cancellationToken) is not { } found) return null;
        if (!found.IsAvailable || !found.IsOn) return Describe(found, RecapJob.None);

        if (found.Locator is null && !found.IsFinished) return Describe(found, new RecapJob(RecapState.Failed, found.Progress, Problem: RecapWriter.TooEarly));
        jobs.Start(profileId, bookId, found.IsFinished ? null : found.Locator, found.Progress);
        return Describe(found, jobs.Find(profileId, bookId));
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

    private static BookRecapVM Describe(Found found, RecapJob job)
    {
        var shown = found.IsAvailable && found.IsOn ? job : RecapJob.None;
        return new BookRecapVM
        {
            IsAvailable = found.IsAvailable,
            IsOn = found.IsOn,
            IsSentToOpenAi = found.IsOpenAi,
            State = shown.State,
            Done = Math.Round(shown.Done, 3),
            ReadTo = shown.ReadTo,
            HasReadOn = shown.State == RecapState.Ready && found.Progress > shown.ReadTo + HasReadOnFrom,
            Problem = shown.Problem,
            Recap = [.. shown.Recap?.Paragraphs ?? []],
            People = (shown.Recap?.People ?? []).Select(person => new RecapPersonVM { Name = person.Name, About = person.About }).ToList()
        };
    }

    private sealed record Found(bool IsAvailable, bool IsOn, bool IsOpenAi, string? Locator, double Progress, bool IsFinished);
}
