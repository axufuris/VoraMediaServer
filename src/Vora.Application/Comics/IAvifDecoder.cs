namespace Vora.Application.Comics;

public interface IAvifDecoder
{
    Task<byte[]> ToPngAsync(byte[] picture, long maxPixels, CancellationToken cancellationToken = default);
}
