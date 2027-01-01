using Microsoft.Extensions.Caching.Memory;
using Vora.Application.Books.Import;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Books.Import;

public sealed class ReadingServerImportTests : IDisposable
{
    private readonly IReadingHistoryProvider _server = Substitute.For<IReadingHistoryProvider>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly IReadingImportManager _imports = Substitute.For<IReadingImportManager>();
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private readonly Guid _profile = Guid.NewGuid();
    private readonly ReadingServerImport _import;

    public ReadingServerImportTests()
    {
        _server.Id.Returns("made-up");
        _server.Name.Returns("Made-up");
        _server.WhereToFindTheKey.Returns("Under keys.");
        _server.IsConfiguredAsync().Returns(true);
        _server.ReadHistoryAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(RequestAnswer<ReadingHistory>.Of(new ReadingHistory([])));
        _imports.RunAsync(default, string.Empty, new ReadingHistory([]), default, default, MediaAccessFilter.Everything, Token).ReturnsForAnyArgs(new ReadingImportVM());
        _import = new ReadingServerImport([_server], _settings, _imports, _cache);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _cache.Dispose();

    private Task<ReadingServerImportResult?> RunAsync(bool save, string key = "one", Guid? profile = null, bool readAgain = false) =>
        _import.RunAsync(profile ?? _profile, "made-up", new ReadingServerImportRequest { Key = key, ReadAgain = readAgain }, save, MediaAccessFilter.Everything, Token);

    [Fact]
    public async Task The_import_uses_what_the_preview_read_once_and_only_for_the_same_profile_and_key()
    {
        await RunAsync(save: false, readAgain: true);
        await RunAsync(save: false);
        await RunAsync(save: true);
        await _server.Received(1).ReadHistoryAsync("one", Arg.Any<CancellationToken>());

        await RunAsync(save: false, readAgain: true);
        await RunAsync(save: true, profile: Guid.NewGuid());
        await RunAsync(save: true, key: "two");

        await _server.Received(3).ReadHistoryAsync("one", Arg.Any<CancellationToken>());
        await _server.Received(1).ReadHistoryAsync("two", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_server_switched_off_or_without_an_address_is_not_offered()
    {
        (await _import.GetServersAsync(Token)).Should().ContainSingle().Which.Should().BeEquivalentTo(new { Id = "made-up", Name = "Made-up", WhereToFindTheKey = "Under keys." });

        _settings.GetPluginSettingAsync("made-up", "is_enabled").Returns("false");
        (await _import.GetServersAsync(Token)).Should().BeEmpty();
        (await RunAsync(save: true)).Should().BeNull();

        _settings.GetPluginSettingAsync("made-up", "is_enabled").Returns("true");
        _server.IsConfiguredAsync().Returns(false);
        (await RunAsync(save: true)).Should().BeNull();
        await _server.DidNotReceiveWithAnyArgs().ReadHistoryAsync(string.Empty, Token);
    }

    [Fact]
    public async Task What_went_wrong_is_passed_on_and_nothing_is_imported()
    {
        _server.ReadHistoryAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(RequestAnswer<ReadingHistory>.Failed(RequestProblem.KeyRefused, "Refused."));

        (await RunAsync(save: true)).Should().Be(new ReadingServerImportResult(null, "Refused."));
        await _imports.DidNotReceiveWithAnyArgs().RunAsync(default, string.Empty, new ReadingHistory([]), default, default, MediaAccessFilter.Everything, Token);
    }
}
