using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Vora.Application.BookDownloads;
using Vora.Application.Books.Files;
using Vora.Application.Books.Reading;
using Vora.Application.Email;
using Vora.Application.Media;
using Vora.Application.ReaderApps;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.BookDownloads;

public sealed class BookDownloadManagerTests : IDisposable
{
    private readonly IReaderAppRepository _files = Substitute.For<IReaderAppRepository>();
    private readonly IEbookShelf _shelf = Substitute.For<IEbookShelf>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly IEmailService _email = Substitute.For<IEmailService>();
    private readonly ServerSetting _server = new() { EmailEnabled = true, SmtpHost = "mail.example.test", SmtpFromAddress = "vora@example.test", ServerName = "Home" };
    private readonly UserProfile _profile = new() { Id = Guid.NewGuid(), Name = "Sam", EReaderAddress = "sam@kindle.test" };
    private readonly string _folder = Directory.CreateTempSubdirectory("vora-downloads").FullName;
    private readonly Guid _item = Guid.NewGuid();
    private readonly BookDownloadManager _manager;

    public BookDownloadManagerTests()
    {
        _settings.GetSettingsAsync().Returns(_server);
        _users.GetProfileByIdAsync(_profile.Id).Returns(_profile);
        _email.SendImmediateAsync(default!, Token).ReturnsForAnyArgs(EmailSendResult.Sent(Guid.NewGuid()));
        _manager = new BookDownloadManager(_files, _shelf, _users, _settings, _email, Options.Create(new StoragePathsOptions()), NullLogger<BookDownloadManager>.Instance);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ReaderAppItemFile Put(string container, long length = 4)
    {
        var path = Path.Combine(_folder, $"The Lighthouse.{container}");
        using (var file = File.Create(path)) file.SetLength(length);
        var found = new ReaderAppItemFile(Guid.NewGuid(), path, container, length);
        _files.GetFilesAsync(_item, MediaAccessFilter.Everything, Arg.Any<CancellationToken>()).Returns(new ReaderAppItemFiles("The Lighthouse", [found]));
        _files.GetFileAsync(_item, found.Id, MediaAccessFilter.Everything, Arg.Any<CancellationToken>()).Returns(found);
        return found;
    }

    private Task<string?> SendAsync(ReaderAppItemFile file) => _manager.SendAsync(_profile.Id, _item, file.Id, MediaAccessFilter.Everything, Token);

    [Theory]
    [InlineData("epub", false, true)]
    [InlineData("pdf", false, true)]
    [InlineData("azw3", true, true)]
    [InlineData("mobi", true, true)]
    [InlineData("cbz", false, false)]
    public async Task Each_file_says_what_can_be_done_with_it(string container, bool hasEpubCopy, bool canSend)
    {
        Put(container);

        var found = await _manager.DescribeAsync(_profile.Id, _item, MediaAccessFilter.Everything, Token);

        found!.Files.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Format = container, HasEpubCopy = hasEpubCopy, CanSend = canSend });
        found.EReader.Should().BeEquivalentTo(new { IsEmailReady = true, Address = "sam@kindle.test", SentFrom = "vora@example.test" });
    }

    [Fact]
    public async Task A_kindle_book_is_sent_as_an_EPUB_named_after_the_book()
    {
        var file = Put("azw3");
        var copy = Path.Combine(_folder, "0123.epub");
        await File.WriteAllTextAsync(copy, "book", Token);
        _shelf.FindEpub(file.Path, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(copy);

        (await SendAsync(file)).Should().BeNull();

        await _email.Received(1).SendImmediateAsync(
            Arg.Is<EmailMessage>(m => m.TemplateKey == EmailTemplateKey.BookDelivery
                && m.ToAddress == "sam@kindle.test"
                && m.Attachment == new EmailAttachment(copy, "The Lighthouse.epub", "application/epub+zip")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Nothing_is_sent_that_could_not_arrive()
    {
        (await SendAsync(Put("cbz"))).Should().Be(BookDownloadManager.NotSendable);
        (await SendAsync(Put("epub", BookDownloadManager.LargestToSend + 1))).Should().Be(BookDownloadManager.TooLarge);

        var book = Put("epub");
        File.Delete(book.Path);
        (await SendAsync(book)).Should().Be(BookDownloadManager.FileIsGone);

        _profile.EReaderAddress = null;
        (await SendAsync(Put("epub"))).Should().Be(BookDownloadManager.NoAddress);
        _server.EmailEnabled = false;
        (await SendAsync(Put("epub"))).Should().Be(BookDownloadManager.NoEmail);

        await _email.DidNotReceiveWithAnyArgs().SendImmediateAsync(default!, Token);
    }

    [Fact]
    public async Task A_refused_email_is_reported()
    {
        _email.SendImmediateAsync(default!, Token).ReturnsForAnyArgs(EmailSendResult.Failed("552 too big"));

        (await SendAsync(Put("epub"))).Should().Be(BookDownloadManager.NotSent);
    }

    [Fact]
    public async Task A_protected_book_has_no_EPUB_copy_and_says_why()
    {
        var file = Put("azw3");
        _shelf.FindEpub(default!, default!, Token).ReturnsForAnyArgs(_ => throw new BookFileException(BookFileProblem.Protected, "It is copy protected."));

        var found = await _manager.FindAsync(_item, file.Id, asEpub: true, MediaAccessFilter.Everything, Token);

        found.Should().Be(new BookDownloadResult(null, "It is copy protected."));
    }

    [Theory]
    [InlineData(" sam@kindle.test ", "sam@kindle.test")]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public async Task An_address_is_saved_trimmed_or_taken_away(string? typed, string? saved)
    {
        _profile.EReaderAddress = "old@kindle.test";

        (await _manager.SaveEReaderAsync(_profile.Id, typed)).Should().BeNull();

        _profile.EReaderAddress.Should().Be(saved);
        await _users.Received(1).UpdateProfileAsync(_profile);
    }

    [Theory]
    [InlineData("sam")]
    [InlineData("sam@kindle")]
    [InlineData("Sam <sam@kindle.test>")]
    [InlineData("a@kindle.test, b@kindle.test")]
    [InlineData("sam@kindle.test\r\nBcc: b@kindle.test")]
    public async Task Anything_but_one_plain_address_is_refused(string typed)
    {
        (await _manager.SaveEReaderAsync(_profile.Id, typed)).Should().Be(BookDownloadManager.BadAddress);

        await _users.DidNotReceiveWithAnyArgs().UpdateProfileAsync(default!);
    }
}
