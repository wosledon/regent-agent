using System.Security;
using System.Text;

namespace RegentAgent.Storage;

public interface IAtomicDocumentWriter
{
    Task ReplaceAsync(string path, string contents, CancellationToken cancellationToken);
}

public class AtomicDocumentWriter : IAtomicDocumentWriter
{
    public async Task ReplaceAsync(string path, string contents, CancellationToken cancellationToken)
    {
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await WriteTemporaryAsync(temp, contents, cancellationToken);
            await CommitReplacementAsync(temp, path, cancellationToken);
        }
        catch
        {
            // Cleanup is best effort; the original write/replace failure is the actionable error.
            try { File.Delete(temp); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException) { }
            throw;
        }
    }

    protected virtual Task WriteTemporaryAsync(string path, string contents, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(contents);
        return WriteBytesAsync(path, bytes, cancellationToken);
    }

    private static async Task WriteBytesAsync(string path, byte[] bytes, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            bufferSize: 81920, useAsync: true);
        await stream.WriteAsync(bytes, cancellationToken);
        await stream.FlushAsync(cancellationToken);
        stream.Flush(flushToDisk: true);
    }

    protected virtual Task CommitReplacementAsync(string temporaryPath, string path,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        File.Move(temporaryPath, path, true);
        return Task.CompletedTask;
    }
}
