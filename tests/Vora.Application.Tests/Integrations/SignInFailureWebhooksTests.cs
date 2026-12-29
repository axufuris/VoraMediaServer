using Microsoft.Extensions.Caching.Memory;
using Vora.Application.Integrations;

namespace Vora.Application.Tests.Integrations;

public class SignInFailureWebhooksTests
{
    private readonly IOutgoingWebhookPublisher _publisher = Substitute.For<IOutgoingWebhookPublisher>();
    private readonly SignInFailureWebhooks _failures;

    public SignInFailureWebhooksTests()
    {
        _publisher.Wants(OutgoingWebhookEvents.SignInFailed).Returns(true);
        _failures = new SignInFailureWebhooks(_publisher, new MemoryCache(new MemoryCacheOptions()));
    }

    [Fact]
    public void Repeated_failures_from_one_address_for_one_login_are_told_once_a_minute()
    {
        _failures.Report("sam@example.test", "203.0.113.4");
        _failures.Report("SAM@example.test", "203.0.113.4");
        _failures.Report("sam@example.test", "198.51.100.7");

        _publisher.Received(1).Publish(OutgoingWebhookEvents.SignInFailed, new SignInFailedData("sam@example.test", "203.0.113.4"), null);
        _publisher.Received(1).Publish(OutgoingWebhookEvents.SignInFailed, new SignInFailedData("sam@example.test", "198.51.100.7"), null);
    }

    [Fact]
    public void The_login_is_cut_short_and_loses_control_characters()
    {
        SignInFailureWebhooks.Shown(" sam\r\n@example.test ").Should().Be("sam@example.test");
        SignInFailureWebhooks.Shown(new string('a', 1000)).Should().HaveLength(SignInFailureWebhooks.MaxLoginLength);
        SignInFailureWebhooks.Shown(null).Should().BeEmpty();
    }

    [Fact]
    public void Nothing_is_sent_when_no_webhook_listens()
    {
        _publisher.Wants(OutgoingWebhookEvents.SignInFailed).Returns(false);

        _failures.Report("sam@example.test", "203.0.113.4");

        _publisher.DidNotReceive().Publish(Arg.Any<string>(), Arg.Any<object>(), Arg.Any<Guid?>());
    }
}
