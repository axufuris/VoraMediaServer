using Vora.Application.Posters;
using Vora.Domain.Entities.Posters;

namespace Vora.Application.Tests.Posters;

public class OverlayLayoutsTests
{
    private static OverlayTemplate Template(string mediaType, string layout, Guid? libraryId = null) =>
        new() { TargetMediaType = mediaType, ConfigurationJson = layout, TargetLibraryId = libraryId };

    [Theory]
    [InlineData("""[{"type":"resolution"},{"type":"multi_audio","xPct":0.1}]""", true)]
    [InlineData("""[{"Type":"multi_audio"}]""", true)]
    [InlineData("""[{"type":"resolution","previewImage":"/Overlays/MultiAudio/multi_audio.png"}]""", false)]
    [InlineData("""[{"type":"multi_audio_2"}]""", false)]
    [InlineData("[]", false)]
    [InlineData("", false)]
    [InlineData("not json", false)]
    public void A_template_draws_an_element_only_when_one_of_its_layers_has_that_type(string layout, bool draws)
    {
        OverlayLayouts.Draws(Template("Season", layout), OverlayAudioLanguages.ElementType).Should().Be(draws);
    }

    [Theory]
    [InlineData("""[{"type":"resolution"}]""", true)]
    [InlineData("[]", false)]
    [InlineData(" ", false)]
    [InlineData("not json", false)]
    [InlineData("""{"type":"resolution"}""", false)]
    [InlineData("[null]", false)]
    [InlineData("[{}]", false)]
    [InlineData("""[{"type":""}]""", false)]
    [InlineData("""[{"type":"sparkles"}]""", false)]
    [InlineData("""[{},{"type":"stinger"}]""", true)]
    [InlineData("""[{"type":"composite_ratings"}]""", true)]
    public void Only_a_template_with_a_readable_layer_counts_as_a_template_for_its_type(string layout, bool counts)
    {
        var template = Template("Movie", layout);

        OverlayLayouts.HasLayout(template).Should().Be(counts);
        OverlayLayouts.UpdatedAtByType([template]).ContainsKey("Movie").Should().Be(counts);
    }

    [Fact]
    public void No_template_draws_nothing()
    {
        OverlayLayouts.Draws(null, OverlayAudioLanguages.ElementType).Should().BeFalse();
    }

    [Fact]
    public void A_library_uses_its_own_templates_and_the_server_wide_ones()
    {
        var library = Guid.NewGuid();
        var serverWide = Template("Movie", "[]");
        var own = Template("Season", "[]", library);
        var other = Template("Season", "[]", Guid.NewGuid());

        OverlayLayouts.InEffect([serverWide, own, other], library).Should().BeEquivalentTo([serverWide, own]);
    }

    [Fact]
    public void A_library_with_none_of_its_own_falls_back_to_the_default_templates()
    {
        var fallback = Template("Season", "[]", Guid.Empty);
        var other = Template("Season", "[]", Guid.NewGuid());

        OverlayLayouts.InEffect([fallback, other], Guid.NewGuid()).Should().BeEquivalentTo([fallback]);
    }

    [Fact]
    public void A_library_template_wins_over_the_server_wide_one_for_the_same_canvas()
    {
        var library = Guid.NewGuid();
        var serverWide = Template("Season", """[{"type":"resolution"}]""");
        var own = Template("Season", """[{"type":"multi_audio"}]""", library);

        OverlayLayouts.For([serverWide, own], "Season").Should().BeSameAs(own);
        OverlayLayouts.For([serverWide, own], "TvShow").Should().BeNull();
    }
}
