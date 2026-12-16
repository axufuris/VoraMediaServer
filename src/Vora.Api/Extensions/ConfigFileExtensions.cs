using Vora.Transcoding.Hosting;

namespace Vora.Api.Extensions;

public static class ConfigFileExtensions
{
    public const string SettingKey = "Vora:ConfigFile";

    public static IConfigurationBuilder AddVoraConfigFile(this IConfigurationBuilder configuration)
    {
        var path = configuration is IConfiguration read ? read[SettingKey] : null;
        return string.IsNullOrWhiteSpace(path)
            ? configuration
            : ConfigFiles.AddBeforeEnvironment(configuration, path, optional: false);
    }
}
