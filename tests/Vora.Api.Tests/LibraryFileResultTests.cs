using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Api.Endpoints;

namespace Vora.Api.Tests;

public class LibraryFileResultTests : IDisposable
{
    private const string NeedsLinks = "A symbolic link on Windows needs Developer Mode or an elevated process.";
    private readonly string _dir = Directory.CreateTempSubdirectory("vora-library-file-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private (byte[] Bytes, string Link) LinkedRelease()
    {
        var bytes = Enumerable.Range(0, 100_000).Select(i => (byte)(i % 251)).ToArray();
        var target = Path.Combine(_dir, "release.mp4.mkv");
        File.WriteAllBytes(target, bytes);
        var link = Path.Combine(_dir, "Show - S05E05 - Guests SDTV.mp4");
        File.CreateSymbolicLink(link, target);
        return (bytes, link);
    }

    private static async Task<HttpContext> ServeAsync(string path, string? range)
    {
        var services = new ServiceCollection().AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance).BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = HttpMethods.Get;
        if (range != null) context.Request.Headers.Range = range;
        context.Response.Body = new MemoryStream();

        await LibraryFileResult.For(path, "video/mp4").ExecuteAsync(context);

        return context;
    }

    private static byte[] Body(HttpContext context) => ((MemoryStream)context.Response.Body).ToArray();

    [Fact]
    public async Task A_symlinked_file_is_served_whole_from_its_target()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NeedsLinks);
        var (bytes, link) = LinkedRelease();

        var context = await ServeAsync(link, null);

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.Equal("video/mp4", context.Response.ContentType);
        Assert.Equal(bytes, Body(context));
    }

    [Fact]
    public async Task A_byte_range_of_a_symlinked_file_is_served_from_its_target()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NeedsLinks);
        var (bytes, link) = LinkedRelease();

        var context = await ServeAsync(link, "bytes=50000-50999");

        Assert.Equal(StatusCodes.Status206PartialContent, context.Response.StatusCode);
        Assert.Equal(bytes.Skip(50_000).Take(1000).ToArray(), Body(context));
    }

    [Fact]
    public async Task A_range_to_the_end_of_a_symlinked_file_is_served()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), NeedsLinks);
        var (bytes, link) = LinkedRelease();

        var context = await ServeAsync(link, "bytes=0-");

        Assert.Equal(StatusCodes.Status206PartialContent, context.Response.StatusCode);
        Assert.Equal(bytes, Body(context));
    }
}
