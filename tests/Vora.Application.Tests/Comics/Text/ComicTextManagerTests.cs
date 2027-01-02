using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Comics;
using Vora.Application.Comics.Pdf;
using Vora.Application.Comics.Text;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Application.Updates;
using Vora.Domain.Entities.Comics;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Comics.Text;

public sealed class ComicTextManagerTests : IDisposable
{
    private static readonly Guid Library = Guid.NewGuid();

    private readonly string _root = Directory.CreateTempSubdirectory("vora-text-ahead-").FullName;
    private readonly Shelf _shelf = new();
    private readonly IComicLetterReader _letters = Substitute.For<IComicLetterReader>();
    private readonly IComicTextModels _models = Substitute.For<IComicTextModels>();
    private readonly ITaskQueueManager _tasks = Substitute.For<ITaskQueueManager>();
    private readonly IServerActivity _activity = Substitute.For<IServerActivity>();
    private readonly List<string?> _said = [];
    private readonly ITaskProgressReporter _progress = Substitute.For<ITaskProgressReporter>();
    private readonly ComicTexts _texts;
    private readonly ComicTextManager _manager;

    public ComicTextManagerTests()
    {
        var paths = Options.Create(new StoragePathsOptions { ReadAlong = Path.Combine(_root, "readalong") });
        _models.AreReady.Returns(true);
        _letters.ReadAsync(Arg.Any<byte[]>(), Arg.Any<ComicTextModelFiles>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns([new ComicTextLine(new ComicPanel(0.2, 0.2, 0.5, 0.05), "HELLO", 0.99)]);
        _progress.When(progress => progress.Report(Arg.Any<string?>())).Do(call => _said.Add(call.Arg<string?>()));
        _texts = new ComicTexts(Substitute.For<IComicReader>(), _letters, _models, new ComicTextStore(paths), NullLogger<ComicTexts>.Instance);
        _manager = new ComicTextManager(_shelf, _texts, Substitute.For<IPdfPages>(), Substitute.For<IAvifDecoder>(), _tasks, _activity, paths, new HurriedClock(), NullLoggerFactory.Instance);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _texts.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private Guid Add(string name, params int[] widths)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, TestComics.Zip(widths.Select((width, i) => ($"p{i + 1}.png", Picture(width))).ToArray()));
        return _shelf.Add(path, new FileInfo(path).Length);
    }

    private static byte[] Picture(int width)
    {
        using var image = new Image<Rgb24>(width, 400, new Rgb24(255, 255, 255));
        using var png = new MemoryStream();
        image.SaveAsPng(png);
        return png.ToArray();
    }

    private int PagesRead => _letters.ReceivedCalls().Count();

    private Task ReadAsync(bool asked = true, CancellationToken? token = null) => _manager.ReadLibraryAsync(Library, asked, _progress, token ?? Token);

    [Fact]
    public async Task Every_page_is_read_once_and_the_comics_are_counted()
    {
        Add("a.cbz", 300, 301);
        Add("b.cbz", 302);
        (await _manager.GetCoverageAsync(Library, Token)).Should().Be(new ComicTextCoverageVM { Total = 2, HasFiles = true });

        await ReadAsync();
        await ReadAsync();

        PagesRead.Should().Be(3);
        (await _manager.GetCoverageAsync(Library, Token)).Should().Be(new ComicTextCoverageVM { Total = 2, Ready = 2, HasFiles = true });
        Directory.Exists(Path.Combine(_root, "readalong", "comic-pages")).Should().BeFalse();
    }

    [Fact]
    public async Task A_stopped_run_carries_on_at_the_page_it_had_reached()
    {
        Add("a.cbz", 300, 301, 302);
        using var restart = new CancellationTokenSource();
        _letters.ReadAsync(Arg.Any<byte[]>(), Arg.Any<ComicTextModelFiles>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            if (PagesRead == 2) restart.Cancel();
            return [];
        });

        await ((Func<Task>)(() => ReadAsync(token: restart.Token))).Should().ThrowAsync<OperationCanceledException>();
        var before = PagesRead;
        _shelf.Reads.Values.Single().Attempts.Should().Be(0);
        await ReadAsync();

