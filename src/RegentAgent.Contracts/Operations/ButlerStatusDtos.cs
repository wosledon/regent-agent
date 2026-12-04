using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace RegentAgent.Contracts.Operations;

public sealed class ButlerReport
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Kind { get; set; } = "Daily";
    public string Title { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string DetailsJson { get; set; } = "{}";
    public IReadOnlyList<string> EvidenceRefs { get; set; } = [];
    public string Status { get; set; } = "Completed";
    public int Attempts { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class ReportSchedule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Kind { get; set; } = "Daily";
    public string Frequency { get; set; } = "Daily";
    public bool Enabled { get; set; } = true;
    public DateTimeOffset? NextRunAt { get; set; }
    public DateTimeOffset? LastRunAt { get; set; }
    public string? LastError { get; set; }
}

public sealed record ButlerAnswer(string Answer, IReadOnlyList<string> EvidenceRefs, string Intent);
public sealed record CreateReportScheduleRequest(string Kind, string Frequency, bool Enabled);
public sealed record ButlerQuestionRequest(string Question);
public sealed record GenerateReportRequest(string Kind);

public sealed class PlatformComponentStatus
{
    public string Name { get; set; } = string.Empty;
    public string Status { get; set; } = "Unknown";
    public int? LatencyMs { get; set; }
    public DateTimeOffset? CheckedAt { get; set; }
    public string Message { get; set; } = string.Empty;
}

public sealed class PublicPlatformComponentDto
{
    public string Name { get; set; } = "Unknown";
    public string Status { get; set; } = "Unknown";
    public int? LatencyMs { get; set; }
    public DateTimeOffset? CheckedAt { get; set; }
    public string Message { get; set; } = "Component status is unknown.";
}

public sealed class DeploymentProfileDto
{
    [JsonPropertyName("deployment_id")]
    public string? DeploymentId { get; set; }
    [JsonPropertyName("environment")]
    public string Environment { get; set; } = string.Empty;
    [JsonPropertyName("build_version")]
    public string? BuildVersion { get; set; }
    [JsonPropertyName("operations_storage")]
    public string OperationsStorage => "json_files";
    [JsonPropertyName("read_at")]
    public DateTimeOffset ReadAt { get; set; }
}

public sealed class IncidentTimelineEntry
{
    public DateTimeOffset At { get; set; }
    public string Actor { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    [JsonPropertyName("request_id")]
    public string? RequestId { get; set; }
    [JsonPropertyName("evidence_refs")]
    public IReadOnlyList<string> EvidenceRefs { get; set; } = [];
}

public sealed class PlatformIncident
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public string Severity { get; set; } = "SEV3";
    public string Status { get; set; } = "Open";
    public string Message { get; set; } = string.Empty;
    [JsonPropertyName("public_impact")]
    public string? PublicImpact { get; set; }
    public string Commander { get; set; } = string.Empty;
    public string Owner { get; set; } = string.Empty;
    public DateTimeOffset StartedAt { get; set; }
    [JsonPropertyName("acknowledged_at")]
    public DateTimeOffset? AcknowledgedAt { get; set; }
    [JsonPropertyName("acknowledged_by")]
    public string? AcknowledgedBy { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public string? Resolution { get; set; }
    [JsonPropertyName("evidence_refs")]
    public IReadOnlyList<string> EvidenceRefs { get; set; } = [];
    [JsonPropertyName("postmortem_ref")]
    public string? PostmortemRef { get; set; }
    public long Revision { get; set; }
    public IReadOnlyList<IncidentTimelineEntry> Timeline { get; set; } = [];
}

public sealed record CreatePlatformIncidentRequest(
    string Title,
    string Message,
    [property: JsonPropertyName("public_impact")]
    [property: MinLength(1)]
    [property: MaxLength(2000)]
    string PublicImpact,
    string Severity,
    string Commander,
    string Owner);

public sealed record IncidentResolutionRequest(
    string Resolution,
    [property: JsonPropertyName("evidence_ref")] string EvidenceRef,
    [property: JsonPropertyName("postmortem_ref")] string? PostmortemRef = null);

public sealed class PlatformStatusDto
{
    [JsonPropertyName("overall_status")]
    public string OverallStatus { get; set; } = "Unknown";
    [JsonPropertyName("snapshot_at")]
    public DateTimeOffset? SnapshotAt { get; set; }
    [JsonPropertyName("last_refreshed_at")]
    public DateTimeOffset? LastRefreshedAt { get; set; }
    [JsonPropertyName("generated_at")]
    public DateTimeOffset GeneratedAt { get; set; }
    [JsonPropertyName("checked_at")]
    public DateTimeOffset? CheckedAt
    {
        get => SnapshotAt;
        set => SnapshotAt = value;
    }
    [JsonPropertyName("deployment_profile")]
    public DeploymentProfileDto DeploymentProfile { get; set; } = new();
    public IReadOnlyList<PlatformComponentStatus> Components { get; set; } = [];
    public IReadOnlyList<PlatformIncident> Incidents { get; set; } = [];
}

public sealed record PublicPlatformIncidentDto(
    Guid Id,
    string Title,
    string Severity,
    string Status,
    string Message,
    DateTimeOffset StartedAt,
    DateTimeOffset? ResolvedAt);

public sealed class PublicPlatformStatusDto
{
    [JsonPropertyName("overall_status")]
    public string OverallStatus { get; set; } = "Unknown";
    [JsonPropertyName("snapshot_at")]
    public DateTimeOffset? SnapshotAt { get; set; }
    [JsonPropertyName("last_refreshed_at")]
    public DateTimeOffset? LastRefreshedAt { get; set; }
    [JsonPropertyName("generated_at")]
    public DateTimeOffset GeneratedAt { get; set; }
    [JsonPropertyName("checked_at")]
    public DateTimeOffset? CheckedAt
    {
        get => SnapshotAt;
        set => SnapshotAt = value;
    }
    public IReadOnlyList<PublicPlatformComponentDto> Components { get; set; } = [];
    public IReadOnlyList<PublicPlatformIncidentDto> Incidents { get; set; } = [];
}

public sealed record IncidentPage(
    [property: JsonPropertyName("items")] IReadOnlyList<PlatformIncident> Items,
    [property: JsonPropertyName("snapshot_at")] DateTimeOffset SnapshotAt,
    [property: JsonPropertyName("next_cursor")] string? NextCursor = null,
    [property: JsonPropertyName("matched_total")] int MatchedTotal = 0,
    [property: JsonPropertyName("truncated")] bool Truncated = false);
