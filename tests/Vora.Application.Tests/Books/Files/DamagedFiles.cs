namespace Vora.Application.Tests.Books.Files;

internal static class DamagedFiles
{
    public static IEnumerable<byte[]> Of(byte[] book, int count)
    {
        var random = new Random(20261231);
        for (var round = 0; round < count; round++)
        {
            var damaged = book.ToArray();
            var end = round % 2 == 0 ? Math.Min(900, book.Length) : book.Length;
            for (var change = 0; change < 4; change++) damaged[random.Next(60, end)] = (byte)random.Next(256);
            yield return round % 5 == 0 ? damaged[..random.Next(1, damaged.Length)] : damaged;
        }
    }
}
