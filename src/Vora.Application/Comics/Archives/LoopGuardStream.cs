namespace Vora.Application.Comics.Archives;

internal sealed class LoopGuardStream(Stream inner) : Stream
{
    private const int MaxReadsAtEnd = 1_000;
    private const int MaxReturnsToOnePlace = 1_000;
    private readonly Dictionary<long, int> _returns = [];
    private int _readsAtEnd;

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => inner.Length;

    public override long Position
    {
        get => inner.Position;
        set => MoveTo(value);
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var read = inner.Read(buffer);
        if (read > 0) _readsAtEnd = 0;
        else if (buffer.Length > 0 && ++_readsAtEnd > MaxReadsAtEnd) throw new EndOfStreamException("The archive is cut short.");
        return read;
    }

    public override int ReadByte()
    {
        Span<byte> one = stackalloc byte[1];
        return Read(one) == 1 ? one[0] : -1;
    }

    public override long Seek(long offset, SeekOrigin origin) => MoveTo(origin switch
    {
        SeekOrigin.Begin => offset,
        SeekOrigin.Current => inner.Position + offset,
        _ => inner.Length + offset
    });

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private long MoveTo(long place)
    {
        if (place < 0) throw new EndOfStreamException("The archive points to a place before its start.");
        if (place == inner.Position) return place;
        var returns = _returns.GetValueOrDefault(place) + 1;
        if (returns > MaxReturnsToOnePlace) throw new EndOfStreamException("The archive is damaged and would be read forever.");
        _returns[place] = returns;
        return inner.Seek(place, SeekOrigin.Begin);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) inner.Dispose();
        base.Dispose(disposing);
    }
}
