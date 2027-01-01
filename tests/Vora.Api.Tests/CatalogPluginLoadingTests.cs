using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Api.Extensions;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Audnexus;
using Vora.Plugins.Providers.ComicVine;
using Vora.Plugins.Providers.Metron;
using Vora.Plugins.Providers.OpenLibrary;

namespace Vora.Api.Tests;

public class CatalogPluginLoadingTests
{
    [Fact]
    public void The_loader_registers_the_book_and_comic_providers()
    {
        var services = new ServiceCollection();
        var folder = Directory.CreateTempSubdirectory("vora-plugins-");
        try
        {
            services.AddVoraPlugins(folder.FullName, NullLogger.Instance);
        }
        finally
        {
            folder.Delete();
        }

        Registered<IBookMetadataProvider>(services).Should().BeEquivalentTo([typeof(OpenLibraryBookProvider), typeof(AudnexusBookProvider)]);
        Registered<IComicMetadataProvider>(services).Should().BeEquivalentTo([typeof(MetronComicProvider), typeof(ComicVineComicProvider)]);
    }

    private static IEnumerable<Type?> Registered<T>(IServiceCollection services) =>
        services.Where(service => service.ServiceType == typeof(T)).Select(service => service.ImplementationType);
}
