namespace Vora.Transcoding;

public static class SegmentFile
{
    public const int Attempts = 25;
    public static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(40);
    private const int BufferBytes = 64 * 1024;

    public static async Task<FileStream?> OpenAsync(string path, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, BufferBytes, useAsync: true);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < Attempts)
            {
                await Task.Delay(Pause, cancellationToken);
            }
        }
    }
}
