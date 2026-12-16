using Microsoft.Extensions.Configuration;
using Vora.Api.Extensions;

namespace Vora.Api.Tests;

public sealed class ConfigFileExtensionsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vora-config-" + Guid.NewGuid().ToString("N"));
    private readonly string _variable = "VORA_CONFIG_TEST_" + Guid.NewGuid().ToString("N");

    public ConfigFileExtensionsTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(_variable + "__Key", null);
        Directory.Delete(_folder, recursive: true);
    }

    private string WriteFile(string value)
    {
        var path = Path.Combine(_folder, "vora.json");
        File.WriteAllText(path, $$"""{ "{{_variable}}": { "Key": "{{value}}", "FileOnly": "file" } }""");
        return path;
    }

    private ConfigurationManager Configuration(string? configFile)
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { [$"{_variable}:Key"] = "appsettings" });
        configuration.AddEnvironmentVariables();
        if (configFile != null)
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?> { [ConfigFileExtensions.SettingKey] = configFile });
        }
        return configuration;
    }

    [Fact]
    public void Nothing_is_added_without_the_setting()
    {
        var configuration = Configuration(null);
        var before = ((IConfigurationBuilder)configuration).Sources.Count;

        configuration.AddVoraConfigFile();

        ((IConfigurationBuilder)configuration).Sources.Count.Should().Be(before);
        configuration[$"{_variable}:Key"].Should().Be("appsettings");
    }

    [Fact]
    public void The_file_overrides_appsettings()
    {
        var configuration = Configuration(WriteFile("file"));

        configuration.AddVoraConfigFile();

        configuration[$"{_variable}:Key"].Should().Be("file");
        configuration[$"{_variable}:FileOnly"].Should().Be("file");
    }

    [Fact]
    public void Environment_variables_still_override_the_file()
    {
        Environment.SetEnvironmentVariable(_variable + "__Key", "environment");
        var configuration = Configuration(WriteFile("file"));

        configuration.AddVoraConfigFile();

        configuration[$"{_variable}:Key"].Should().Be("environment");
        configuration[$"{_variable}:FileOnly"].Should().Be("file");
    }

    [Fact]
    public void A_missing_file_stops_startup()
    {
        var configuration = Configuration(Path.Combine(_folder, "absent.json"));

        var add = () => configuration.AddVoraConfigFile();

        add.Should().Throw<FileNotFoundException>();
    }
}
