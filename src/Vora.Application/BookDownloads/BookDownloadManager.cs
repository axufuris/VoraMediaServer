using System.Net.Mail;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vora.Application.Books.Files;
using Vora.Application.Books.Reading;
using Vora.Application.Email;
using Vora.Application.Media;
using Vora.Application.ReaderApps;
using Vora.Application.ReaderApps.Opds;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;

namespace Vora.Application.BookDownloads;

public sealed record BookDownload(string Path, string FileName, string MediaType);

public sealed record BookDownloadResult(BookDownload? File, string? WhyNot);

public interface IBookDownloadManager
{
    Task<BookDownloadsVM?> DescribeAsync(Guid profileId, Guid itemId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<BookDownloadResult?> FindAsync(Guid itemId, Guid fileId, bool asEpub, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<string?> SendAsync(Guid profileId, Guid itemId, Guid fileId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<EReaderVM> GetEReaderAsync(Guid profileId);
    Task<string?> SaveEReaderAsync(Guid profileId, string? address);
}

public sealed class BookDownloadManager(
    IReaderAppRepository files,
    IEbookShelf shelf,
    IUserRepository users,
    ISystemSettingsRepository settings,
    IEmailService email,
    IOptions<StoragePathsOptions> paths,
    ILogger<BookDownloadManager> logger) : IBookDownloadManager
{
    public const long LargestToSend = 50L * 1024 * 1024;
    public const string FileIsGone = "The file can't be found. It may have been moved or its drive may be offline.";
    public const string NoAddress = "Save your e-reader's email address first.";
    public const string NoEmail = "This server isn't set up to send email.";
    public const string NotSendable = "E-readers take EPUB and PDF files by email, and this file is neither.";
    public const string TooLarge = "This file is larger than 50 MB, which is more than an e-reader takes by email. Save the file instead.";
    public const string NotSent = "The email couldn't be sent. Your email provider may not allow files this large. An admin can see the reason in the email delivery log.";
    public const string BadAddress = "Enter a full email address, such as name@kindle.com.";

    private const int LongestAddress = 254;
    private const string Epub = "epub";
    private const string Pdf = "pdf";

    public async Task<BookDownloadsVM?> DescribeAsync(Guid profileId, Guid itemId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (await files.GetFilesAsync(itemId, access, cancellationToken) is not { } item) return null;
        return new BookDownloadsVM
        {
            Title = item.Title,
            EReader = await GetEReaderAsync(profileId),
            Files = item.Files.Where(file => OpdsMediaTypes.Of(file.Container) != null).Select(file => new BookDownloadFileVM
            {
                Id = file.Id,
                Format = file.Container,
                SizeBytes = file.SizeBytes,
                HasEpubCopy = IsKindle(file),
                CanSend = (IsKindle(file) || file.Container is Epub or Pdf) && file.SizeBytes <= LargestToSend
            }).ToList()
        };
    }

    public async Task<BookDownloadResult?> FindAsync(Guid itemId, Guid fileId, bool asEpub, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (await files.GetFileAsync(itemId, fileId, access, cancellationToken) is not { } file || OpdsMediaTypes.Of(file.Container) is not { } type) return null;
        if (asEpub && file.Container != Epub && !IsKindle(file)) return null;
        if (!File.Exists(file.Path)) return new BookDownloadResult(null, FileIsGone);

        var name = Path.GetFileName(file.Path);
        if (!asEpub || file.Container == Epub) return new BookDownloadResult(new BookDownload(file.Path, name, type), null);
        try
        {
            var copy = await Task.Run(() => shelf.FindEpub(file.Path, StorageRoots.ConvertedBooks(paths.Value), cancellationToken), cancellationToken);
            return new BookDownloadResult(new BookDownload(copy, Path.ChangeExtension(name, ".epub"), OpdsMediaTypes.Of(Epub) ?? type), null);
        }
        catch (BookFileException ex)
        {
            logger.LogWarning("Could not make an EPUB of {FilePath}: {Reason}", file.Path, ex.Message);
            return new BookDownloadResult(null, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not make an EPUB of {FilePath}", file.Path);
            return new BookDownloadResult(null, EbookOpener.CouldNotBeRead);
        }
    }

    public async Task<string?> SendAsync(Guid profileId, Guid itemId, Guid fileId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var reader = await GetEReaderAsync(profileId);
        if (!reader.IsEmailReady) return NoEmail;
        if (reader.Address is not { } address) return NoAddress;
        if (await files.GetFilesAsync(itemId, access, cancellationToken) is not { } item || item.Files.FirstOrDefault(f => f.Id == fileId) is not { } file) return FileIsGone;
        if (file.Container != Pdf && file.Container != Epub && !IsKindle(file)) return NotSendable;

        var found = await FindAsync(itemId, fileId, file.Container != Pdf, access, cancellationToken);
        if (found?.File is not { } attachment) return found?.WhyNot ?? FileIsGone;
        if (new FileInfo(attachment.Path).Length > LargestToSend) return TooLarge;

        var server = await settings.GetSettingsAsync();
        var sent = await email.SendImmediateAsync(new EmailMessage
        {
            TemplateKey = EmailTemplateKey.BookDelivery,
            ToAddress = address,
            Variables = new Dictionary<string, string>
            {
                [EmailTemplateVariables.MediaTitle] = item.Title,
                [EmailTemplateVariables.ServerName] = server.ServerName
            },
            Attachment = new EmailAttachment(attachment.Path, attachment.FileName, attachment.MediaType)
        }, CancellationToken.None);
        return sent.Outcome == EmailSendOutcome.Sent ? null : NotSent;
    }

    public async Task<EReaderVM> GetEReaderAsync(Guid profileId)
    {
        var server = await settings.GetSettingsAsync();
        var isReady = IsReady(server);
        return new EReaderVM
        {
            IsEmailReady = isReady,
            SentFrom = isReady ? server.SmtpFromAddress : null,
            Address = (await users.GetProfileByIdAsync(profileId))?.EReaderAddress
        };
    }

    public async Task<string?> SaveEReaderAsync(Guid profileId, string? address)
    {
        var wanted = string.IsNullOrWhiteSpace(address) ? null : address.Trim();
        if (wanted != null && !IsAddress(wanted)) return BadAddress;
        if (await users.GetProfileByIdAsync(profileId) is not { } profile) return BadAddress;
        profile.EReaderAddress = wanted;
        await users.UpdateProfileAsync(profile);
        return null;
    }

    private static bool IsKindle(ReaderAppItemFile file) => file.Container is "mobi" or "azw3";

    private static bool IsReady(ServerSetting server) =>
        server.EmailEnabled && !string.IsNullOrWhiteSpace(server.SmtpHost) && !string.IsNullOrWhiteSpace(server.SmtpFromAddress);

    private static bool IsAddress(string text) =>
        text.Length <= LongestAddress
        && MailAddress.TryCreate(text, out var parsed)
        && parsed.Address == text
        && parsed.Host.Contains('.');
}
