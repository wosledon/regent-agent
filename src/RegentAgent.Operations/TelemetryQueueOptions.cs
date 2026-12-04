namespace RegentAgent.Operations;

public sealed class TelemetryQueueOptions
{
    public int PendingBatchLimit { get; set; } = 1000;
    public int PendingSampleLimit { get; set; } = 50_000;
    public int RetainedSampleLimit { get; set; } = 100_000;
    public long PendingPayloadByteLimit { get; set; } = 16L * 1024 * 1024;
    public TimeSpan PendingAgeLimit { get; set; } = TimeSpan.FromHours(24);
    public TimeSpan TerminalRetention { get; set; } = TimeSpan.FromHours(24);
    public TimeSpan StorageTimeout { get; set; } = TimeSpan.FromSeconds(5);

    public void Validate()
    {
        if (PendingBatchLimit <= 0) throw new InvalidOperationException("Telemetry:PendingBatchLimit must be positive.");
        if (PendingSampleLimit <= 0) throw new InvalidOperationException("Telemetry:PendingSampleLimit must be positive.");
        if (RetainedSampleLimit <= 0) throw new InvalidOperationException("Telemetry:RetainedSampleLimit must be positive.");
        if (PendingPayloadByteLimit <= 0) throw new InvalidOperationException("Telemetry:PendingPayloadByteLimit must be positive.");
        if (PendingAgeLimit <= TimeSpan.Zero) throw new InvalidOperationException("Telemetry:PendingAgeLimit must be positive.");
        if (TerminalRetention <= TimeSpan.Zero) throw new InvalidOperationException("Telemetry:TerminalRetention must be positive.");
        if (StorageTimeout <= TimeSpan.Zero) throw new InvalidOperationException("Telemetry:StorageTimeout must be positive.");
    }
}
