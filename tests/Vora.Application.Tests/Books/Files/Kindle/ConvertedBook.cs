using System.Text;
using System.Xml.Linq;
using Vora.Application.Books.Files;
using Vora.Application.Books.Files.Epub;
using Vora.Application.Books.Files.Kindle;

namespace Vora.Application.Tests.Books.Files.Kindle;

internal static class ConvertedBook
{
    public static byte[] Bytes(byte[] kindle)
    {
        using var file = KindleFile.Open(new MemoryStream(kindle));
        using var output = new MemoryStream();
        file.ConvertToEpub(output, TestContext.Current.CancellationToken);
        return output.ToArray();
    }

    public static EpubFile Of(KindleBuilder builder) => Of(builder.Build());

    public static EpubFile Of(byte[] kindle) => EpubFile.Open(new MemoryStream(Bytes(kindle)));

    public static string Page(this EpubFile epub, string name) => Encoding.UTF8.GetString(epub.ReadResource("EPUB/" + name));

    public static List<string> DeadLinks(this EpubFile epub)
    {
        var pages = epub.Book.Resources.Where(resource => resource.MediaType == "application/xhtml+xml")
            .ToDictionary(resource => resource.Path, resource => XDocument.Parse(WithoutDoctype(Encoding.UTF8.GetString(epub.ReadResource(resource.Path)))));
        var dead = new List<string>();
        foreach (var (path, page) in pages)
        {
            foreach (var link in page.Descendants().Attributes().Where(attribute => attribute.Name.LocalName is "href" or "src"))
            {
                if (EpubPath.IsRemote(link.Value)) continue;
                var target = link.Value.StartsWith('#') ? path : EpubPath.Resolve(EpubPath.Folder(path), link.Value);
                var fragment = EpubPath.Fragment(link.Value);
                if (target is null || !epub.Contains(target)
                    || fragment is not null && !pages[target].Descendants().Attributes("id").Any(id => id.Value == fragment)) dead.Add(link.Value);
            }
        }
        return dead;
    }

    public static BookFileProblem ProblemOf(Action action) => action.Should().Throw<BookFileException>().Which.Problem;

    private static string WithoutDoctype(string page) => page.Replace("<!DOCTYPE html >", "").Replace("<!DOCTYPE html>", "");
}
