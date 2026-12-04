namespace RegentAgent.Operations;

public sealed class OpsResponseCaptureStream(Stream inner, int maximumCapturedBytes) : Stream
{
    private readonly MemoryStream captured = new();

    public bool TooLarge { get; private set; }
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public byte[] ToCapturedBytes() => captured.ToArray();

    public override void Write(byte[] buffer, int offset, int count)
    {
        Capture(buffer.AsSpan(offset, count));
        inner.Write(buffer, offset, count);
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Capture(buffer.Span);
        await inner.WriteAsync(buffer, cancellationToken);
    }

    public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        Capture(buffer.AsSpan(offset, count));
        await inner.WriteAsync(buffer, offset, count, cancellationToken);
    }

    public override void WriteByte(byte value)
    {
        Capture([value]);
        inner.WriteByte(value);
    }

    public override async Task FlushAsync(CancellationToken cancellationToken) => await inner.FlushAsync(cancellationToken);

    public override void Flush() => inner.Flush();

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    private void Capture(ReadOnlySpan<byte> buffer)
    {
        if (captured.Length >= maximumCapturedBytes)
        {
            if (buffer.Length > 0) TooLarge = true;
            return;
        }
        var remaining = maximumCapturedBytes - (int)captured.Length;
        var count = Math.Min(buffer.Length, remaining);
        captured.Write(buffer[..count]);
        if (count < buffer.Length) TooLarge = true;
    }
}
