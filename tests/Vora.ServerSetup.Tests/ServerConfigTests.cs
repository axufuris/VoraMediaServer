using System.Text.Json.Nodes;
using Vora.Application.Settings;
using Vora.Transcoding.Hosting.Setup;

namespace Vora.ServerSetup.Tests;

public class ServerConfigTests
{
    private static readonly ServerLayout Layout = new(@"C:\Program Files\Vora", @"C:\ProgramData\Vora");

    private static byte[] Bytes(int count) => Enumerable.Range(1, count).Select(i => (byte)i).ToArray();

    private static PreparedConfig Prepare(string? json, int port = 54329) =>
        ServerConfig.Prepare(json, Layout, null, () => port, Bytes);

    private static JsonObject Read(PreparedConfig config) =>
        JsonNode.Parse(config.Json) as JsonObject ?? throw new InvalidOperationException("The settings are not a JSON object");

    private static JsonObject Child(JsonObject parent, string key) =>
        parent[key] as JsonObject ?? throw new InvalidOperationException($"No {key} section");

    private static string Text(JsonObject root, params string[] path)
    {
        var parent = path[..^1].Aggregate(root, Child);
        return parent[path[^1]]?.GetValue<string>() ?? throw new InvalidOperationException($"No {string.Join(':', path)}");
    }

    [Fact]
    public void A_first_install_makes_the_bundled_database_login_and_a_signing_secret()
    {
        var config = Prepare(null);
        var json = Read(config);

        config.BundledDatabase.Should().Be(new DatabaseLogin(54329, "vora", Convert.ToHexStringLower(Bytes(32))));
        Text(json, "ConnectionStrings", "DefaultConnection").Should()
            .Be($"Host=127.0.0.1;Port=54329;Database=vora;Username=vora;Password={Convert.ToHexStringLower(Bytes(32))}");
        Text(json, "Jwt", "SecretKey").Should().Be(Convert.ToBase64String(Bytes(64)));
        Text(json, "Vora", "Install", "Kind").Should().Be("WindowsInstaller");
        Text(json, "Vora", "Install", "Database").Should().Be("Bundled");
        Text(json, "Vora", "Install", "UpdatesFolder").Should().Be(Layout.Updates);
    }

    [Fact]
    public void Every_storage_folder_goes_under_the_data_folder()
    {
        var storage = Child(Read(Prepare(null)), "StoragePaths");

        storage.Select(pair => pair.Key).Should().BeEquivalentTo(typeof(StoragePathsOptions).GetProperties().Select(property => property.Name));
        Text(storage, "CustomArtwork").Should().Be(@"C:\ProgramData\Vora\data\custom_artwork");
        Text(storage, "IptvDvr").Should().Be(@"C:\ProgramData\Vora\data\iptv\dvr");
        Text(storage, "Logs").Should().Be(Layout.Logs);
    }

    [Fact]
    public void An_upgrade_keeps_the_secrets_the_port_and_any_folder_the_admin_moved()
    {
        var first = Prepare(null);
        var moved = Read(first);
        Child(moved, "StoragePaths")["IptvDvr"] = @"E:\Recordings";

        var again = ServerConfig.Prepare(moved.ToJsonString(), Layout, null, () => throw new InvalidOperationException("no new port"), _ => throw new InvalidOperationException("no new secret"));
        var json = Read(again);

        again.BundledDatabase.Should().Be(first.BundledDatabase);
        Text(json, "Jwt", "SecretKey").Should().Be(Text(Read(first), "Jwt", "SecretKey"));
        Text(json, "StoragePaths", "IptvDvr").Should().Be(@"E:\Recordings");
    }

    [Theory]
    [InlineData("REPLACE_THIS_WITH_A_VERY_LONG_AND_SECURE_RANDOM_STRING_IN_PRODUCTION!")]
    [InlineData("too-short")]
    [InlineData("")]
    public void A_placeholder_or_short_signing_secret_is_replaced(string secret)
    {
        var json = Read(Prepare($$"""{ "Jwt": { "SecretKey": "{{secret}}" } }"""));

        Text(json, "Jwt", "SecretKey").Should().Be(Convert.ToBase64String(Bytes(64)));
    }

    [Fact]
    public void Its_own_database_is_left_alone()
    {
        var config = Prepare("""{ "ConnectionStrings": { "DefaultConnection": "Host=db.lan;Database=vora;Username=me;Password=x" } }""");

        config.BundledDatabase.Should().BeNull();
        Text(Read(config), "ConnectionStrings", "DefaultConnection").Should().Be("Host=db.lan;Database=vora;Username=me;Password=x");
    }

    [Fact]
    public void A_database_of_its_own_replaces_the_connection_and_needs_no_bundled_one()
    {
        var bundled = Read(Prepare(null)).ToJsonString();

        var config = ServerConfig.Prepare(bundled, Layout, " Host=db.lan;Database=vora;Username=me;Password=x ", () => throw new InvalidOperationException("no port"), Bytes);
        var json = Read(config);

        config.BundledDatabase.Should().BeNull();
        Text(json, "ConnectionStrings", "DefaultConnection").Should().Be("Host=db.lan;Database=vora;Username=me;Password=x");
        Text(json, "Vora", "Install", "Database").Should().Be("Own");
    }

    [Fact]
    public void Settings_that_are_not_json_stop_setup_with_the_reason()
    {
        var prepare = () => Prepare("{ not json");

        prepare.Should().Throw<ServiceSetupException>().WithMessage("*not valid JSON*");
    }

    [Fact]
    public void A_bundled_login_without_a_port_stops_setup()
    {
        var prepare = () => Prepare("""{ "ConnectionStrings": { "DefaultConnection": "Host=127.0.0.1;Username=vora;Password=x" }, "Vora": { "Install": { "Database": "Bundled" } } }""");

        prepare.Should().Throw<ServiceSetupException>().WithMessage("*no port*");
    }
}
