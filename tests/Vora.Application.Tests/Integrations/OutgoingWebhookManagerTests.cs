using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Integrations;
using Vora.Domain.Entities.Integrations;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Integrations;

public class OutgoingWebhookManagerTests
{
    private readonly IOutgoingWebhookRepository _webhooks = Substitute.For<IOutgoingWebhookRepository>();
    private readonly IOutgoingWebhookSecretProtector _secrets = Substitute.For<IOutgoingWebhookSecretProtector>();
    private readonly IOutgoingWebhookPublisher _publisher = Substitute.For<IOutgoingWebhookPublisher>();
    private readonly OutgoingWebhookManager _manager;

    public OutgoingWebhookManagerTests()
    {
        _secrets.Protect(Arg.Any<string>()).Returns(call => "sealed:" + call.Arg<string>());
        _manager = new OutgoingWebhookManager(_webhooks, _secrets, _publisher, new OutgoingWebhookLog(), NullLogger<OutgoingWebhookManager>.Instance);
    }

    private static SaveOutgoingWebhookRequest Request(List<string>? events) => new()
    {
        Name = "Discord",
        Url = "https://discord.example.test/api/webhooks/1",
        Format = OutgoingWebhookFormat.Discord,
        Events = events
    };

    [Fact]
    public async Task No_events_at_all_is_a_plain_refusal_not_a_crash()
    {
        var result = await _manager.CreateAsync(Request(null));

        result.Error.Should().Be("Choose at least one event to send.");
        await _webhooks.DidNotReceive().AddAsync(Arg.Any<OutgoingWebhook>());
    }

    [Fact]
    public async Task Blank_entries_are_left_out_and_the_rest_trimmed()
    {
        OutgoingWebhook? saved = null;
        await _webhooks.AddAsync(Arg.Do<OutgoingWebhook>(w => saved = w));

        var result = await _manager.CreateAsync(Request(["  ", " " + OutgoingWebhookEvents.MediaWatched + " ", OutgoingWebhookEvents.MediaWatched]));

        result.Value.Should().NotBeNull();
        saved?.Events.Should().Equal(OutgoingWebhookEvents.MediaWatched);
        _publisher.Received(1).WebhooksChanged();
    }

    [Fact]
    public async Task An_unknown_event_is_named_in_the_refusal()
    {
        var result = await _manager.CreateAsync(Request(["media.exploded"]));

        result.Error.Should().Be("\"media.exploded\" is not an event this server sends.");
    }
}
