using System.Text.RegularExpressions;
using Vora.Application.Books.Files.Epub;

namespace Vora.Application.Books.Reading;

internal sealed partial class EbookAddresses
{
    private readonly Dictionary<string, EbookKind> _kinds;
    private readonly Dictionary<string, string> _names;

    public EbookAddresses(IEnumerable<EpubResource> resources)
    {
        _kinds = new Dictionary<string, EbookKind>(StringComparer.Ordinal);
        _names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var resource in resources)
        {
            _kinds.TryAdd(resource.Path, EbookKinds.Of(resource.MediaType));
            _names.TryAdd(resource.Path, resource.Path);
        }
    }

    public static string Escape(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    public static string Href(string path, string? fragment = null) =>
        "content/" + Escape(path) + (fragment is null ? "" : "#" + Uri.EscapeDataString(fragment));

    public static bool IsOutside(string address)
    {
        var plain = Plain(address).Replace('\\', '/');
        return plain.StartsWith("//", StringComparison.Ordinal) || Scheme().IsMatch(plain);
    }

    public static string? WebAddress(string address) =>
        Uri.TryCreate(Plain(address), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? uri.AbsoluteUri
            : null;

    public static bool IsInlinePicture(string address) => InlinePicture().IsMatch(address.Trim());

    public static bool IsInlineFont(string address) => InlineFont().IsMatch(address.Trim());

    public string? Local(string from, string address, Func<EbookKind, bool> isWanted)
    {
        var plain = Plain(address);
        if (plain.Length == 0 || IsOutside(plain)) return null;
        var fragment = EpubPath.Fragment(plain);
        var suffix = fragment is null ? "" : "#" + Uri.EscapeDataString(fragment);
        if (plain.StartsWith('#')) return suffix.Length == 0 ? null : suffix;

        var folder = EpubPath.Folder(from);
        if (EpubPath.Resolve(folder, plain) is not { } resolved || Find(resolved) is not { } target || !isWanted(_kinds[target])) return null;
        return Relative(folder, target) + suffix;
    }

    public string? Find(string path) => _kinds.ContainsKey(path) ? path : _names.GetValueOrDefault(path);

    private static string Relative(string folder, string target)
    {
        var from = folder.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var to = target.Split('/');
        var shared = 0;
        while (shared < from.Length && shared < to.Length - 1 && from[shared] == to[shared]) shared++;
        return string.Concat(Enumerable.Repeat("../", from.Length - shared)) + string.Join('/', to.Skip(shared).Select(Uri.EscapeDataString));
    }

    private static string Plain(string address) =>
        new string(address.Where(character => character is not ('\t' or '\r' or '\n')).ToArray()).Trim().Trim(Enumerable.Range(0, 33).Select(code => (char)code).ToArray());

    [GeneratedRegex("^[a-z][a-z0-9+.-]*:", RegexOptions.IgnoreCase)]
    private static partial Regex Scheme();

    [GeneratedRegex(@"^data:image/(?:png|jpe?g|gif|webp);base64,[A-Za-z0-9+/=\s]*$", RegexOptions.IgnoreCase)]
    private static partial Regex InlinePicture();

    [GeneratedRegex(@"^data:(?:font/|application/(?:x-)?font|application/vnd\.ms-opentype)[a-z0-9.+-]*(?:;charset=[a-z0-9-]+)?;base64,[A-Za-z0-9+/=\s]*$", RegexOptions.IgnoreCase)]
    private static partial Regex InlineFont();
}
