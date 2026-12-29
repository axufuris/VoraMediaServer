using Vora.Application.Integrations;

namespace Vora.Application.Tests.Integrations;

public class ApiKeyFormatTests
{
    [Fact]
    public void A_new_key_is_vora_and_64_hex_characters_and_looks_like_a_key()
    {
        var key = ApiKeyFormat.NewKey();

        key.Should().MatchRegex("^vora_[0-9a-f]{64}$");
        ApiKeyFormat.LooksLikeKey(key).Should().BeTrue();
        ApiKeyFormat.NewKey().Should().NotBe(key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("vora_123")]
    [InlineData("Bearer eyJhbGciOi")]
    [InlineData("VORA_0000000000000000000000000000000000000000000000000000000000000000")]
    public void Anything_else_does_not_look_like_a_key(string? presented) =>
        ApiKeyFormat.LooksLikeKey(presented).Should().BeFalse();

    [Fact]
    public void The_hash_ignores_surrounding_spaces_and_never_contains_the_key()
    {
        var key = ApiKeyFormat.NewKey();

        ApiKeyFormat.Hash(" " + key + "\n").Should().Be(ApiKeyFormat.Hash(key));
        ApiKeyFormat.Hash(key).Should().MatchRegex("^[0-9a-f]{64}$").And.NotContain(key[5..20]);
    }

    [Fact]
    public void The_prefix_shown_in_the_list_is_the_first_twelve_characters()
    {
        var key = ApiKeyFormat.NewKey();

        ApiKeyFormat.PrefixOf(key).Should().Be(key[..12]).And.StartWith("vora_");
    }
}
