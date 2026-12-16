using System.Globalization;
using Npgsql;

namespace Vora.ServerSetup;

internal static class DatabaseCheck
{
    public const string ConnectionVariable = "VORA_SETUP_CONNECTION_STRING";
    public const int MinimumServerVersion = 130000;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    public static async Task<string?> ProblemWithAsync(string connectionString)
    {
        NpgsqlConnectionStringBuilder settings;
        try
        {
            settings = new NpgsqlConnectionStringBuilder(connectionString) { Timeout = (int)Timeout.TotalSeconds, Pooling = false };
        }
        catch (ArgumentException ex)
        {
            return $"That is not a PostgreSQL connection string ({ex.Message}). It looks like Host=server;Port=5432;Database=vora;Username=vora;Password=...";
        }
        if (string.IsNullOrWhiteSpace(settings.Database)) return "Add the database's name to the connection string, as Database=vora.";

        using var cancel = new CancellationTokenSource(Timeout);
        try
        {
            await using var connection = new NpgsqlConnection(settings.ConnectionString);
            await connection.OpenAsync(cancel.Token);
            await using var command = new NpgsqlCommand(
                "select current_setting('server_version_num')::int, exists(select 1 from pg_available_extensions where name = 'vector')", connection);
            await using var reader = await command.ExecuteReaderAsync(cancel.Token);
            await reader.ReadAsync(cancel.Token);
            var version = reader.GetInt32(0);
            if (version < MinimumServerVersion)
            {
                return $"That server runs PostgreSQL {(version / 10000).ToString(CultureInfo.InvariantCulture)}; Vora needs 13 or later, and recommends 16.";
            }
            return reader.GetBoolean(1) ? null : "That server does not have the pgvector extension, which Vora needs. Install pgvector on it, or let Vora install its own database.";
        }
        catch (Exception ex) when (ex is NpgsqlException or OperationCanceledException or TimeoutException or InvalidOperationException)
        {
            return $"Vora could not connect to {settings.Host}:{settings.Port.ToString(CultureInfo.InvariantCulture)} ({ex.Message}).";
        }
    }
}
