using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Vora.Application.Iptv;
using Vora.Application.Users.AccessHours;

namespace Vora.Infrastructure.Iptv;

public class DataProtectionPassthroughTokenProtector : IIptvPassthroughTokenProtector
{
    public const string Purpose = "Vora.Iptv.PassthroughToken.v1";

    private const char ViewerMark = '@';
    private const int ViewerLength = 33;

    private readonly ITimeLimitedDataProtector _protector;
    private readonly ILinkViewer? _viewer;

    public DataProtectionPassthroughTokenProtector(IDataProtectionProvider provider, ILinkViewer? viewer = null)
    {
        _viewer = viewer;
        _protector = provider.CreateProtector(Purpose).ToTimeLimitedDataProtector();
    }

    public string Protect(string payload, DateTimeOffset expiresAt) =>
        _protector.Protect(_viewer?.ProfileId is { } profileId ? $"{ViewerMark}{profileId:N}{payload}" : payload, expiresAt);

    public bool TryUnprotect(string token, out string payload)
    {
        payload = string.Empty;
        if (string.IsNullOrWhiteSpace(token)) return false;

        try
        {
            var content = _protector.Unprotect(token);
            if (content.StartsWith(ViewerMark))
            {
                if (content.Length < ViewerLength || !Guid.TryParseExact(content[1..ViewerLength], "N", out var profileId)) return false;
                if (_viewer?.Admits(profileId) == false) return false;
                content = content[ViewerLength..];
            }
            payload = content;
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
