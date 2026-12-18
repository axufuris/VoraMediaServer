using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Vora.Application.Admin;
using Vora.Infrastructure.Persistence;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresMemoryReaderTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static PostgresMemoryReader Reader(VoraDbContext context) => new(context, NullLogger<PostgresMemoryReader>.Instance);

    private static MemorySource WithoutTheContainer(string? connectionString)
    {
        var host = new NpgsqlConnectionStringBuilder(connectionString).Host ?? "";
        var local = host.Split(',').All(h => h.Trim() is "localhost" or "127.0.0.1" or "::1");
        var processes = Process.GetProcessesByName("postgres");
        var running = processes.Length > 0;
        foreach (var process in processes) process.Dispose();
        return OperatingSystem.IsWindows() && local && running ? MemorySource.Processes : MemorySource.SharedMemory;
    }

    [Fact]
    public async Task A_superuser_connection_reads_the_database_containers_memory_when_the_server_runs_in_one()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var context = database.NewContext();
        var inContainerSql = $"SELECT (pg_catalog.pg_stat_file('{CgroupMemory.V2Current}', true)).size IS NOT NULL OR (pg_catalog.pg_stat_file('{CgroupMemory.V1Usage}', true)).size IS NOT NULL AS \"Value\"";
        var inContainer = await context.Database.SqlQueryRaw<bool>(inContainerSql).SingleAsync(cancellationToken);

        var reading = await Reader(context).ReadAsync(cancellationToken);

        reading.Should().NotBeNull();
        reading?.Bytes.Should().BePositive();
        reading?.Source.Should().Be(inContainer ? MemorySource.Container : WithoutTheContainer(context.Database.GetConnectionString()));
    }

    [Fact]
    public async Task A_role_that_may_not_read_server_files_gets_its_processes_or_shared_memory_instead()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var role = $"vora_plain_{Guid.NewGuid():N}";
        const string password = "plain-role-password";
        string plainConnection;
        await using (var admin = database.NewContext())
        {
            var createRole = $"CREATE ROLE \"{role}\" LOGIN PASSWORD '{password}'";
            await admin.Database.ExecuteSqlRawAsync(createRole, cancellationToken);
            plainConnection = new NpgsqlConnectionStringBuilder(admin.Database.GetConnectionString()) { Username = role, Password = password, Pooling = false }.ConnectionString;
        }

        try
        {
            await using var plain = new VoraDbContext(new DbContextOptionsBuilder<VoraDbContext>().UseNpgsql(plainConnection, npgsql => npgsql.UseVector()).Options);
            var reading = await Reader(plain).ReadAsync(cancellationToken);

            reading.Should().NotBeNull();
            reading?.Source.Should().Be(WithoutTheContainer(plainConnection));
            reading?.Bytes.Should().BePositive();
        }
        finally
        {
            await using var admin = database.NewContext();
            var dropRole = $"DROP ROLE IF EXISTS \"{role}\"";
            await admin.Database.ExecuteSqlRawAsync(dropRole, cancellationToken);
        }
    }
}
