using Vora.Application.Comics.Details;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Comics;

public class ComicCreditRolesTests
{
    [Theory]
    [InlineData("Writer", MediaCastRole.Writer)]
    [InlineData("penciler, inker", MediaCastRole.Penciller | MediaCastRole.Inker)]
    [InlineData("Artist, Cover", MediaCastRole.Penciller | MediaCastRole.CoverArtist)]
    [InlineData("Cover Artist", MediaCastRole.CoverArtist)]
    [InlineData("Color Flats", MediaCastRole.Colorist)]
    [InlineData("Production", MediaCastRole.None)]
    public void A_catalogs_role_words_become_roles(string roles, MediaCastRole expected) =>
        Assert.Equal(expected, ComicCreditRoles.From(roles.Split(", ")));

    [Theory]
    [InlineData("Everyone", "All Ages")]
    [InlineData("Teen Plus", "Teen 13+")]
    [InlineData("Mature", "Mature 17+")]
    [InlineData("Explicit", "Adult 18+")]
    [InlineData("Unknown", null)]
    public void A_catalogs_age_rating_becomes_one_of_ours(string rating, string? expected) => Assert.Equal(expected, ComicCreditRoles.AgeRating(rating));
}
