using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Vora.Infrastructure.Persistence;

public enum DatabaseReach
{
    Ready,
    Missing,
    Unreachable
}

public static class VoraDatabase
{
    // Takes the configured connection string, never the DbContext's: EF hands that
    // one back without its password, so a probe with it fails to sign in.
    // A server that is down, still starting or full (a transient failure) is waited
    // for. Anything else, such as a wrong or missing password, is thrown: waiting
    // won't change it.
    public static async Task<DatabaseReach> ReachAsync(string? connectionString, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return DatabaseReach.Unreachable;

        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            return DatabaseReach.Ready;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName)
        {
            return DatabaseReach.Missing;
        }
        catch (Exception ex) when (ex is NpgsqlException { IsTransient: true } or SocketException or TimeoutException or IOException)
        {
            return DatabaseReach.Unreachable;
        }
    }

    public static string NameIn(string? connectionString) =>
        new NpgsqlConnectionStringBuilder(connectionString ?? string.Empty).Database ?? string.Empty;

    public static Task CreateAsync(DbContext db, CancellationToken cancellationToken = default) =>
        db.Database.GetService<IRelationalDatabaseCreator>().CreateAsync(cancellationToken);

    public static async Task EnsureMigrationHistoryAsync(DbContext db, CancellationToken cancellationToken = default) =>
        await db.Database.GetService<IHistoryRepository>().CreateIfNotExistsAsync(cancellationToken);
}
