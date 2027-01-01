using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Comics;

namespace Vora.Application.Tests.Comics;

public sealed class ComicPageCacheTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly string _folder = Directory.CreateTempSubdirectory("vora-comic-cache-").FullName;
    private readonly Clock _clock = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private ComicPageCache Cache(long maxBytes) => new(_folder, maxBytes, NullLogger<ComicPageCache>.Instance, _clock);

    private static ComicFileStamp Comic(string path) => new(path, 1, DateTime.UnixEpoch);

    private void Add(ComicPageCache cache, ComicFileStamp comic, int page)
    {
        cache.Add(comic, page, 480, new byte[100]);
        _clock.Now = _clock.Now.AddHours(1);
    }

    [Fact]
    public void The_pages_used_longest_ago_go_first()
    {
        var cache = Cache(1000);
        for (var i = 0; i < 10; i++) Add(cache, Comic($"{i}.cbz"), 0);
        cache.Open(Comic("0.cbz"), 0, 480)!.Dispose();

        Add(cache, Comic("new.cbz"), 0);

        cache.Contains(Comic("0.cbz"), 0, 480).Should().BeTrue();
        cache.Contains(Comic("1.cbz"), 0, 480).Should().BeFalse();
        cache.Contains(Comic("2.cbz"), 0, 480).Should().BeFalse();
        cache.Contains(Comic("3.cbz"), 0, 480).Should().BeTrue();
        cache.Contains(Comic("new.cbz"), 0, 480).Should().BeTrue();
        Directory.GetDirectories(_folder).Should().HaveCount(9);
    }

    [Fact]
    public void What_was_kept_before_a_restart_counts()
    {
        var before = Cache(1000);
        for (var i = 0; i < 10; i++) Add(before, Comic($"{i}.cbz"), 0);

        Add(Cache(1000), Comic("new.cbz"), 0);

        Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).Should().HaveCount(9);
    }

    [Fact]
    public void A_comic_being_unpacked_keeps_its_pages()
    {
        var cache = Cache(300);
        var comic = Comic("big.cb7");
        using (cache.KeepWhileFilling(comic))
        {
            for (var i = 0; i < 6; i++) Add(cache, comic, i);
            Enumerable.Range(0, 6).Should().OnlyContain(page => cache.Contains(comic, page, 480));
        }

        Add(cache, Comic("next.cbz"), 0);

        Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).Should().HaveCount(2);
    }

    [Fact]
    public void Removing_a_comic_leaves_the_others()
    {
        var cache = Cache(1000);
        Add(cache, Comic("a.cbz"), 0);
        Add(cache, Comic("b.cbz"), 0);

        cache.Remove("a.cbz");
        cache.Remove("never kept.cbz");

        cache.Contains(Comic("a.cbz"), 0, 480).Should().BeFalse();
        cache.Contains(Comic("b.cbz"), 0, 480).Should().BeTrue();
    }

    [Fact]
    public void A_folder_it_did_not_fill_is_left_alone()
    {
        File.WriteAllText(Path.Combine(_folder, "other.txt"), new string('x', 500));
        var cache = Cache(100);

        for (var i = 0; i < 3; i++) Add(cache, Comic($"{i}.cbz"), 0);

        File.Exists(Path.Combine(_folder, "other.txt")).Should().BeTrue();
    }
}
