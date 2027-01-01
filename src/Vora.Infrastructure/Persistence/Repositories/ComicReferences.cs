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
        var named = credits.ToList();
        var people = await KnownPeople.EnsureAsync(context, named.Select(c => c.Name), r => r.MediaItem is ComicIssue, cancellationToken);
        foreach (var (name, role) in named)
        {
            if (role.HasFlag(MediaCastRole.Writer) && !writers.Contains(name)) writers.Add(name);
            var person = people[KnownPeople.KeyOf(name)];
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
        var named = topics.ToList();
        var known = await EnsureTopicsAsync(named.Select(t => (t.Kind, t.Name)), cancellationToken);
        foreach (var (kind, name, position) in named) wanted.TryAdd(known[(kind, KeyOf(name))].Id, position);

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

    private async Task<Dictionary<(ComicTopicKind Kind, string Key), ComicTopic>> EnsureTopicsAsync(IEnumerable<(ComicTopicKind Kind, string Name)> topics, CancellationToken cancellationToken)
    {
        var wanted = topics.DistinctBy(t => (t.Kind, KeyOf(t.Name))).ToDictionary(t => (t.Kind, KeyOf(t.Name)), t => t.Name);
        if (wanted.Count == 0) return [];

        var kinds = wanted.Keys.Select(k => k.Kind).Distinct().ToList();
        var keys = wanted.Keys.Select(k => k.Item2).Distinct().ToList();
        var found = (await context.ComicTopics.Where(t => kinds.Contains(t.Kind) && keys.Contains(t.MatchKey)).ToListAsync(cancellationToken)).ToDictionary(t => (t.Kind, t.MatchKey));
        var added = wanted
            .Where(t => !found.ContainsKey(t.Key))
            .Select(t => new ComicTopic { Kind = t.Key.Kind, Name = BookReferences.Limit(t.Value, LongestKey), MatchKey = t.Key.Item2 })
            .ToList();
        if (added.Count == 0) return found;

        context.ComicTopics.AddRange(added);
        await context.SaveChangesAsync(cancellationToken);
        foreach (var topic in added) found[(topic.Kind, topic.MatchKey)] = topic;
        return found;
    }

    private static string KeyOf(string name) =>
        BookNames.Key(name) is { Length: > 0 } letters ? letters : BookReferences.Limit(name.ToLowerInvariant(), LongestKey);
}
