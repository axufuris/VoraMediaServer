using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Vora.Transcoding.Hosting.Setup;

namespace Vora.ServerSetup;

internal sealed record DatabaseLogin(int Port, string User, string Password);

internal sealed record PreparedConfig(string Json, DatabaseLogin? BundledDatabase);

internal static class ServerConfig
{
    public const string InstallKind = "WindowsInstaller";
    public const string BundledDatabase = "Bundled";
    public const string OwnDatabase = "Own";
    public const string DatabaseUser = "vora";
    public const string DatabaseName = "vora";
    public const int JwtSecretBytes = 64;
    public const int DatabasePasswordBytes = 32;

    private const string Placeholder = "REPLACE_THIS_WITH_A_VERY_LONG_AND_SECURE_RANDOM_STRING_IN_PRODUCTION!";
    private const int JwtMinSecretLength = 32;
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static PreparedConfig Prepare(string? existingJson, ServerLayout layout, string? ownDatabase, Func<int> freeDatabasePort, Func<int, byte[]> randomBytes)
    {
        var document = Parse(existingJson);
        var connections = Section(document, "ConnectionStrings");
        var install = Section(Section(document, "Vora"), "Install");

        var connection = Text(connections["DefaultConnection"]);
        DatabaseLogin? bundled;
        if (!string.IsNullOrWhiteSpace(ownDatabase))
        {
            bundled = null;
            connections["DefaultConnection"] = ownDatabase.Trim();
            install["Database"] = OwnDatabase;
        }
        else if (string.IsNullOrWhiteSpace(connection))
        {
            bundled = new DatabaseLogin(freeDatabasePort(), DatabaseUser, Convert.ToHexStringLower(randomBytes(DatabasePasswordBytes)));
            connections["DefaultConnection"] = ConnectionString(bundled);
            install["Database"] = BundledDatabase;
        }
        else
        {
            bundled = string.Equals(Text(install["Database"]), BundledDatabase, StringComparison.Ordinal)
                ? LoginIn(connection)
                : null;
        }

        var jwt = Section(document, "Jwt");
        var secret = Text(jwt["SecretKey"]);
        if (string.IsNullOrWhiteSpace(secret) || secret == Placeholder || Encoding.UTF8.GetByteCount(secret) < JwtMinSecretLength)
        {
            jwt["SecretKey"] = Convert.ToBase64String(randomBytes(JwtSecretBytes));
        }

        var storage = Section(document, "StoragePaths");
        foreach (var (setting, folder) in layout.Storage)
        {
            if (string.IsNullOrWhiteSpace(Text(storage[setting]))) storage[setting] = folder;
        }

        install["Kind"] = InstallKind;
        install["UpdatesFolder"] = layout.Updates;
        return new PreparedConfig(document.ToJsonString(Indented), bundled);
    }

    public static DatabaseLogin? BundledLoginIn(string? json)
    {
        var document = Parse(json);
        var install = Section(Section(document, "Vora"), "Install");
        if (!string.Equals(Text(install["Database"]), BundledDatabase, StringComparison.Ordinal)) return null;
        var connection = Text(Section(document, "ConnectionStrings")["DefaultConnection"]);
        return string.IsNullOrWhiteSpace(connection) ? null : LoginIn(connection);
    }

    public static string ConnectionString(DatabaseLogin login) =>
        string.Create(CultureInfo.InvariantCulture, $"Host=127.0.0.1;Port={login.Port};Database={DatabaseName};Username={login.User};Password={login.Password}");

    public static void Write(string file, string json)
    {
        var folder = Path.GetDirectoryName(file) ?? ".";
        Directory.CreateDirectory(folder);
        var staged = Path.Combine(folder, $".{Path.GetFileName(file)}.{Guid.NewGuid():N}.tmp");
        File.WriteAllText(staged, json);
        File.Move(staged, file, overwrite: true);
    }

    private static DatabaseLogin LoginIn(string connection)
    {
        var parts = new DbConnectionStringBuilder { ConnectionString = connection };
        string Part(string key) => parts.TryGetValue(key, out var value) ? Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty : string.Empty;
        if (!int.TryParse(Part("Port"), NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
        {
            throw new ServiceSetupException("The saved connection string for the bundled database has no port.");
        }
        var user = Part("Username");
        var password = Part("Password");
        if (user.Length == 0 || password.Length == 0)
        {
            throw new ServiceSetupException("The saved connection string for the bundled database has no user name or password.");
        }
        return new DatabaseLogin(port, user, password);
    }

    private static JsonObject Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new JsonObject();
        try
        {
            return JsonNode.Parse(json) as JsonObject ?? throw new JsonException("it is not a JSON object");
        }
        catch (JsonException ex)
        {
            throw new ServiceSetupException($"The saved settings are not valid JSON ({ex.Message}). Fix or delete the file and run setup again.");
        }
    }

    private static JsonObject Section(JsonObject parent, string name)
    {
        if (parent[name] is JsonObject section) return section;
        section = new JsonObject();
        parent[name] = section;
        return section;
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
