using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using Vora.Infrastructure.Persistence;

namespace Vora.Infrastructure.Tests.Postgres;

public class DatabaseFirstStartTests
{
    private sealed class RecordingLogger(ConcurrentQueue<string> entries, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning) entries.Enqueue($"{logLevel} {category}: {formatter(state, exception)}");
        }
    }

    private sealed class RecordingProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Entries { get; } = new();
        public ILogger CreateLogger(string categoryName) => new RecordingLogger(Entries, categoryName);
        public void Dispose() { }
    }

    private static string NewDatabase() =>
        new NpgsqlConnectionStringBuilder(PostgresDatabase.ServerConnection) { Database = "vora_first_" + Guid.NewGuid().ToString("N") }.ConnectionString;

    private static VoraDbContext Context(string connectionString, RecordingProvider logs) =>
        new(new DbContextOptionsBuilder<VoraDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.UseVector())
            .UseLoggerFactory(LoggerFactory.Create(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Trace)))
            .Options);

    private static async Task DropAsync(string connectionString)
    {
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(PostgresDatabase.ServerConnection) { Database = "postgres" }.ConnectionString);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{VoraDatabase.NameIn(connectionString)}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task A_missing_database_is_told_apart_created_and_migrated_without_a_warning()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var ct = TestContext.Current.CancellationToken;
        var connectionString = NewDatabase();
        var logs = new RecordingProvider();
        try
        {
            (await VoraDatabase.ReachAsync(connectionString, ct)).Should().Be(DatabaseReach.Missing);

            await using (var db = Context(connectionString, logs))
            {
                await VoraDatabase.CreateAsync(db, ct);
                (await VoraDatabase.ReachAsync(connectionString, ct)).Should().Be(DatabaseReach.Ready);
                await VoraDatabase.EnsureMigrationHistoryAsync(db, ct);
                await VoraDatabase.EnsureMigrationHistoryAsync(db, ct);
                (await db.Database.GetPendingMigrationsAsync(ct)).Should().NotBeEmpty();
                await db.Database.MigrateAsync(ct);
                (await db.Database.GetPendingMigrationsAsync(ct)).Should().BeEmpty();
            }

            await using (var restarted = Context(connectionString, logs))
            {
                (await VoraDatabase.ReachAsync(connectionString, ct)).Should().Be(DatabaseReach.Ready);
                await VoraDatabase.EnsureMigrationHistoryAsync(restarted, ct);
                (await restarted.Database.GetPendingMigrationsAsync(ct)).Should().BeEmpty();
            }

            string.Join(Environment.NewLine, logs.Entries).Should().BeEmpty();
        }
        finally
        {
            await DropAsync(connectionString);
        }
    }

    [Fact]
    public async Task The_contexts_own_connection_string_has_no_password_so_the_probe_takes_the_configured_one()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var ct = TestContext.Current.CancellationToken;
        var configured = NewDatabase();
        await using var db = Context(configured, new RecordingProvider());

        var fromContext = db.Database.GetConnectionString();

        new NpgsqlConnectionStringBuilder(fromContext).Password.Should().BeNullOrEmpty();
        await FluentActions.Awaiting(() => VoraDatabase.ReachAsync(fromContext, ct)).Should().ThrowAsync<NpgsqlException>();
        (await VoraDatabase.ReachAsync(configured, ct)).Should().Be(DatabaseReach.Missing);
    }

    [Fact]
    public async Task A_wrong_password_is_thrown_at_once_instead_of_waited_for()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var wrong = new NpgsqlConnectionStringBuilder(NewDatabase()) { Password = "not-the-password" }.ConnectionString;

        var thrown = await FluentActions.Awaiting(() => VoraDatabase.ReachAsync(wrong, TestContext.Current.CancellationToken))
            .Should().ThrowAsync<PostgresException>();
        thrown.Which.SqlState.Should().Be(PostgresErrorCodes.InvalidPassword);
    }

    [Fact]
    public async Task A_server_that_does_not_answer_is_unreachable()
    {
        var closed = new NpgsqlConnectionStringBuilder { Host = "127.0.0.1", Port = 1, Database = "vora", Username = "vora", Password = "x", Timeout = 2 }.ConnectionString;

        (await VoraDatabase.ReachAsync(closed, TestContext.Current.CancellationToken)).Should().Be(DatabaseReach.Unreachable);
        (await VoraDatabase.ReachAsync(null, TestContext.Current.CancellationToken)).Should().Be(DatabaseReach.Unreachable);
    }

    [Fact]
    public void The_database_name_comes_from_the_connection_string()
    {
        VoraDatabase.NameIn("Host=127.0.0.1;Port=54329;Database=vora;Username=vora").Should().Be("vora");
        VoraDatabase.NameIn(null).Should().BeEmpty();
    }
}
