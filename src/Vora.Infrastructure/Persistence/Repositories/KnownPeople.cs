using System.Linq.Expressions;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Vora.Application.Books;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Media;

namespace Vora.Infrastructure.Persistence.Repositories;

internal static partial class KnownPeople
{
    private const int LongestCredit = 1000;

    public static string KeyOf(string name) => name.ToLowerInvariant();

    public static string? Credited(IEnumerable<string> names, IReadOnlyDictionary<string, Actor> people) =>
        Credited(names.Select(name => people.TryGetValue(KeyOf(name), out var person) && KeyOf(person.Name) != KeyOf(name) ? person.Name : name));

    public static string? Credited(IEnumerable<string> names) =>
        string.Join(", ", names.DistinctBy(KeyOf)) is { Length: > 0 } credit ? BookReferences.Limit(credit, LongestCredit) : null;

    public static async Task<Dictionary<string, Actor>> EnsureAsync(VoraDbContext context, IEnumerable<string> names, Expression<Func<MediaCastMember, bool>> sameKind, CancellationToken cancellationToken)
    {
        var wanted = names.DistinctBy(KeyOf).ToDictionary(KeyOf, BookNames.PersonName);
        if (wanted.Count == 0) return [];

        var keys = wanted.SelectMany(name => Spellings(name.Key, name.Value)).Select(KeyOf).Distinct().ToList();
        var otherNames = (await context.PersonNames.Where(n => keys.Contains(n.MatchKey)).Select(n => new { n.MatchKey, n.Actor }).ToListAsync(cancellationToken))
            .ToDictionary(n => n.MatchKey, n => n.Actor);
        var people = new Dictionary<string, Actor>();
        foreach (var (key, name) in wanted)
        {
            if (Spellings(key, name).Select(KeyOf).FirstOrDefault(otherNames.ContainsKey) is { } spelling) people[key] = otherNames[spelling];
        }

        var patterns = wanted.Where(name => !people.ContainsKey(name.Key)).SelectMany(name => Spellings(name.Key, name.Value)).Select(LikePattern.Exactly).Distinct().ToList();
        var rows = await context.Actors
            .Where(a => patterns.Any(pattern => EF.Functions.ILike(a.Name, pattern)))
            .Select(a => new { Person = a, IsSameKind = a.Roles.AsQueryable().Any(sameKind) })
            .ToListAsync(cancellationToken);

        var bySpelling = rows.ToLookup(r => KeyOf(BookNames.PersonName(r.Person.Name)));
        var unknown = new List<(string Key, Actor Person)>();
        foreach (var same in wanted.Where(name => !people.ContainsKey(name.Key)).GroupBy(name => KeyOf(name.Value)).ToList())
        {
            var matches = bySpelling[same.Key].ToList();
            var match = (matches.Count == 1 ? matches[0] : matches.Where(m => m.IsSameKind).MinBy(m => m.Person.Id))?.Person;
            if (match != null)
            {
                foreach (var twin in matches.Where(m => m.Person != match && m.IsSameKind && IsOnlyAName(m.Person)).ToList()) await ReadingNames.MergeAsync(context, match, twin.Person, cancellationToken);
                if (IsOnlyAName(match) && IsLowercase(match.Name) && same.Select(name => name.Value).FirstOrDefault(name => !IsLowercase(name)) is { } proper) await ReadingNames.RenameAsync(context, match, proper, cancellationToken);
            }
            foreach (var (key, name) in same)
            {
                if (match != null) people[key] = match;
                else unknown.Add((key, unknown.Find(other => KeyOf(other.Person.Name) == KeyOf(name)).Person ?? new Actor { Name = name, IsCustom = true }));
            }
        }
        if (unknown.Count == 0) return people;

        context.Actors.AddRange(unknown.Select(added => added.Person).Distinct());
        await context.SaveChangesAsync(cancellationToken);
        foreach (var (key, person) in unknown) people[key] = person;
        return people;
    }

    private static IEnumerable<string> Spellings(string key, string name) => [key, name, SplitInitials().Replace(name, " ")];

    private static bool IsOnlyAName(Actor person) => person is { IsCustom: true, TmdbId: 0, TvdbId: 0 };

    private static bool IsLowercase(string name) => name == name.ToLowerInvariant() && name != name.ToUpperInvariant();

    [GeneratedRegex(@"(?<=(?:^|[\s.])\p{L}\.)(?=\p{L}\.)")]
    private static partial Regex SplitInitials();
}
