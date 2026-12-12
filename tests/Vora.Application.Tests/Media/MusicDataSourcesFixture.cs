using NSubstitute;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Media;

internal static class MusicDataSourcesFixture
{
    public static MusicDataSources None() =>
        new(Array.Empty<IListeningDataProvider>(), Array.Empty<IArtistInfoProvider>(), Substitute.For<ISystemSettingsRepository>());
}
