using System.Diagnostics;
using System.Security;

namespace RegentAgent.Operations;

public sealed class OperationsStorageProbe
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(2);
    private static readonly byte[] ProbePayload = "regent-operations-storage-probe"u8.ToArray();
    private readonly string path;

    public OperationsStorageProbe(string path)
    {
        this.path = Path.GetFullPath(path);
    }

    public static string ResolvePath(IConfiguration configuration, IHostEnvironment environment)
    {
        var configured = configuration["Data:OperationsPath"];
        if (!string.IsNullOrWhiteSpace(configured)) return Path.GetFullPath(configured);
        return environment.IsDevelopment()
            ? Path.GetFullPath(Path.Combine(environment.ContentRootPath, "..", "..", "data", "ops"))
            : Path.GetFullPath("data/ops");
    }

    public async Task<(bool Operational, string Message, int LatencyMs)> CheckAsync(
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        string? probePath = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ProbeTimeout);
        try
        {
            Directory.CreateDirectory(path);
            probePath = Path.Combine(path, $".regent-storage-probe-{Guid.NewGuid():N}.tmp");
            await using (var stream = new FileStream(probePath, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 4096, useAsync: true))
            {
                await stream.WriteAsync(ProbePayload, timeout.Token);
                await stream.FlushAsync(timeout.Token);
            }

            var readBack = await File.ReadAllBytesAsync(probePath, timeout.Token);
            if (!readBack.AsSpan().SequenceEqual(ProbePayload))
                throw new IOException("The storage probe payload did not match.");
            File.Delete(probePath);
            if (File.Exists(probePath)) throw new IOException("The storage probe file could not be deleted.");
            probePath = null;
            return (true, "Local filesystem storage write/read/delete probe passed.", (int)stopwatch.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (false, "Local storage capability probe timed out.", (int)stopwatch.ElapsedMilliseconds);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or SecurityException)
        {
            return (false, "Local storage capability probe failed.", (int)stopwatch.ElapsedMilliseconds);
        }
        finally
        {
            if (probePath is not null)
            {
                try { File.Delete(probePath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
