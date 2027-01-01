using System.Formats.Tar;
using System.IO.Compression;
using System.Text;

namespace Vora.Application.Tests.Comics;

internal static class TestComics
{
    public static readonly byte[] SolidSevenZip = Convert.FromBase64String("N3q8ryccAATDZLYM3QEAAAAAAAAjAAAAAAAAABJDWXDgAq0BSV0AHg/LhxHYzmaRD4Meyv17M9R/6bfb46wyOejEsDzW+ORRjIfeA4w3ddl0iTnD7qDddf7jxYT25LYq1haE+N/3E6IJil3UBCQaBLNeTdP7Zs7i0S6/tiNTs0KEdtbA4iRJ+cJ7T/jwnVaU0dIM5wzQ9P9u3YehkCzX28AbWfqszMHvu9/adjtrQrpURDCVYGYwdj3CKLibOVWVolDA5HHC9+igH6cz9v3aK1RfSJrjA7z9WeGk9yDIA9shFasd8EZ6cQCQgzjkrwXoD1SUv/dPBKO27nPbOiErj3SaoAbC06Ogj6LEVFR9g3vnl+EnLoKlKklj67wG9lt1dcLxRAIsniNztWstoN4q4Dxz9lvBNZ+QNRmnpZ6SgwL+aSR35xj8t7WzPJrCBIHYylNipwnJv2xCXOCFk8jyGbAAtSJhOQJvoYpFVWVgjfAAAACBMweuD9U5nVFXJNP+s3AYgUAeTxlB18tOw1fueVxmvZXBbA0TVV7fXmiagSxF4kqU6NkmHhy7TkOJUUrdHzx3otkTs9OqhX5Exp/vsiox7eRJD90pDp29lxYdYX62komiRAFBLFoqwG5GwIedYT9C68gPjkWi+ntbXCTCHjoLaSbQFPe5ZoibWYAXBoFRAQmAjAAHCwEAASMDAQEFXQAQAAAMgNYKASCtvecAAA==");
    public static readonly byte[] LockedSevenZip = Convert.FromBase64String("N3q8ryccAAQs+te8AAEAAAAAAAAwAAAAAAAAAPXVwUJZrQyl5ZTCaS7h6BaFLsNEcVoZjQe8Pm/v/vKBt+LHSfhsPmh/iSjVrBtT+k7fyIP0EPpeCd+YJPVqEB3xqUizREuFvqWspgeSu4koeAeHQc2r/CdsYlRvcLTXcbMISSMAEq3Wv1Y8D2Tew+TJMPbNGRvPzbHAd2a3p+LYmayo7OHEAw1iE82KQ3Olb8Ajrd50kqDGG6dGTO/XDCvjDD7SU5T3k4bZJWG6YxVfMN/y8QaEzk+Ip+B0PgaOQJipZrVTLq3ioj0nbGQFNLSJUXhwZMKCNrj/aI3YMyL7YdU30J8Juw/bBobXWhy3f9AW2SPwM/xeAKZBUdpxhPn3D1dmFwaAgAEJgIAABwsBAAEkBvEHARJTD+Cycku8MCCtk4AILTZMM/MMegoB/PV2JgAA");
    public static readonly byte[] Rar5 = Convert.FromBase64String("UmFyIRoHAQDz4YLrCwEFBwAGAQGAgIAAXqzBfCgCAwuSAQSoAf+DAuCj4JqAAwEKcGFnZTEwLnBuZwoDE372Nmts3I0GxhOPJmBmIvg0+GwoS/ys7GyuARaSC1fxf/n4JEWNZRa2FlBZwOKI5uK4LgvAEHgbwBF4Eg8BRXRdkPuRe++6e8n828y84P5w1rovzInpTAAIcxeo1QTxmSF+9sXoZ8OXf2/P1z7CSrZwkmg3K/3qIURua8lqll8HfUZk6EZTY7NhVxwS+q3U6G3Vh8D8lyx8PLC0uBnfJwIDC6YBBPQB/4MCv39xR4ADAQlwYWdlMi5wbmcKAxN+9jZrbNyNBsE4oydnZTL2YCX0wZF4nJrHAo3Wat9zPEdwEyiIwWL8IsmShpvwwweh2G6BUEEXCx0m3BmwbLFlmGhr+9Fboz//8h5LzqX9L91VuttWCkWIAAVDJ7glsdfkqD8WNV4R3Qc11vf+SaUFAH160PTTMyemMU+k+9y+edviBy0oXtNyp4LuZlVs9FLuDXI9kqfbzpusbK/2dATpdVmnz1QDEEV2j8WMOwCxV2ZSJwIDC5cBBKgB/4MCJX1Za4ADAQlwYWdlMS5wbmcKAxN+9jZrKB2lBsEPlCZmdSL2cDX9WNDXM7K6KgsoIgY5DcxSIiwsqiCwsLKCiwoc3NBzf4wXRwQR3RBycVBwR6IXdBc0HnQz0b8Hv3uPvVXnQXh550+juPOEZlMAAETaPeV6SnLDfL/jOz1KvJBm8Pa1ERon82MHP832tjJx0Tpq9obbH8/d5cEnSS3XrsO6qUnmjlF8XqCoLJNh429fNADrPgIkKwIDC+EABOoA/4MC9+IlMoADAQ1Db21pY0luZm8ueG1sCgMTfvY2aygdpQbDx14lVEMvk04rCcAWLS067KGppaVpbFSIQGSAxUe/0YEIE4zpu78/gZyj1vuTkv93SPmdxbB96bKlJWZYQc3jF/MDLMRNZE9BviJOKuaiy9duCO4JmJas2HbVDAqRD1FQHXdWUQMFBAA=");
    public static readonly byte[] SolidRar5 = Convert.FromBase64String("UmFyIRoHAQAJ78hvCwEFBwQGAQGAgIAAgBu1lisCAwusAQTqAP+DAvfiJTKAGwENQ29taWNJbmZvLnhtbAoDE372NmsoHaUGxjWpJ3RmQi90bZimlnlNxQqRC5UUs0RF7brqsO6MNFIg1xlZqSl0Jdhi4LSREXGK4UVILdIJBKKSghCCCBJR4RXBC51woqG4Mzy1D3REKC4w8L4T76Z5mGeeHhnnyjOH8z/w/mfuGGGfFwDO2+Yjzmua5bFOL1ImtUqQYUCopu2aEuMgoUGGG02auRV4Q6R0HgW1FoC4tuzCoW6CzRSBi1ZBrbpQ/C1QUEvtrnjHiFQnAgML2gAEqAH/gwIlfVlrwBsBCXBhZ2UxLnBuZwoDE372NmsoHaUGRUhX1cFcsQHkR4QQRASQrwjTAaMSqOG1y0++zNIolWOvd73p2DoIqWsEhve7QnQULC789ndx+sOUfPeZPadkspIfU1LDiFma/RwLNx+fL6foSeJvlyuEpxtIqybjYSgCAwuxAASoAf+DAuCj4JrAGwEKcGFnZTEwLnBuZwoDE372Nmts3I0GRTEu/nITGRQYjP7wZ5tx4K2FsWVP7A9fl+xsSNQlatOkUqI03wVTThY3vKrdbaUT+AhCBTUnAgML0AAE9AH/gwK/f3FHwBsBCXBhZ2UyLnBuZwoDE372Nmts3I0GR1BN/WQ7M05nURDHOZZA9WIjEDJVTOR4had6llYWkWJD8ZOn1S32AcQc1dlSOFQ+cVCJ1ZyIGLo1Mo9ceTCAPy/7Wvi/LErz9yQn43sv8d4dd1ZRAwUEAA==");
    public static readonly byte[] SolidRar4 = Convert.FromBase64String("UmFyIRoHADvQcwgADQAAAAAAAAD9vXSAkDIAqAAAAGoAAAAD9+IlMlMFIV4dMw0A/4EAAENvbWljSW5mby54bWwAsNoCEQmZWBSL3NuzDNLOU2KFSIWVFLNERdnr1WHvRhopEGsZWakpehL2GLBaSIixisKKkFtIJBKKSghCCCBJRwisELOsKKhsGZwg6h1WI6IhWFjDhae/c4c+D459+k9w8PdOeYcOHPw4ITdnknstjlNWQzS6PobJAfCRgphmbJgK0xRpqwJ1MmLVGrJ2x6fMDZ0IgVQ7NfNSO3nDQaCtYrpjaICWcU90y++fwEa6dJCQLgBYAAAAqAAAAAMlfVlrUwUhXh0zCQD/gQAAcGFnZTEucG5nALDaAhHSvlSg2ZOmQCQ2KInvylBKMGnLFZyEW4vKQYVOGrb7fj0hm4KCpAfuevNlPTiy48NbaxOj5dDzHGN1GIq6KSUlGm+jkanLuqNl2aH5vcCWFu1Sd8lw8/4An9d0kJAvAC8AAACoAAAAA+Cj4JpTBSFeHTMKAP+BAABwYWdlMTAucG5nALBTxxD+ViEiJCEJ3chONiG9UvtWvpfMHy9na2uE0RVKkwJRhCk9qaSWHC9I1Vp66SX3wBMZdJCQLgBOAAAA9AAAAAO/f3FHUwUhXh0zCQD/gQAAcGFnZTIucG5nALBTxxD9LG5GlLy8AhyEWIHUAHgPqpNI4XBxh2JV1bYwYD/ui6HPHdXpY3x1ePE3kjpoXOtrCI8ws6mjGbXvWPA+L/XV63g4FYathEXA5j/n++HEPXsAQAcA");
    public static readonly byte[] LockedRar5 = Convert.FromBase64String("UmFyIRoHAQCOA/jwIQQAAAEP4IY5Fdd3QTl7stmmycyFyhpkW5dZA0Y7twsNEy5fmc76TiIIYYNHzIDB7M0GF0+sLS7Zl/InmJaaLmDp5tpm/bTUftAJyfp6t6gGTg8Jknq27WQXpodmbNoveZgGyD9Ay24TPGf3X7Sz9DABb63KeeoNAIAszGd/g9nY4Bd7nZyhaJRvR+5OkyyEUQgoV0Ei7xqIAGmQV3ZvMGx4IQHc24dHYCwvoDCiC6e+e4jctdLCAUL14I8i9Z87jLo3OHEtyIxwP6GdCym0CqBc7bFFPRZJCmwARZkSSAFeICD5FO+4Vv/dVSxc61J2L9oXIW7HUvd+TpVcNdvnWKtjmgqF1ETdKhdmWumkCRRzILLWNv6w5rJcC56mF/mtmGn2jXR4JY6BblB3Gwf/uTTCL9SwohU6a3aXZ8XGQwl0EWDNg2GExo6O8oTcFu3C8TjdmJajZORutMSLeq5wVC36FWelG0ImFINAT7t1fKBCpQ==");

