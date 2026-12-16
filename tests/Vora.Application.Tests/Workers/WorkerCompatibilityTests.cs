using System.Globalization;
using Vora.Application.Workers;
using Vora.Transcoding.Workers;

namespace Vora.Application.Tests.Workers;

public class WorkerCompatibilityTests
{
    private const string ServerVersionText = "1.4.0";

    private static string CurrentProtocol => WorkerProtocol.Version.ToString(CultureInfo.InvariantCulture);

    [Fact]
    public void A_worker_of_the_servers_version_and_protocol_is_let_in_at_connect()
    {
        WorkerCompatibility.WhyRefusedAtConnect(ServerVersionText, CurrentProtocol, ServerVersionText).Should().BeNull();
        WorkerCompatibility.WhyRefusedAtConnect($" {ServerVersionText} ", CurrentProtocol, ServerVersionText).Should().BeNull();
    }

    [Fact]
    public void A_worker_of_another_version_is_refused_at_connect_with_both_versions()
    {
        WorkerCompatibility.WhyRefusedAtConnect("1.3.0", CurrentProtocol, ServerVersionText).Should().Be(
            "The worker is version 1.3.0 and the server is version 1.4.0. Run the worker image of the server's version.");
    }

    [Fact]
    public void A_worker_of_another_protocol_is_refused_at_connect_before_its_version_is_compared()
    {
        var other = (WorkerProtocol.Version + 1).ToString(CultureInfo.InvariantCulture);

        WorkerCompatibility.WhyRefusedAtConnect(ServerVersionText, other, ServerVersionText).Should().StartWith($"The worker speaks protocol {other} ");
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "1")]
    [InlineData("  ", "1")]
    [InlineData("1.3.0", null)]
    [InlineData("1.3.0", "")]
    [InlineData("1.3.0", "one")]
    [InlineData("1.3.0", "-1")]
    [InlineData("1.3.0", "1.0")]
    public void Missing_or_unreadable_headers_leave_the_judgement_to_the_registration(string? version, string? protocol)
    {
        WorkerCompatibility.WhyRefusedAtConnect(version, protocol, ServerVersionText).Should().BeNull();
    }
}
