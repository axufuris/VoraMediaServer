using System.Net;
using System.Net.Sockets;
using System.Text;
using MimeKit;
using NSubstitute;
using Vora.Application.Email;
using Vora.Application.Settings;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Email;

namespace Vora.Infrastructure.Tests.Email;

public class SmtpAttachmentTests
{
    [Fact]
    public async Task A_book_arrives_as_an_attachment_byte_for_byte()
    {
        var token = TestContext.Current.CancellationToken;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var received = ReceiveAsync(listener, token);
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(new ServerSetting
        {
            SmtpHost = "127.0.0.1",
            SmtpPort = ((IPEndPoint)listener.LocalEndpoint).Port,
            SmtpUseStartTls = false,
            SmtpUseImplicitSsl = false,
            SmtpFromAddress = "vora@example.test"
        });
        var path = Path.GetTempFileName();
        var book = Enumerable.Range(0, 5000).Select(i => (byte)(i * 7)).ToArray();
        try
        {
            await File.WriteAllBytesAsync(path, book, token);

            await new SmtpEmailTransport(settings, Substitute.For<IEmailSecretProtector>()).SendAsync(new QueuedEmail
            {
                LogId = Guid.NewGuid(),
                TemplateKey = EmailTemplateKey.BookDelivery,
                ToAddress = "sam@kindle.test",
                Subject = "Émile",
                HtmlBody = "<p>Attached</p>",
                TextBody = "Attached",
                Attachment = new EmailAttachment(path, "Émile.epub", "application/epub+zip")
            }, token);
        }
        finally
        {
            File.Delete(path);
        }

        var message = await received;
        var attachment = message.Attachments.Should().ContainSingle().Which.Should().BeOfType<MimePart>().Subject;
        attachment.FileName.Should().Be("Émile.epub");
        attachment.ContentType.MimeType.Should().Be("application/epub+zip");
        using var content = new MemoryStream();
        var body = attachment.Content ?? throw new InvalidOperationException("The attachment is empty.");
        await body.DecodeToAsync(content, token);
        content.ToArray().Should().Equal(book);
    }

    private static async Task<MimeMessage> ReceiveAsync(TcpListener listener, CancellationToken token)
    {
        using var client = await listener.AcceptTcpClientAsync(token);
        using var reader = new StreamReader(client.GetStream(), Encoding.Latin1);
        await using var writer = new StreamWriter(client.GetStream(), Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
        await writer.WriteLineAsync("220 ready");
        var message = new StringBuilder();
        while (await reader.ReadLineAsync(token) is { } line)
        {
            if (line == "DATA")
            {
                await writer.WriteLineAsync("354 go on");
                while (await reader.ReadLineAsync(token) is { } text && text != ".") message.Append(text.StartsWith('.') ? text[1..] : text).Append("\r\n");
            }
            await writer.WriteLineAsync(line == "QUIT" ? "221 bye" : "250 ok");
            if (line == "QUIT") break;
        }
        using var content = new MemoryStream(Encoding.Latin1.GetBytes(message.ToString()));
        return await MimeMessage.LoadAsync(content, token);
    }
}
