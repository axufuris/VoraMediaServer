using System.Data;
using System.Data.Common;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using Vora.Application.Admin;

namespace Vora.Infrastructure.Persistence;

public class PostgresMemoryReader(VoraDbContext context, ILogger<PostgresMemoryReader> logger) : IDatabaseMemoryReader
{
    private const string CanReadFilesSql =
        "SELECT has_function_privilege('pg_catalog.pg_read_file(text)', 'EXECUTE') " +
        "AND has_function_privilege('pg_catalog.pg_stat_file(text, boolean)', 'EXECUTE') " +
        "AND ((SELECT rolsuper FROM pg_catalog.pg_roles WHERE rolname = current_user) " +
        "OR pg_catalog.pg_has_role(current_user, 'pg_read_server_files', 'MEMBER'))";

    private const string CanReadSharedMemorySql =
        "SELECT has_table_privilege('pg_catalog.pg_shmem_allocations', 'SELECT') " +
        "AND has_function_privilege('pg_catalog.pg_get_shmem_allocations()', 'EXECUTE')";

    private static readonly string[] LocalHosts = ["localhost", "127.0.0.1", "::1"];

    public async Task<MemoryReading?> ReadAsync(CancellationToken cancellationToken = default)
    {
        if (!context.Database.IsNpgsql()) return null;
        var connection = context.Database.GetDbConnection();
        var opened = connection.State != ConnectionState.Open;
        try
        {
            if (opened) await connection.OpenAsync(cancellationToken);
            if (await ScalarAsync(connection, CanReadFilesSql, cancellationToken) is true && await FromContainerAsync(connection, cancellationToken) is long container)
                return new MemoryReading(container, MemorySource.Container);

            var shared = await SharedMemoryAsync(connection, cancellationToken);
            if (OperatingSystem.IsWindows() && IsLocal(connection.ConnectionString) && LocalProcessesBytes() is long processes)
                return new MemoryReading(processes + shared, MemorySource.Processes);
            return shared > 0 ? new MemoryReading(shared, MemorySource.SharedMemory) : null;
        }
        catch (DbException ex)
        {
            logger.LogDebug(ex, "Could not read how much memory PostgreSQL is using.");
            return null;
        }
        finally
        {
            if (opened) await connection.CloseAsync();
        }
    }

    private static async Task<long?> FromContainerAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        if (await FileExistsAsync(connection, CgroupMemory.V2Current, cancellationToken))
            return CgroupMemory.InUse(
                await ReadFileAsync(connection, CgroupMemory.V2Current, cancellationToken),
                await ReadFileIfThereAsync(connection, CgroupMemory.V2Stat, cancellationToken),
                v2: true);
        if (await FileExistsAsync(connection, CgroupMemory.V1Usage, cancellationToken))
            return CgroupMemory.InUse(
                await ReadFileAsync(connection, CgroupMemory.V1Usage, cancellationToken),
                await ReadFileIfThereAsync(connection, CgroupMemory.V1Stat, cancellationToken),
                v2: false);
        return null;
    }

    private static async Task<long> SharedMemoryAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        var sql = await ScalarAsync(connection, CanReadSharedMemorySql, cancellationToken) is true
            ? "SELECT COALESCE(sum(allocated_size), 0)::bigint FROM pg_catalog.pg_shmem_allocations"
            : "SELECT pg_catalog.pg_size_bytes(pg_catalog.current_setting('shared_buffers'))::bigint";
        return await ScalarAsync(connection, sql, cancellationToken) is long bytes ? bytes : 0;
    }

    private static async Task<bool> FileExistsAsync(DbConnection connection, string path, CancellationToken cancellationToken) =>
        await ScalarAsync(connection, "SELECT (pg_catalog.pg_stat_file(@path, true)).size IS NOT NULL", cancellationToken, path) is true;

    private static async Task<string?> ReadFileAsync(DbConnection connection, string path, CancellationToken cancellationToken) =>
        await ScalarAsync(connection, "SELECT pg_catalog.pg_read_file(@path)", cancellationToken, path) as string;

    private static async Task<string?> ReadFileIfThereAsync(DbConnection connection, string path, CancellationToken cancellationToken) =>
        await FileExistsAsync(connection, path, cancellationToken) ? await ReadFileAsync(connection, path, cancellationToken) : null;

    private static async Task<object?> ScalarAsync(DbConnection connection, string sql, CancellationToken cancellationToken, string? path = null)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        if (path is not null)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = "path";
            parameter.Value = path;
            command.Parameters.Add(parameter);
        }
        return await command.ExecuteScalarAsync(cancellationToken);
    }

    private static bool IsLocal(string connectionString)
    {
        var host = new NpgsqlConnectionStringBuilder(connectionString).Host;
        return host is not null && host.Split(',').All(h => LocalHosts.Contains(h.Trim(), StringComparer.OrdinalIgnoreCase));
    }

    private static long? LocalProcessesBytes()
    {
        var processes = Process.GetProcessesByName("postgres");
        try
        {
            if (processes.Length == 0) return null;
            long total = 0;
            foreach (var process in processes)
            {
                try
                {
                    total += process.PrivateMemorySize64;
                }
                catch (InvalidOperationException)
                {
                }
            }
            return total;
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }
}
