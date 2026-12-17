using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Vora.Api.Extensions;
using Vora.Infrastructure.Persistence;

namespace Vora.Api.Tests;

// Startup's migration step, wired the way the server wires it: a pooled context
// built from the configured connection string, password included. The 1.4.10
// clean-machine install probed with the context's own string, which EF hands back
// without the password, so it waited 60 seconds and then crashed on 3D000.
public class MigrateDatabaseTests
{
    private const string ServerVariable = "VORA_TEST_POSTGRES";
    private const string SkipReason = "Set VORA_TEST_POSTGRES to a pgvector Postgres server to run the database tests.";

    private static string? Server => Environment.GetEnvironmentVariable(ServerVariable);

    private sealed class RecordingProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Entries { get; } = new();
        public ILogger CreateLogger(string categoryName) => new RecordingLogger(Entries, categoryName);
        public void Dispose() { }
    }

    private sealed class RecordingLogger(ConcurrentQueue<string> entries, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning) entries.Enqueue($"{logLevel} {category}: {formatter(state, exception)}");
        }
    }

    private static ServiceProvider Services(string connectionString, RecordingProvider logs)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = connectionString })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        services.AddVoraDatabase(configuration);
        return services.BuildServiceProvider();
    }

    private static string NewDatabase() =>
        new NpgsqlConnectionStringBuilder(Server) { Database = "vora_start_" + Guid.NewGuid().ToString("N") }.ConnectionString;

    private static async Task DropAsync(string connectionString)
    {
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(Server) { Database = "postgres" }.ConnectionString);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{VoraDatabase.NameIn(connectionString)}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task A_new_database_behind_a_password_is_created_and_migrated_without_a_warning()
    {
        Assert.SkipWhen(string.IsNullOrWhiteSpace(Server), SkipReason);
        new NpgsqlConnectionStringBuilder(Server).Password.Should().NotBeNullOrEmpty();
        var connectionString = NewDatabase();
        var logs = new RecordingProvider();
        try
        {
            var clock = Stopwatch.StartNew();
            await using (var first = Services(connectionString, logs))
            {
                await StartupTaskExtensions.MigrateDatabaseAsync(first);
            }
            clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(30));

            await using (var restarted = Services(connectionString, logs))
            {
                await StartupTaskExtensions.MigrateDatabaseAsync(restarted);

                using var scope = restarted.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<VoraDbContext>();
                (await db.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken)).Should().BeEmpty();
            }

            string.Join(Environment.NewLine, logs.Entries).Should().BeEmpty();
        }
        finally
        {
            await DropAsync(connectionString);
        }
    }

    [Fact]
    public async Task A_wrong_password_stops_startup_at_once_with_the_servers_answer()
    {
        Assert.SkipWhen(string.IsNullOrWhiteSpace(Server), SkipReason);
        var wrong = new NpgsqlConnectionStringBuilder(NewDatabase()) { Password = "not-the-password" }.ConnectionString;
        var logs = new RecordingProvider();
        await using var services = Services(wrong, logs);

        var clock = Stopwatch.StartNew();
        var thrown = await FluentActions.Awaiting(() => StartupTaskExtensions.MigrateDatabaseAsync(services))
            .Should().ThrowAsync<PostgresException>();

        thrown.Which.SqlState.Should().Be(PostgresErrorCodes.InvalidPassword);
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
        logs.Entries.Should().NotContain(entry => entry.Contains("not accepting connections"));
    }
}
