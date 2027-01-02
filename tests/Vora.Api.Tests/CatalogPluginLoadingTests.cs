using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Api.Extensions;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Audnexus;
using Vora.Plugins.Providers.Chaptarr;
using Vora.Plugins.Providers.ComicVine;
using Vora.Plugins.Providers.Kapowarr;
using Vora.Plugins.Providers.LazyLibrarian;
using Vora.Plugins.Providers.Metron;
using Vora.Plugins.Providers.Mylar;
using Vora.Plugins.Providers.OpenLibrary;
using Vora.Plugins.Providers.Radarr;
using Vora.Plugins.Providers.ReadingServers;
using Vora.Plugins.Providers.Sonarr;
using Vora.Plugins.Providers.Wikidata;
using Vora.Plugins.Providers.Wiktionary;

namespace Vora.Api.Tests;

public class CatalogPluginLoadingTests
{
    [Fact]
    public void The_loader_registers_the_book_and_comic_providers()
    {
        var services = Load();

        Registered<IBookMetadataProvider>(services).Should().BeEquivalentTo([typeof(OpenLibraryBookProvider), typeof(AudnexusBookProvider)]);
        Registered<IDictionaryProvider>(services).Should().BeEquivalentTo([typeof(WiktionaryDictionaryProvider)]);
        Registered<IBookSeriesProvider>(services).Should().BeEquivalentTo([typeof(WikidataSeriesProvider)]);
        Registered<IBookWorkProvider>(services).Should().BeEquivalentTo([typeof(WikidataSeriesProvider)]);
        Registered<IReadingHistoryProvider>(services).Should().BeEquivalentTo([typeof(AudiobookshelfHistoryProvider), typeof(KomgaHistoryProvider), typeof(KavitaHistoryProvider)]);
        Registered<IComicMetadataProvider>(services).Should().BeEquivalentTo([typeof(MetronComicProvider), typeof(ComicVineComicProvider)]);
    }

    [Fact]
    public void Book_and_comic_servers_are_offered_beside_Radarr_and_Sonarr()
    {
        var services = Load();

        Registered<IRequestProvider>(services).Should().BeEquivalentTo([typeof(RadarrRequestProvider), typeof(SonarrRequestProvider), typeof(ChaptarrRequestProvider), typeof(KapowarrRequestProvider), typeof(MylarRequestProvider), typeof(LazyLibrarianRequestProvider)]);
        Registered<ICalendarProvider>(services).Should().Contain([typeof(RadarrCalendarProvider), typeof(ChaptarrCalendarProvider), typeof(KapowarrCalendarProvider), typeof(MylarCalendarProvider), typeof(LazyLibrarianCalendarProvider)]);
    }

    private static ServiceCollection Load()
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
        return services;
    }

    private static IEnumerable<Type?> Registered<T>(IServiceCollection services) =>
        services.Where(service => service.ServiceType == typeof(T)).Select(service => service.ImplementationType);
}
