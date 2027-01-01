using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Media;

namespace Vora.Infrastructure.Persistence.Repositories;

internal static class KnownPeople
{
    private const int LongestCredit = 1000;

    public static string KeyOf(string name) => name.ToLowerInvariant();

    public static string? Credited(IEnumerable<string> names, IReadOnlyDictionary<string, Actor> people) =>
        Credited(names.Select(name => people.TryGetValue(KeyOf(name), out var person) && KeyOf(person.Name) != KeyOf(name) ? person.Name : name));

    public static string? Credited(IEnumerable<string> names) =>
        string.Join(", ", names.DistinctBy(KeyOf)) is { Length: > 0 } credit ? BookReferences.Limit(credit, LongestCredit) : null;

    public static async Task<Dictionary<string, Actor>> EnsureAsync(VoraDbContext context, IEnumerable<string> names, Expression<Func<MediaCastMember, bool>> sameKind, CancellationToken cancellationToken)
    {
        var wanted = names.DistinctBy(KeyOf).ToDictionary(KeyOf);
        if (wanted.Count == 0) return [];

        var keys = wanted.Keys.ToList();
        var people = (await context.PersonNames.Where(n => keys.Contains(n.MatchKey)).Select(n => new { n.MatchKey, n.Actor }).ToListAsync(cancellationToken))
            .ToDictionary(n => n.MatchKey, n => n.Actor);

        var patterns = wanted.Where(name => !people.ContainsKey(name.Key)).Select(name => LikePattern.Exactly(name.Value)).ToList();
        var rows = await context.Actors
            .Where(a => patterns.Any(pattern => EF.Functions.ILike(a.Name, pattern)))
            .Select(a => new { Person = a, IsSameKind = a.Roles.AsQueryable().Any(sameKind) })
            .ToListAsync(cancellationToken);

        foreach (var matches in rows.GroupBy(r => KeyOf(r.Person.Name)).Select(g => g.ToList()))
        {
            var match = matches.Count == 1 ? matches[0] : matches.FirstOrDefault(m => m.IsSameKind);
            if (match != null) people[KeyOf(match.Person.Name)] = match.Person;
        }

        var added = wanted.Where(name => !people.ContainsKey(name.Key)).Select(name => new Actor { Name = name.Value, IsCustom = true }).ToList();
        if (added.Count == 0) return people;

        context.Actors.AddRange(added);
        await context.SaveChangesAsync(cancellationToken);
        foreach (var person in added) people[KeyOf(person.Name)] = person;
        return people;
    }
}
