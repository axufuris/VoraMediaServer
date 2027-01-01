using Vora.Domain.Enums;

namespace Vora.Application.Email;

public sealed record EmailAttachment(string Path, string FileName, string MediaType);

public class EmailMessage
{
    public required EmailTemplateKey TemplateKey { get; init; }
    public required string ToAddress { get; init; }
    public string? ToDisplayName { get; init; }
    public IReadOnlyDictionary<string, string> Variables { get; init; } = new Dictionary<string, string>();
    public EmailAttachment? Attachment { get; init; }
}
