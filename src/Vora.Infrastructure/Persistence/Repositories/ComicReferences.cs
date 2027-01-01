using Microsoft.EntityFrameworkCore;
using Vora.Application.Books;
using Vora.Application.Comics.Details;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

internal sealed class ComicReferences(VoraDbContext context)
{
    private const int LongestKey = 300;
    private const int LongestPeople = 1000;
    private const MediaCastRole ComicRoles = MediaCastRole.Writer | MediaCastRole.Penciller | MediaCastRole.Inker | MediaCastRole.Colorist
        | MediaCastRole.Letterer | MediaCastRole.CoverArtist | MediaCastRole.Editor | MediaCastRole.Translator;

    public async Task SetPeopleAsync(ComicIssue issue, IEnumerable<(string Name, MediaCastRole Role)> credits, CancellationToken cancellationToken)
    {
        var wanted = new Dictionary<Guid, MediaCastMember>();
        var writers = new List<string>();
        foreach (var (name, role) in credits)
        {
            if (role.HasFlag(MediaCastRole.Writer) && !writers.Contains(name)) writers.Add(name);
            var person = await EnsurePersonAsync(name, cancellationToken);
            if (wanted.TryGetValue(person.Id, out var known)) known.Roles |= role;
            else wanted[person.Id] = new MediaCastMember { ActorId = person.Id, MediaItemId = issue.Id, Roles = role, Order = wanted.Count };
        }

        foreach (var member in issue.Cast.ToList())
        {
            if (wanted.Remove(member.ActorId, out var match))
            {
                member.Roles = (member.Roles & ~ComicRoles) | match.Roles;
                member.Order = match.Order;
            }
            else if ((member.Roles & ~ComicRoles) == 0) issue.Cast.Remove(member);
            else member.Roles &= ~ComicRoles;
        }
        foreach (var member in wanted.Values) issue.Cast.Add(member);
        issue.Writers = writers.Count == 0 ? null : BookReferences.Limit(string.Join(", ", writers), LongestPeople);
    }

    public async Task SetTopicsAsync(ComicIssue issue, IEnumerable<(ComicTopicKind Kind, string Name, decimal? Position)> topics, CancellationToken cancellationToken)
    {
        var wanted = new Dictionary<Guid, decimal?>();
        foreach (var (kind, name, position) in topics) wanted.TryAdd((await EnsureTopicAsync(kind, name, cancellationToken)).Id, position);

        foreach (var topic in issue.Topics.ToList())
        {
            if (wanted.Remove(topic.ComicTopicId, out var position)) topic.Position = position;
            else issue.Topics.Remove(topic);
        }
        foreach (var (topicId, position) in wanted) issue.Topics.Add(new ComicIssueTopic { ComicIssueId = issue.Id, ComicTopicId = topicId, Position = position });
    }

    public async Task ClearAsync(ComicIssue issue, IEnumerable<string> details, CancellationToken cancellationToken)
    {
        foreach (var detail in details)
        {
            switch (detail)
            {
                case ComicDetail.StoryTitle: issue.StoryTitle = null; break;
                case ComicDetail.Overview: issue.Overview = null; break;
                case ComicDetail.Publisher: issue.Publisher = null; break;
                case ComicDetail.ReleaseDate: issue.ReleaseDate = null; break;
                case ComicDetail.AgeRating: issue.ContentRating = null; break;
                case ComicDetail.People: await SetPeopleAsync(issue, [], cancellationToken); break;
                case ComicDetail.Topics: await SetTopicsAsync(issue, [], cancellationToken); break;
            }
        }
    }

    private async Task<Actor> EnsurePersonAsync(string name, CancellationToken cancellationToken)
    {
        var lowered = name.ToLowerInvariant();
        var matches = await context.Actors
            .Where(a => a.Name.ToLower() == lowered)
            .Select(a => new { Person = a, MakesComics = a.Roles.Any(r => r.MediaItem is ComicIssue) })
            .ToListAsync(cancellationToken);
        var match = matches.Count == 1 ? matches[0] : matches.FirstOrDefault(m => m.MakesComics);
        if (match != null) return match.Person;

        var person = new Actor { Name = name, IsCustom = true };
        context.Actors.Add(person);
        await context.SaveChangesAsync(cancellationToken);
        return person;
    }

    private async Task<ComicTopic> EnsureTopicAsync(ComicTopicKind kind, string name, CancellationToken cancellationToken)
    {
        var key = BookNames.Key(name) is { Length: > 0 } letters ? letters : BookReferences.Limit(name.ToLowerInvariant(), LongestKey);
        if (await context.ComicTopics.FirstOrDefaultAsync(t => t.Kind == kind && t.MatchKey == key, cancellationToken) is { } known) return known;

        var topic = new ComicTopic { Kind = kind, Name = BookReferences.Limit(name, LongestKey), MatchKey = key };
        context.ComicTopics.Add(topic);
        await context.SaveChangesAsync(cancellationToken);
        return topic;
    }
}
