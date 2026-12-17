namespace Vora.Transcoding;

public static class PlaylistFile
{
    public const int Attempts = 5;
    public static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(40);

    public static async Task<byte[]?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, useAsync: true);
                using var copy = new MemoryStream();
                await stream.CopyToAsync(copy, cancellationToken);
                return copy.ToArray();
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
            catch (IOException) when (attempt < Attempts)
            {
                await Task.Delay(Pause, cancellationToken);
            }
        }
    }
}