        before.Should().Be(2);
        PagesRead.Should().BeLessThanOrEqualTo(4);
        (await _manager.GetCoverageAsync(Library, Token))?.Ready.Should().Be(1);
    }

    [Fact]
    public async Task It_waits_for_people_watching_and_for_other_tasks()
    {
        Add("a.cbz", 300);
        _activity.IsAnyonePlayingAsync().Returns(true, true, false);
        _tasks.IsDoingOtherWork().Returns(true, false);

        await ReadAsync();

        _said.Should().ContainInOrder("Waiting for other tasks to finish", "Waiting while someone is watching", "a, page 1 of 1 (comic 1 of 1)");
        PagesRead.Should().Be(1);
    }

    [Fact]
    public async Task Turning_it_off_stops_what_ran_by_itself_but_not_what_was_asked_for()
    {
        Add("a.cbz", 300, 301, 302);
        _shelf.ReadsAhead = true;
        _letters.ReadAsync(Arg.Any<byte[]>(), Arg.Any<ComicTextModelFiles>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            _shelf.ReadsAhead = false;
            return [];
        });

        await ReadAsync(asked: false);
        PagesRead.Should().Be(1);

        await ReadAsync(asked: true);
        PagesRead.Should().Be(3);
    }

    [Fact]
    public async Task A_file_that_cannot_be_read_is_tried_three_times_until_someone_asks_again()
    {
        var path = Path.Combine(_root, "bad.cbz");
        File.WriteAllText(path, "not a comic");
        _shelf.Add(path, 11);
        Add("good.cbz", 300);

        for (var i = 0; i < 5; i++) await ReadAsync();

        _shelf.Reads.Values.Should().ContainSingle(read => read.LastError != null).Which.Attempts.Should().Be(3);
        (await _manager.GetCoverageAsync(Library, Token)).Should().Be(new ComicTextCoverageVM { Total = 2, Ready = 1, CouldNotBeRead = 1, HasFiles = true });

        (await _manager.RequestAsync(Library, Token)).Should().Be(ComicTextRequestOutcome.Queued);
        _tasks.Received(1).QueueReadComicText(Library, "Comics", true);
        (await _manager.GetCoverageAsync(Library, Token))?.CouldNotBeRead.Should().Be(0);
    }

    [Fact]
    public async Task A_file_that_is_away_is_left_for_later_and_a_changed_one_is_read_again()
    {
        var away = Add("away.cbz", 300);
        File.Delete(_shelf.PathOf(away));
        await ReadAsync();
        _shelf.Reads.Should().BeEmpty();

        var changed = Add("changed.cbz", 300);
        await ReadAsync();
        var path = _shelf.PathOf(changed);
        File.WriteAllBytes(path, TestComics.Zip(("p1.png", Picture(350)), ("p2.png", Picture(351))));
        _shelf.Resize(changed, new FileInfo(path).Length);
        (await _manager.GetCoverageAsync(Library, Token))?.Ready.Should().Be(0);

        await ReadAsync();

        PagesRead.Should().Be(3);
        (await _manager.GetCoverageAsync(Library, Token))?.Ready.Should().Be(1);
    }

    [Fact]
    public async Task A_page_that_cannot_be_drawn_does_not_hold_back_the_comic()
    {
        var damaged = Picture(300)[..60];
        var path = Path.Combine(_root, "half.cbz");
        File.WriteAllBytes(path, TestComics.Zip(("p1.png", damaged), ("p2.png", Picture(300))));
        _shelf.Add(path, 1);

        await ReadAsync();

        PagesRead.Should().Be(1);
        (await _manager.GetCoverageAsync(Library, Token))?.Ready.Should().Be(1);
    }

    [Fact]
    public async Task Nothing_runs_by_itself_until_it_is_turned_on_and_its_files_are_there()
    {
        Add("a.cbz", 300);
        await _manager.QueueIfWantedAsync(Library, Token);
        await _manager.QueueWantedAsync(Token);
        await ReadAsync(asked: false);
        _models.AreReady.Returns(false);
        _shelf.ReadsAhead = true;
        await _manager.QueueIfWantedAsync(Library, Token);
        (await _manager.RequestAsync(Library, Token)).Should().Be(ComicTextRequestOutcome.FilesMissing);

        _tasks.DidNotReceiveWithAnyArgs().QueueReadComicText(default);
        PagesRead.Should().Be(0);

        _models.AreReady.Returns(true);
        await _manager.QueueWantedAsync(Token);
        _tasks.Received(1).QueueReadComicText(Library, "Comics");
    }

    [Fact]
    public async Task Only_a_comic_library_has_a_count()
    {
        (await _manager.GetCoverageAsync(Guid.NewGuid(), Token)).Should().BeNull();
        (await _manager.RequestAsync(Guid.NewGuid(), Token)).Should().Be(ComicTextRequestOutcome.NotFound);
    }

    private sealed class Shelf : IComicTextRepository
    {
        private readonly List<(Guid Issue, Guid File, string Path, long Bytes)> _files = [];

        public Dictionary<Guid, ComicTextRead> Reads { get; } = [];
        public bool ReadsAhead { get; set; }

        public Guid Add(string path, long bytes)
        {
            var file = Guid.NewGuid();
            _files.Add((Guid.NewGuid(), file, path, bytes));
            return file;
        }

        public string PathOf(Guid file) => _files.Single(f => f.File == file).Path;

        public void Resize(Guid file, long bytes)
        {
            var at = _files.FindIndex(f => f.File == file);
            _files[at] = _files[at] with { Bytes = bytes };
        }

        private ComicTextLibrary Comics => new(Library, "Comics", ReadsAhead);

        public Task<List<ComicTextLibrary>> ListLibrariesAsync(CancellationToken cancellationToken = default) => Task.FromResult<List<ComicTextLibrary>>([Comics]);

        public Task<ComicTextLibrary?> FindLibraryAsync(Guid libraryId, CancellationToken cancellationToken = default) => Task.FromResult(libraryId == Library ? Comics : null);

        public Task<List<ComicTextIssue>> ListAsync(Guid libraryId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_files.Select(f => new ComicTextIssue(f.Issue, [new ComicTextFile(f.File, f.Path, f.Bytes, Reads.GetValueOrDefault(f.File))])).ToList());

        public Task SaveAsync(ComicTextRead read, long? fileBytes = null, CancellationToken cancellationToken = default)
        {
            read.FileBytes = fileBytes ?? 0;
            Reads[read.MediaPartId] = read;
            return Task.CompletedTask;
        }

        public Task ForgetAttemptsAsync(Guid libraryId, CancellationToken cancellationToken = default)
        {
            foreach (var read in Reads.Values) (read.Attempts, read.LastError) = (0, null);
            return Task.CompletedTask;
        }
    }

    private sealed class HurriedClock : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            System.CreateTimer(callback, state, dueTime == Timeout.InfiniteTimeSpan ? dueTime : TimeSpan.Zero, period);
    }
}
