using System.Xml.Linq;

namespace Vora.Application.Books.Files.Epub;

public sealed class EpubFile : IDisposable
{
    private const string ContainerFile = "META-INF/container.xml";

    private readonly BookArchive _archive;
    private readonly EpubEncryption _encryption;
    private readonly IReadOnlyList<string> _keyIdentifiers;

    private EpubFile(BookArchive archive, EpubEncryption encryption, EpubBook book, IReadOnlyList<string> keyIdentifiers)
    {
        _archive = archive;
        _encryption = encryption;
        _keyIdentifiers = keyIdentifiers;
        Book = book;
    }

    public EpubBook Book { get; }

    public BookProtection Protection => _encryption.Protection;

    public static EpubFile Open(string path, BookArchiveLimits? limits = null) => Open(BookArchive.Open(path, limits));

    public static EpubFile Open(Stream stream, BookArchiveLimits? limits = null) => Open(BookArchive.Open(stream, limits));

    private static EpubFile Open(BookArchive archive)
    {
        try
        {
            var encryption = EpubEncryption.Read(archive);
            if (encryption.Protection == BookProtection.Password)
            {
                throw new BookFileException(BookFileProblem.Protected, "The book's archive needs a password.");
            }

            var packagePath = FindPackage(archive);
            var package = LoadXml(archive, packagePath);
            return new EpubFile(archive, encryption, new EpubPackageReader(archive, packagePath, package).Read(), KeyIdentifiers(package));
        }
        catch
        {
            archive.Dispose();
            throw;
        }
    }

    public bool Contains(string path) => _archive.Contains(path);

    public byte[] ReadResource(string path)
    {
        RefuseProtected();
        var content = _archive.ReadBytes(path);
        return _archive.ActualName(path) is { } name && _encryption.ObfuscatedFonts.TryGetValue(name, out var obfuscation)
            ? EpubEncryption.Restore(content, obfuscation, _keyIdentifiers)
            : content;
    }

    public Stream OpenResource(string path)
    {
        RefuseProtected();
        return _archive.ActualName(path) is { } name && _encryption.ObfuscatedFonts.ContainsKey(name)
            ? new MemoryStream(ReadResource(path), writable: false)
            : _archive.OpenRead(path);
    }

    public BookImage? ReadCover()
    {
        if (Protection != BookProtection.None || Book.CoverPath is null) return null;
        try
        {
            return BookImage.Read(ReadResource(Book.CoverPath), _archive.Limits);
        }
        catch (BookFileException)
        {
            return null;
        }
    }

    public void Dispose() => _archive.Dispose();

    private void RefuseProtected()
    {
        if (Protection == BookProtection.None) return;
        throw new BookFileException(BookFileProblem.Protected, "The book is protected, so its pages can't be read.");
    }

    internal static XDocument LoadXml(BookArchive archive, string path) =>
        BookXml.Load(archive.ReadBytes(path, archive.Limits.MaxXmlBytes), archive.Limits, path);

    private static string FindPackage(BookArchive archive)
    {
        if (archive.Contains(ContainerFile))
        {
            try
            {
                var listed = LoadXml(archive, ContainerFile).DescendantsNamed("rootfile")
                    .Select(rootFile => EpubPath.Resolve("", rootFile.Attr("full-path")))
                    .OfType<string>()
                    .FirstOrDefault(archive.Contains);
                if (listed is not null) return archive.ActualName(listed) ?? listed;
            }
            catch (BookFileException ex) when (ex.Problem == BookFileProblem.Damaged)
            {
            }
        }

        return archive.Entries
            .Select(entry => entry.Name)
            .Where(name => name.EndsWith(".opf", StringComparison.OrdinalIgnoreCase))
            .MinBy(name => name.Length)
            ?? throw new BookFileException(BookFileProblem.NotABook, "The archive has no EPUB package file, so it isn't a book.");
    }

    private static List<string> KeyIdentifiers(XDocument package)
    {
        var uniqueId = package.Root?.Attr("unique-identifier");
        return package.DescendantsNamed("identifier")
            .OrderByDescending(identifier => uniqueId is not null && identifier.Attr("id") == uniqueId)
            .Select(identifier => identifier.Value.Trim())
            .Where(value => value.Length > 0)
            .ToList();
    }
}
