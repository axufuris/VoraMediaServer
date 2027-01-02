using Vora.Application.Ai;

namespace Vora.Application.Tests.Ai;

public class OpenAiRetiredModelsTests
{
    private static readonly DateOnly Today = new(2027, 1, 2);

    [Theory]
    [InlineData("gpt-5", "gpt-6.2-sol")]
    [InlineData("gpt-5-2025-08-07", "gpt-6.2-sol")]
    [InlineData(" GPT-5 ", "gpt-6.2-sol")]
    [InlineData("gpt-5-mini", "gpt-6.1-terra")]
    [InlineData("gpt-5-nano", "gpt-6-luna")]
    [InlineData("gpt-4o", "gpt-6-luna")]
    [InlineData("gpt-4o-mini", "gpt-6-luna")]
    [InlineData("gpt-4.1", "gpt-6-luna")]
    [InlineData("gpt-4.1-mini", "gpt-6-luna")]
    [InlineData("gpt-4.1-nano", "gpt-6-luna")]
    public void A_model_that_is_shut_down_or_about_to_be_has_a_replacement(string model, string expected)
    {
        OpenAiRetiredModels.ReplacementFor(model, Today).Should().Be(expected);
    }

    [Theory]
    [InlineData("gpt-6-luna")]
    [InlineData("gpt-5.4-mini")]
    [InlineData("gpt-5.5")]
    [InlineData("ft:gpt-4o-mini:home::abc")]
    [InlineData("llama3.1")]
    [InlineData("")]
    [InlineData(null)]
    public void Any_other_model_stays(string? model)
    {
        OpenAiRetiredModels.ReplacementFor(model, Today).Should().BeNull();
    }

    [Fact]
    public void A_model_with_a_later_date_stays_until_two_weeks_before_it()
    {
        OpenAiRetiredModels.ReplacementFor("gpt-5.1", new DateOnly(2027, 3, 17)).Should().BeNull();
        OpenAiRetiredModels.ReplacementFor("gpt-5.1", new DateOnly(2027, 3, 18)).Should().Be("gpt-6.2-sol");
    }

    [Theory]
    [InlineData(OpenAiRetiredModels.Large)]
    [InlineData(OpenAiRetiredModels.Medium)]
    [InlineData(OpenAiRetiredModels.Small)]
    public void A_replacement_is_not_retired_itself(string model)
    {
        OpenAiRetiredModels.ReplacementFor(model, DateOnly.MaxValue).Should().BeNull();
    }
}
