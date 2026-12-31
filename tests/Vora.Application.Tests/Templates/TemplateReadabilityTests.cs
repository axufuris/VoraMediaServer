using System.Text.Json;
using FluentAssertions;
using Vora.Application.Templates;

namespace Vora.Application.Tests.Templates;

public class TemplateReadabilityTests
{
    private const string Warning = "Secondary text on tinted glass would be hard to read";

    [Theory]
    [InlineData("tinted", true)]
    [InlineData("frosted", false)]
    [InlineData("solid", false)]
    public void Warns_when_the_accent_in_tinted_glass_swallows_the_text(string look, bool warned)
    {
        var manifest = JsonDocument.Parse($$"""
            {
              "tokens": { "colors": { "bgSurface": "#202020", "textSecondary": "#9a9a9a", "accent500": "#ffffff" } },
              "style": { "surfaces": { "look": "{{look}}" } }
            }
            """).RootElement;

        TemplateReadability.FindWarnings(manifest).Contains(Warning).Should().Be(warned);
    }
}
