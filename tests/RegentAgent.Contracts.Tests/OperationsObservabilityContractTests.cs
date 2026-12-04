using System.Text.Json;
using RegentAgent.Contracts.Operations;
using Xunit;

namespace RegentAgent.Contracts.Tests;

public sealed class OperationsObservabilityContractTests
{
    [Fact]
    public void Legacy_alert_and_silence_records_keep_backward_compatible_defaults()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var alert = JsonSerializer.Deserialize<AlertRecord>(
            """{"id":"11111111-1111-1111-1111-111111111111","status":"Firing","message":"Impact"}""", options)!;
        var silence = JsonSerializer.Deserialize<AlertSilenceRecord>(
            """{"id":"22222222-2222-2222-2222-222222222222","fingerprint":"fp","reason":"Maintenance"}""", options)!;
        var slo = JsonSerializer.Deserialize<SloDefinition>(
            """{"name":"api","metric":"api.request","target":0.99,"windowDays":30}""", options)!;

        Assert.Null(alert.Resolution);
        Assert.Null(alert.ResolvedBy);
        Assert.Empty(alert.History);
        Assert.Null(silence.RevokedAt);
        Assert.Null(silence.RevokedBy);
        Assert.Equal(1, slo.Version);
        Assert.Equal("Global", slo.Dimension);
        Assert.Equal(5, slo.MinimumSampleCount);
        Assert.Null(slo.TenantId);
        Assert.Null(slo.ServiceName);
    }

    [Fact]
    public void Platform_status_serializes_snapshot_freshness_and_compatibility_alias()
    {
        var snapshotAt = DateTimeOffset.Parse("2026-11-27T10:00:00Z");
        var lastRefreshedAt = snapshotAt.AddMinutes(5);
        var generatedAt = snapshotAt.AddMinutes(10);
        var status = new PlatformStatusDto
        {
            OverallStatus = "Operational",
            SnapshotAt = snapshotAt,
            LastRefreshedAt = lastRefreshedAt,
            GeneratedAt = generatedAt
        };

        var json = JsonSerializer.SerializeToElement(status, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Equal(snapshotAt, json.GetProperty("snapshot_at").GetDateTimeOffset());
        Assert.Equal(snapshotAt, json.GetProperty("checked_at").GetDateTimeOffset());
        Assert.Equal(lastRefreshedAt, json.GetProperty("last_refreshed_at").GetDateTimeOffset());
        Assert.Equal(generatedAt, json.GetProperty("generated_at").GetDateTimeOffset());
    }

    [Fact]
    public void Incident_contract_requires_distinct_public_impact_and_legacy_records_remain_internal()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var request = JsonSerializer.Deserialize<CreatePlatformIncidentRequest>(
            """{"title":"Incident","message":"Internal tenant detail","public_impact":"Customers may experience delays.","severity":"SEV3","commander":"SRE","owner":"Ops"}""", options)!;
        var legacy = JsonSerializer.Deserialize<PlatformIncident>(
            """{"title":"Legacy","message":"Internal tenant detail","severity":"SEV3","status":"Open"}""", options)!;

        Assert.Equal("Customers may experience delays.", request.PublicImpact);
        Assert.Null(legacy.PublicImpact);
        var json = JsonSerializer.SerializeToElement(request, options);
        Assert.Equal("Customers may experience delays.", json.GetProperty("public_impact").GetString());
        Assert.Equal("Internal tenant detail", json.GetProperty("message").GetString());
    }

    [Fact]
    public void Ops_error_contract_serializes_stable_request_and_error_fields()
    {
        var error = new OpsErrorResponse("request-123", new OpsErrorBody("INVALID_ARGUMENT", "Invalid value.", false));

        var json = JsonSerializer.SerializeToElement(error, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Equal("request-123", json.GetProperty("request_id").GetString());
        Assert.Equal("INVALID_ARGUMENT", json.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal("Invalid value.", json.GetProperty("error").GetProperty("message").GetString());
        Assert.False(json.GetProperty("error").GetProperty("retryable").GetBoolean());
    }

    [Fact]
    public void Incident_and_evaluation_contracts_roundtrip_remediation_fields()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var request = JsonSerializer.Deserialize<IncidentResolutionRequest>(
            """{"resolution":"Recovered","evidence_ref":"evidence://1","postmortem_ref":"postmortem://1"}""", options)!;
        var evaluation = JsonSerializer.Deserialize<SloEvaluationDto>(
            """{"name":"api","actual":0.99,"target":0.99,"passed":true,"errorBudgetRemaining":1,"evaluated_at":"2026-11-27T10:00:00Z"}""", options)!;

        Assert.Equal("evidence://1", request.EvidenceRef);
        Assert.Equal("postmortem://1", request.PostmortemRef);
        Assert.NotNull(evaluation.EvaluatedAt);
        var json = JsonSerializer.SerializeToElement(evaluation, options);
        Assert.True(json.TryGetProperty("evaluated_at", out _));
    }
}
