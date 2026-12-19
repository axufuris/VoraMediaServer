using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Plugins;

namespace Vora.Api.Tests;

public class SymlinkedFileServingTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("vora-symlink-serve-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private (string Target, string Link) LinkedRelease(int bytes)
    {
        var target = Path.Combine(_dir, "release.mp4.mkv");
        File.WriteAllBytes(target, Enumerable.Range(0, bytes).Select(i => (byte)(i % 251)).ToArray());
        var link = Path.Combine(_dir, "Show - S05E05 - Guests SDTV.mp4");
        File.CreateSymbolicLink(link, target);
        return (target, link);
    }

    private static async Task<(int Status, byte[] Body)> ServeAsync(string path, string? range)
    {
        var services = new ServiceCollection().AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance).BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = HttpMethods.Get;
        if (range != null) context.Request.Headers.Range = range;
        using var body = new MemoryStream();
        context.Response.Body = body;

        await Results.File(path, enableRangeProcessing: true).ExecuteAsync(context);

        return (context.Response.StatusCode, body.ToArray());
    }

    [Fact]
    public async Task A_symlinked_file_is_served_whole_through_its_final_path()
    {
        if (OperatingSystem.IsWindows()) return;
        var (target, link) = LinkedRelease(100_000);

        var (status, body) = await ServeAsync(SymbolicLinks.FinalPath(link), null);

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(File.ReadAllBytes(target), body);
    }

    [Fact]
    public async Task A_byte_range_of_a_symlinked_file_is_served_through_its_final_path()
    {
        if (OperatingSystem.IsWindows()) return;
        var (target, link) = LinkedRelease(100_000);

        var (status, body) = await ServeAsync(SymbolicLinks.FinalPath(link), "bytes=50000-50999");

        Assert.Equal(StatusCodes.Status206PartialContent, status);
        Assert.Equal((File.ReadAllBytes(target)).Skip(50_000).Take(1000).ToArray(), body);
    }

    [Fact]
    public async Task Serving_the_symlink_itself_fails_because_its_length_is_the_link_path()
    {
        if (OperatingSystem.IsWindows()) return;
        var (_, link) = LinkedRelease(100_000);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ServeAsync(link, "bytes=0-"));
    }

    [Fact]
    public void FinalPath_keeps_a_plain_file_a_dangling_link_and_a_missing_path()
    {
        if (OperatingSystem.IsWindows()) return;
        var plain = Path.Combine(_dir, "plain.mkv");
        File.WriteAllBytes(plain, new byte[10]);
        var dangling = Path.Combine(_dir, "gone.mkv");
        File.CreateSymbolicLink(dangling, Path.Combine(_dir, "nowhere.mkv"));
        var missing = Path.Combine(_dir, "missing.mkv");

        Assert.Equal(plain, SymbolicLinks.FinalPath(plain));
        Assert.Equal(dangling, SymbolicLinks.FinalPath(dangling));
        Assert.Equal(missing, SymbolicLinks.FinalPath(missing));
    }

    [Fact]
    public void FinalPath_follows_a_chain_of_links_to_the_file()
    {
        if (OperatingSystem.IsWindows()) return;
        var (target, link) = LinkedRelease(10);
        var outer = Path.Combine(_dir, "outer.mp4");
        File.CreateSymbolicLink(outer, link);

        Assert.Equal(target, SymbolicLinks.FinalPath(outer));
    }
}
