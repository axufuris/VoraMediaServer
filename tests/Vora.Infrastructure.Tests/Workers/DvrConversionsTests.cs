using Vora.Infrastructure.Workers;

namespace Vora.Infrastructure.Tests.Workers;

public class DvrConversionsTests
{
    [Fact]
    public async Task Stopping_a_conversion_cancels_it_and_waits_until_it_has_ended()
    {
        var conversions = new DvrConversions();
        var sessionId = Guid.NewGuid();
        var conversion = conversions.Begin(sessionId);
        var cleanedUp = false;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, conversion.Token);
            }
            catch (OperationCanceledException)
            {
                await Task.Delay(100);
                Volatile.Write(ref cleanedUp, true);
                conversion.Dispose();
            }
        }, TestContext.Current.CancellationToken);

        await conversions.StopAsync(sessionId);

        Volatile.Read(ref cleanedUp).Should().BeTrue();
    }

    [Fact]
    public async Task Stopping_a_recording_that_is_not_being_converted_returns_at_once()
    {
        var conversions = new DvrConversions();
        using var other = conversions.Begin(Guid.NewGuid());

        var stopping = conversions.StopAsync(Guid.NewGuid());

        await stopping.WaitAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        stopping.IsCompletedSuccessfully.Should().BeTrue();
    }

    [Fact]
    public async Task A_finished_conversion_cannot_be_stopped()
    {
        var conversions = new DvrConversions();
        var sessionId = Guid.NewGuid();
        var conversion = conversions.Begin(sessionId);
        var token = conversion.Token;
        conversion.Dispose();

        await conversions.StopAsync(sessionId);

        token.IsCancellationRequested.Should().BeFalse();
    }
}
