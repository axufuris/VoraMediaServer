using Vora.Application.Requests.Approval;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Requests.Approval;

public class RequestApprovalRulesTests
{
    [Fact]
    public void The_recommended_rules_are_the_ones_the_spec_asks_for()
    {
        var rules = RequestApprovalRules.Recommended();

        rules.AutoApproveMovies.Should().BeTrue();
        rules.AutoApproveShows.Should().BeTrue();
        rules.MaxMissingEpisodes.Should().BeEquivalentTo(new ApprovalLimit(true, 100));
        rules.MaxMissingSeasons.Should().BeEquivalentTo(new ApprovalLimit(true, 10));
        rules.MaxEpisodesPerSeason.Should().BeEquivalentTo(new ApprovalLimit(true, 40));
        rules.IncludeSpecials.Should().BeFalse();
        rules.CountExistingEpisodes.Should().BeFalse();
        rules.CountQueuedEpisodes.Should().BeFalse();
        rules.RequireApprovalForIncompleteMetadata.Should().BeTrue();
        rules.ManualSeriesTypes.Should().Equal("News", "Talk Show", "Video", "Unknown");
        rules.ManualGenreIds.Should().Equal(10763, 10766, 10767);
        rules.ManualStatuses.Should().BeEmpty();
    }

    [Fact]
    public void Rules_round_trip_through_json()
    {
        var rules = RequestApprovalRules.Recommended();
        rules.MaxMissingEpisodes = new ApprovalLimit(false, 250);
        rules.ManualStatuses = ["Canceled"];
        rules.IncludeSpecials = true;

        RequestApprovalRules.FromJson(rules.ToJson()).Should().BeEquivalentTo(rules);
    }

    [Fact]
    public void Stored_rules_missing_a_setting_take_the_recommended_value()
    {
        var rules = RequestApprovalRules.FromJsonOrRecommended("""{"autoApproveMovies":false}""");

        rules.AutoApproveMovies.Should().BeFalse();
        rules.MaxMissingEpisodes.Should().BeEquivalentTo(new ApprovalLimit(true, 100));
        rules.ManualGenreIds.Should().Equal(10763, 10766, 10767);
    }

    [Fact]
    public void Unreadable_rules_fall_back_to_the_recommended_ones()
    {
        RequestApprovalRules.FromJson("not json").Should().BeNull();
        RequestApprovalRules.FromJsonOrRecommended(null).Should().BeEquivalentTo(RequestApprovalRules.Recommended());
    }

    [Fact]
    public void Values_outside_the_catalog_and_limits_out_of_range_are_dropped()
    {
        var rules = new RequestApprovalRules
        {
            MaxMissingEpisodes = new ApprovalLimit(true, 0),
            MaxMissingSeasons = new ApprovalLimit(true, 1_000_000),
            ManualSeriesTypes = ["talk show", "Sitcom"],
            ManualGenreIds = [10766, 4242],
            ManualStatuses = ["ended", "Rumoured"]
        }.Normalized();

        rules.MaxMissingEpisodes.Value.Should().Be(100);
        rules.MaxMissingSeasons.Value.Should().Be(10);
        rules.ManualSeriesTypes.Should().Equal("Talk Show");
        rules.ManualGenreIds.Should().Equal(10766);
        rules.ManualStatuses.Should().Equal("Ended");
    }

    [Theory]
    [InlineData(AccountRequestApproval.ServerDefault, RequestApprovalMode.Conditional, RequestApprovalMode.Conditional)]
    [InlineData(AccountRequestApproval.ServerDefault, RequestApprovalMode.Disabled, RequestApprovalMode.Disabled)]
    [InlineData(AccountRequestApproval.Manual, RequestApprovalMode.Automatic, RequestApprovalMode.Manual)]
    [InlineData(AccountRequestApproval.Automatic, RequestApprovalMode.Manual, RequestApprovalMode.Automatic)]
    [InlineData(AccountRequestApproval.Conditional, RequestApprovalMode.Manual, RequestApprovalMode.Conditional)]
    public void An_account_follows_the_server_unless_it_has_its_own_mode(AccountRequestApproval account, RequestApprovalMode server, RequestApprovalMode expected)
    {
        RequestApprovalManager.EffectiveMode(account, server).Should().Be(expected);
    }

    [Theory]
    [InlineData(AccountRequestApproval.Automatic)]
    [InlineData(AccountRequestApproval.Conditional)]
    [InlineData(AccountRequestApproval.Manual)]
    public void A_server_with_requests_disabled_stops_every_accounts_requests_whatever_its_own_mode(AccountRequestApproval account)
    {
        RequestApprovalManager.EffectiveMode(account, RequestApprovalMode.Disabled).Should().Be(RequestApprovalMode.Disabled);
    }

    [Theory]
    [InlineData(AccountRequestApproval.Conditional, false, AccountRequestApproval.ServerDefault, AccountRequestApproval.Conditional)]
    [InlineData(null, true, AccountRequestApproval.ServerDefault, AccountRequestApproval.Automatic)]
    [InlineData(null, false, AccountRequestApproval.Automatic, AccountRequestApproval.ServerDefault)]
    [InlineData(null, false, AccountRequestApproval.Conditional, AccountRequestApproval.Conditional)]
    public void Older_clients_that_only_send_auto_approve_keep_working(AccountRequestApproval? requested, bool legacy, AccountRequestApproval current, AccountRequestApproval expected)
    {
        AccountRequestApprovals.Resolve(requested, legacy, current).Should().Be(expected);
    }
}
