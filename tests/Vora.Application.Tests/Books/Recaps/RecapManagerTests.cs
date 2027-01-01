using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Vora.Application.Ai;
using Vora.Application.Books;
using Vora.Application.Books.Recaps;
using Vora.Application.Books.ViewModels;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Books.Recaps;

public class RecapManagerTests
{
    private readonly IBookRepository _books = Substitute.For<IBookRepository>();
    private readonly IReadingManager _reading = Substitute.For<IReadingManager>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly IRecapWriter _writer = Substitute.For<IRecapWriter>();
    private readonly UserProfile _me = new() { Name = "Me", BookRecapsEnabled = true };
    private readonly ServerSetting _server = new() { EnableBookRecaps = true };
    private readonly Guid _book = Guid.NewGuid();
    private readonly MediaAccessFilter _access = MediaAccessFilter.Everything;
    private readonly RecapManager _manager;
    private Func<FinishedRecap> _write = () => new FinishedRecap(["So far."], []);
    private ReadingStateVM _state = new() { Locator = "{}", Progress = 0.4 };

    public RecapManagerTests()
    {
        _settings.GetSettingsAsync().Returns(_ => _server);
        _settings.GetAllPluginSettingsAsync(AiConnection.PluginId).Returns(new Dictionary<string, string> { [AiConnection.ApiKeyKey] = "test" });
        _users.GetProfileByIdAsync(_me.Id).Returns(_me);
        _reading.GetStateAsync(_me.Id, _book, _access, Arg.Any<CancellationToken>()).Returns(_ => _state);
        _books.GetFactsAsync(_book, _access, Arg.Any<CancellationToken>()).Returns(Facts(BookFormat.EBook));
        _writer.ListCharactersAsync(_me.Id, _book, Arg.Any<string?>(), Arg.Any<IProgress<double>>(), Arg.Any<CancellationToken>()).Returns([new BookCharacter("Mara", ["the keeper"], "Keeps the light.", "Chapter 1")]);
        _writer.WriteAsync(_me.Id, _book, Arg.Any<string?>(), Arg.Any<IProgress<double>>(), Arg.Any<CancellationToken>()).Returns(_ => _write());

        var scopes = new ServiceCollection().AddScoped(_ => _writer).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        _manager = new RecapManager(_books, _reading, _users, _settings, new RecapJobs(scopes, Substitute.For<IHostApplicationLifetime>(), NullLogger<RecapJobs>.Instance));
    }

    private BookFacts Facts(BookFormat format) => new(_book, null, 0, null, format);

    private Task<BookRecapVM?> Get() => _manager.GetAsync(_me.Id, _book, _access, TestContext.Current.CancellationToken);
    private Task<BookRecapVM?> Start() => _manager.StartAsync(_me.Id, _book, _access, TestContext.Current.CancellationToken);

    private async Task<BookRecapVM> Finished()
    {
        for (var wait = 0; wait < 500; wait++)
        {
            if (await Get() is { State: not RecapState.Making } recap) return recap;
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        throw new TimeoutException();
    }

    [Fact]
    public async Task A_recap_is_written_up_to_the_saved_place_and_says_when_there_is_more()
    {
        await Start();
        var recap = await Finished();
        recap.Should().BeEquivalentTo(new { State = RecapState.Ready, ReadTo = 0.4, HasReadOn = false, Recap = new[] { "So far." } });

        _state = new ReadingStateVM { Locator = "{}", Progress = 0.5 };
        (await Get())!.HasReadOn.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Nothing_is_written_while_the_server_or_the_profile_has_recaps_off(bool server, bool profile)
    {
        _server.EnableBookRecaps = server;
        _me.BookRecapsEnabled = profile;

        (await Start())!.State.Should().Be(RecapState.None);

        await _writer.DidNotReceiveWithAnyArgs().WriteAsync(default, default, default, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task It_is_not_offered_until_an_admin_turns_it_on()
    {
        _server.EnableBookRecaps = new ServerSetting().EnableBookRecaps;

        (await Get())!.IsAvailable.Should().BeFalse();
    }

    [Fact]
    public async Task It_is_not_offered_without_an_ai_connection_or_for_an_audiobook()
    {
        _settings.GetAllPluginSettingsAsync(AiConnection.PluginId).Returns(new Dictionary<string, string>());
        (await Get())!.IsAvailable.Should().BeFalse();

        _books.GetFactsAsync(_book, _access, Arg.Any<CancellationToken>()).Returns(Facts(BookFormat.Audiobook));
        (await Get()).Should().BeNull();
    }

    [Fact]
    public async Task Turning_recaps_off_forgets_what_was_written()
    {
        await Start();
        await Finished();

        await _manager.SetOnAsync(_me.Id, false, TestContext.Current.CancellationToken);
        _me.BookRecapsEnabled.Should().BeFalse();
        await _manager.SetOnAsync(_me.Id, true, TestContext.Current.CancellationToken);

        (await Get())!.State.Should().Be(RecapState.None);
    }

    [Fact]
    public async Task A_failure_is_told_without_the_details()
    {
        _write = () => throw new HttpRequestException("http://secret");
        await Start();
        (await Finished()).Should().BeEquivalentTo(new { State = RecapState.Failed, Problem = RecapJobs.NoReply });

        _write = () => throw new InvalidOperationException("AI monthly token limit reached");
        await Start();
        (await Finished()).Problem.Should().Be(RecapJobs.LimitReached);
    }

    [Fact]
    public async Task The_characters_are_listed_apart_from_the_recap()
    {
        await Start();
        await Finished();
        (await _manager.GetCharactersAsync(_me.Id, _book, _access, TestContext.Current.CancellationToken))!.State.Should().Be(RecapState.None);

        await _manager.StartCharactersAsync(_me.Id, _book, _access, TestContext.Current.CancellationToken);
        BookCharactersVM? list;
        do
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
            list = await _manager.GetCharactersAsync(_me.Id, _book, _access, TestContext.Current.CancellationToken);
        } while (list is { State: RecapState.Making });

        list!.Characters.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Name = "Mara", AlsoCalled = new[] { "the keeper" }, FirstSeen = "Chapter 1" });
        (await Get())!.State.Should().Be(RecapState.Ready);
    }

    [Fact]
    public async Task No_characters_are_listed_while_recaps_are_off()
    {
        _me.BookRecapsEnabled = false;

        (await _manager.StartCharactersAsync(_me.Id, _book, _access, TestContext.Current.CancellationToken))!.State.Should().Be(RecapState.None);

        await _writer.DidNotReceiveWithAnyArgs().ListCharactersAsync(default, default, default, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task An_unopened_book_has_nothing_to_recap()
    {
        _state = new ReadingStateVM();

        (await Start()).Should().BeEquivalentTo(new { State = RecapState.Failed, Problem = RecapWriter.TooEarly });
    }
}
