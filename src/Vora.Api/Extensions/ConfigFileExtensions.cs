using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.Json;

namespace Vora.Api.Extensions;

public static class ConfigFileExtensions
{
    public const string SettingKey = "Vora:ConfigFile";

    public static IConfigurationBuilder AddVoraConfigFile(this IConfigurationBuilder configuration)
    {
        var path = configuration is IConfiguration read ? read[SettingKey] : null;
        if (string.IsNullOrWhiteSpace(path))
        {
            return configuration;
        }

        var file = new JsonConfigurationSource { Path = path, Optional = false, ReloadOnChange = false };
        file.ResolveFileProvider();

        var environment = LastPlainEnvironmentSource(configuration.Sources);
        if (environment < 0)
        {
            configuration.Add(file);
        }
        else
        {
            configuration.Sources.Insert(environment, file);
        }

        return configuration;
    }

    private static int LastPlainEnvironmentSource(IList<IConfigurationSource> sources)
    {
        for (var i = sources.Count - 1; i >= 0; i--)
        {
            if (sources[i] is EnvironmentVariablesConfigurationSource { Prefix: null or "" })
            {
                return i;
            }
        }

        return -1;
    }
}
