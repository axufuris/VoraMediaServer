using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Vora.Api.Middleware;
using Vora.Application.Devices;
using Vora.Infrastructure.Persistence;

namespace Vora.Api.Tests;

public class DeviceTrackingMiddlewareTests
{
    [Fact]
    public async Task First_requests_of_a_new_device_at_the_same_moment_add_it_once()
    {
        var name = Guid.NewGuid().ToString("N");
        await using var services = new ServiceCollection()
            .AddDbContext<VoraDbContext>(options => options.UseInMemoryDatabase(name))
            .AddScoped<IClientLocationResolver, SlowLocation>()
            .BuildServiceProvider();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var middleware = new DeviceTrackingMiddleware(_ => Task.CompletedTask, cache);
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())], "test"));

        for (var device = 0; device < 25; device++)
        {
            using var start = new Barrier(8);
            await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Factory.StartNew(async () =>
            {
                var context = new DefaultHttpContext { User = user };
                context.Request.Headers["X-Vora-Device-Id"] = $"device-{device}";
                start.SignalAndWait();
                await middleware.InvokeAsync(context, services);
            }, TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap()));
        }

        await using var scope = services.CreateAsyncScope();
        var saved = await scope.ServiceProvider.GetRequiredService<VoraDbContext>().ClientDevices.Select(d => d.DeviceId).ToListAsync(TestContext.Current.CancellationToken);
        saved.Should().HaveCount(25).And.OnlyHaveUniqueItems();
    }

    private sealed class SlowLocation : IClientLocationResolver
    {
        public async Task<string> ResolveAsync(string ip, string? fallback = null)
        {
            await Task.Delay(20);
            return "Home";
        }
    }
}