    public static byte[] Zip(params (string Name, byte[] Content)[] files)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in files)
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(content);
            }
        }
        return output.ToArray();
    }

    public static byte[] Tar(params (string Name, byte[] Content)[] files)
    {
        using var output = new MemoryStream();
        using (var tar = new TarWriter(output, TarEntryFormat.Pax, leaveOpen: true))
        {
            foreach (var (name, content) in files) tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(content) });
        }
        return output.ToArray();
    }

    public static byte[] Pdf(params (int Width, int Height)[] pages) => Pdf(null, null, [], pages);

    public static byte[] Pdf(string? title, string? author, (string Title, int Page)[] contents, params (int Width, int Height)[] pages)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{string.Join(' ', pages.Select((_, i) => $"{3 + i * 2} 0 R"))}] /Count {pages.Length} >>"
        };
        foreach (var (width, height) in pages)
        {
            var drawing = $"1 0 0 rg 0 0 {width / 2} {height} re f";
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {width} {height}] /Contents {objects.Count + 2} 0 R >>");
            objects.Add($"<< /Length {drawing.Length} >>\nstream\n{drawing}\nendstream");
        }

        if (contents.Length > 0)
        {
            var root = objects.Count + 1;
            objects[0] = $"<< /Type /Catalog /Pages 2 0 R /Outlines {root} 0 R >>";
            objects.Add($"<< /Type /Outlines /First {root + 1} 0 R /Last {root + contents.Length} 0 R /Count {contents.Length} >>");
            for (var i = 0; i < contents.Length; i++)
            {
                var next = i + 1 < contents.Length ? $" /Next {root + i + 2} 0 R" : string.Empty;
                var previous = i > 0 ? $" /Prev {root + i} 0 R" : string.Empty;
                objects.Add($"<< /Title ({contents[i].Title}) /Parent {root} 0 R{next}{previous} /Dest [{3 + contents[i].Page * 2} 0 R /Fit] >>");
            }
        }
        var info = string.Empty;
        if (title != null || author != null)
        {
            objects.Add($"<< /Title ({title}) /Author ({author}) >>");
            info = $" /Info {objects.Count} 0 R";
        }

        var text = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(text.Length);
            text.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var table = text.Length;
        text.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) text.Append($"{offset:D10} 00000 n \n");
        text.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R{info} >>\nstartxref\n{table}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(text.ToString());
    }
}
