using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Books.Scanning;
using Vora.Application.Settings;

namespace Vora.Application.Tests.Books.Scanning;

public sealed class BookCoverStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vora-covers-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void The_same_cover_saved_by_many_files_at_once_is_kept_once_for_all_of_them()
    {
        var store = new BookCoverStore(Options.Create(new StoragePathsOptions { CustomArtwork = _folder }), NullLogger<BookCoverStore>.Instance);

        for (var round = 0; round < 40; round++)
        {
            var picture = new byte[50_000];
            picture[0] = (byte)round;
            var saved = new string?[8];
            Parallel.For(0, saved.Length, new ParallelOptions { MaxDegreeOfParallelism = saved.Length }, i => saved[i] = store.Save(picture, ".jpg", $"book {i}"));

            saved.Should().OnlyContain(address => address != null && address == saved[0]);
        }

        Directory.GetFiles(_folder).Should().HaveCount(40).And.OnlyContain(file => file.EndsWith(".jpg"));
    }
}
