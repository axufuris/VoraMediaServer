using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.Json;

namespace Vora.Transcoding.Hosting;

public static class ConfigFiles
{
    public static IConfigurationBuilder AddBeforeEnvironment(IConfigurationBuilder configuration, string path, bool optional)
    {
        var file = new JsonConfigurationSource { Path = path, Optional = optional, ReloadOnChange = false };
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
