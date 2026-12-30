using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Vora.Api.Tests.Infra;

/// <summary>The stand-ins of the test that is running, which the shared server looks up on every request.</summary>
public sealed class SharedServerStubs
{
    private readonly Dictionary<Type, object> _current = [];
    private readonly List<Action<IServiceCollection>> _registrations = [];

    public SharedServerStubs Replace<T>(T stub) where T : class
    {
        _current[typeof(T)] = stub;
        _registrations.Add(services =>
        {
            services.RemoveAll<T>();
            services.AddTransient(provider => ReferenceEquals(provider, provider.GetRequiredService<RootProvider>().Provider)
                ? throw new InvalidOperationException($"A singleton asked for {typeof(T).Name} and would keep the first test's stand-in for every later test. Start a server per test here instead.")
                : Current<T>());
        });
        return this;
    }

    public T Current<T>() where T : class => (T)_current[typeof(T)];

    internal void Clear()
    {
        _current.Clear();
        _registrations.Clear();
    }

    internal void Register(IServiceCollection services)
    {
        services.AddSingleton<RootProvider>();
        foreach (var registration in _registrations) registration(services);
    }

    private sealed class RootProvider(IServiceProvider provider)
    {
        public IServiceProvider Provider => provider;
    }
}

/// <summary>Gives each test an address of its own, so one test's requests never use up another's rate limit.</summary>
internal sealed class SharedServerClientAddress : IStartupFilter
{
    private int _test;

    public void MoveToNextAddress() => _test++;

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, following) =>
        {
            context.Connection.RemoteIpAddress ??= new IPAddress([10, 0, (byte)(_test >> 8), (byte)_test]);
            return following(context);
        });
        next(app);
    };
}
