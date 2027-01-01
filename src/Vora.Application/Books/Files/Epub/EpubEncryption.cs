using System.Collections.Frozen;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Vora.Application.Books.Files.Epub;

internal enum FontObfuscation
{
    Idpf,
    Adobe
}

internal sealed record EpubEncryption(BookProtection Protection, FrozenDictionary<string, FontObfuscation> ObfuscatedFonts)
{
    private const string EncryptionFile = "META-INF/encryption.xml";
    private const string IdpfAlgorithm = "http://www.idpf.org/2008/embedding";
    private const string AdobeAlgorithm = "http://ns.adobe.com/pdf/enc#RC";

    public static EpubEncryption None { get; } = new(BookProtection.None, FrozenDictionary<string, FontObfuscation>.Empty);

    public static EpubEncryption Read(BookArchive archive)
    {
        if (archive.HasPasswordProtectedEntries) return None with { Protection = BookProtection.Password };
        if (!archive.Contains(EncryptionFile)) return None;

        var fonts = new Dictionary<string, FontObfuscation>(StringComparer.Ordinal);
        var isProtected = false;
        try
        {
            var document = BookXml.Load(archive.ReadBytes(EncryptionFile, archive.Limits.MaxXmlBytes), archive.Limits, EncryptionFile);
            foreach (var data in document.DescendantsNamed("EncryptedData"))
            {
                var algorithm = data.ElementsNamed("EncryptionMethod").Select(method => method.Attr("Algorithm")).FirstOrDefault();
                var resource = data.DescendantsNamed("CipherReference").Select(reference => reference.Attr("URI")).FirstOrDefault();
                FontObfuscation? obfuscation = algorithm switch
                {
                    IdpfAlgorithm => FontObfuscation.Idpf,
                    AdobeAlgorithm => FontObfuscation.Adobe,
                    _ => null
                };

                if (obfuscation is null)
                {
                    isProtected = true;
                }
                else if (EpubPath.Resolve("", resource) is { } path)
                {
                    fonts[archive.ActualName(path) ?? path] = obfuscation.Value;
                }
            }
        }
        catch (BookFileException)
        {
            return None with { Protection = BookProtection.Unknown };
        }

        return new EpubEncryption(isProtected ? Kind(archive) : BookProtection.None, fonts.ToFrozenDictionary(StringComparer.Ordinal));
    }

    public static byte[] Restore(byte[] content, FontObfuscation obfuscation, IEnumerable<string> identifiers)
    {
        if (IsFont(content)) return content;

        byte[]? first = null;
        foreach (var identifier in identifiers)
        {
            if (Key(obfuscation, identifier) is not { } key) continue;
            var restored = Unscramble(content, key, obfuscation == FontObfuscation.Idpf ? 1040 : 1024);
            if (IsFont(restored)) return restored;
            first ??= restored;
        }
        return first ?? content;
    }

    private static BookProtection Kind(BookArchive archive)
    {
        if (archive.Contains("META-INF/license.lcpl")) return BookProtection.ReadiumLcp;
        if (archive.Contains("META-INF/sinf.xml")) return BookProtection.AppleFairPlay;
        if (archive.Contains("META-INF/rights.xml")
            && archive.ReadBytes("META-INF/rights.xml", archive.Limits.MaxXmlBytes).AsSpan().IndexOf("http://ns.adobe.com/adept"u8) >= 0)
        {
            return BookProtection.AdobeAdept;
        }
        return BookProtection.Unknown;
    }

    private static byte[]? Key(FontObfuscation obfuscation, string identifier)
    {
        if (obfuscation == FontObfuscation.Idpf)
        {
            var text = new string(identifier.Where(character => character is not (' ' or '\t' or '\r' or '\n')).ToArray());
            return SHA1.HashData(Encoding.UTF8.GetBytes(text));
        }

        var digits = identifier[(identifier.LastIndexOf(':') + 1)..].Replace("-", "").Trim();
        if (digits.Length != 32) return null;
        var key = new byte[16];
        for (var index = 0; index < key.Length; index++)
        {
            if (!byte.TryParse(digits.AsSpan(index * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out key[index])) return null;
        }
        return key;
    }

    private static byte[] Unscramble(byte[] content, byte[] key, int length)
    {
        var restored = content.ToArray();
        for (var index = 0; index < Math.Min(length, restored.Length); index++)
        {
            restored[index] ^= key[index % key.Length];
        }
        return restored;
    }

    private static bool IsFont(ReadOnlySpan<byte> content) =>
        content.StartsWith((ReadOnlySpan<byte>)[0, 1, 0, 0])
        || content.StartsWith("OTTO"u8)
        || content.StartsWith("true"u8)
        || content.StartsWith("ttcf"u8)
        || content.StartsWith("wOFF"u8)
        || content.StartsWith("wOF2"u8);
}
