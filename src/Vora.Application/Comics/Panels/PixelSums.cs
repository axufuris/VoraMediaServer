namespace Vora.Application.Comics.Panels;

internal sealed class PixelSums
{
    private readonly int[] _sums;
    private readonly int _stride;

    public PixelSums(bool[] marked, int width, int height)
    {
        Width = width;
        Height = height;
        _stride = width + 1;
        _sums = new int[_stride * (height + 1)];
        for (var y = 0; y < height; y++)
        {
            var row = 0;
            for (var x = 0; x < width; x++)
            {
                if (marked[y * width + x]) row++;
                _sums[(y + 1) * _stride + x + 1] = _sums[y * _stride + x + 1] + row;
            }
        }
    }

    public int Width { get; }
    public int Height { get; }

    public int In(int left, int top, int right, int bottom) =>
        _sums[bottom * _stride + right] - _sums[top * _stride + right] - _sums[bottom * _stride + left] + _sums[top * _stride + left];
}
