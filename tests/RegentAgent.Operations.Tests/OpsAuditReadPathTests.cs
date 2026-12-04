using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using RegentAgent.Contracts.Operations;
using RegentAgent.Operations;
using RegentAgent.Storage;
using Xunit;

namespace RegentAgent.Operations.Tests;

public sealed partial class OperationsApiTests
{
    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Audit_list_is_bounded_sorted_and_uses_stable_id_tie_breaker()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var createdAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        await SeedAuditsAsync(factory,
            AuditRecord("a", createdAt, reason: "raw reason"),
            AuditRecord("b", createdAt),
            AuditRecord("c", createdAt),
            AuditRecord("d", createdAt),
            AuditRecord("e", createdAt));

        using var first = await client.GetAsync("/ops/audit?limit=2&sort=createdAt&direction=asc");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var firstDocument = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        var firstRoot = firstDocument.RootElement;
        Assert.Equal(new[] { "a", "b" }, firstRoot.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("id").GetString()!));

        Assert.Equal(5, firstRoot.GetProperty("matched_total").GetInt32());
        Assert.True(firstRoot.GetProperty("truncated").GetBoolean());
        Assert.NotEqual(default, firstRoot.GetProperty("snapshot_at").GetDateTimeOffset());
        var firstItem = firstRoot.GetProperty("items")[0];
        Assert.Equal(new[]
            {
                "id", "operator_id", "action", "target", "tenant_id", "created_at", "request_id",
                "before_status", "after_status", "reason_recorded"
            }, firstItem.EnumerateObject().Select(property => property.Name));
        Assert.True(firstItem.GetProperty("reason_recorded").GetBoolean());
        Assert.False(firstItem.TryGetProperty("reason", out _));
        Assert.False(firstItem.TryGetProperty("details", out _));
        Assert.False(firstItem.TryGetProperty("beforeState", out _));
        Assert.False(firstItem.TryGetProperty("afterState", out _));

        var cursor = firstRoot.GetProperty("next_cursor").GetString()!;
        using var second = await client.GetAsync($"/ops/audit?limit=2&sort=createdAt&direction=asc&cursor={Uri.EscapeDataString(cursor)}");
        using var secondDocument = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "c", "d" }, secondDocument.RootElement.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("id").GetString()!));
        Assert.Equal(firstRoot.GetProperty("snapshot_at").GetDateTimeOffset(),
            secondDocument.RootElement.GetProperty("snapshot_at").GetDateTimeOffset());

        var secondCursor = secondDocument.RootElement.GetProperty("next_cursor").GetString()!;
        using var third = await client.GetAsync($"/ops/audit?limit=2&sort=createdAt&direction=asc&cursor={Uri.EscapeDataString(secondCursor)}");
        using var thirdDocument = JsonDocument.Parse(await third.Content.ReadAsStringAsync());
        Assert.Equal("e", thirdDocument.RootElement.GetProperty("items")[0].GetProperty("id").GetString());
        Assert.False(thirdDocument.RootElement.GetProperty("truncated").GetBoolean());
        Assert.Equal(JsonValueKind.Null, thirdDocument.RootElement.GetProperty("next_cursor").ValueKind);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Audit_filters_are_server_side_case_insensitive_where_required_and_time_bounds_are_half_open()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await SeedAuditsAsync(factory,
            AuditRecord("a", start, "Alice", "Tenant.Status_Changed", "Prefix:Tenant-One", "Req-A",
                details: TenantDetails("tenant-a")),
            AuditRecord("b", start.AddHours(1), "bob", "backup.run", "profile-main", "req-b"),
            AuditRecord("c", start.AddHours(2), "ALICE", "tenant.status_changed", "prefix:tenant-one", "Req-A",
                details: TenantDetails("tenant-a")),
            AuditRecord("d", start.AddHours(3), "alice", "tenant.status_changed", "prefix:tenant-one", "Req-A",
                details: TenantDetails("tenant-a")));

        using var response = await client.GetAsync("/ops/audit?operator=alice&action=TENANT.STATUS_CHANGED&target=TENANT-ONE&requestId=Req-A&tenantId=tenant-a&from=2026-01-01T00:00:00Z&to=2026-01-01T02:00:00Z");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("a", Assert.Single(document.RootElement.GetProperty("items").EnumerateArray())
            .GetProperty("id").GetString());

        using var exactRequest = await client.GetAsync("/ops/audit?requestId=req-a");
        using var exactRequestDocument = JsonDocument.Parse(await exactRequest.Content.ReadAsStringAsync());
        Assert.Equal(0, exactRequestDocument.RootElement.GetProperty("matched_total").GetInt32());
        using var exactTenant = await client.GetAsync("/ops/audit?tenantId=TENANT-A");
        using var exactTenantDocument = JsonDocument.Parse(await exactTenant.Content.ReadAsStringAsync());
        Assert.Equal(0, exactTenantDocument.RootElement.GetProperty("matched_total").GetInt32());
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Audit_cursor_rejects_tampering_cross_operator_filter_sort_direction_and_resource_changes()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var createdAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        await SeedAuditsAsync(factory, AuditRecord("a", createdAt), AuditRecord("b", createdAt), AuditRecord("c", createdAt));
        const string path = "/ops/audit?limit=1&sort=action&direction=asc";

        using var first = await client.GetAsync(path);
        using var document = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        var cursor = document.RootElement.GetProperty("next_cursor").GetString()!;
        var tampered = cursor[..^1] + (cursor[^1] == 'A' ? 'B' : 'A');

        using var otherOperator = factory.CreateClient();
        otherOperator.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "other-operator"));
        using var crossOperator = await otherOperator.GetAsync($"{path}&cursor={Uri.EscapeDataString(cursor)}");
        using var tamperedResponse = await client.GetAsync($"{path}&cursor={Uri.EscapeDataString(tampered)}");
        using var wrongFilter = await client.GetAsync($"{path}&action=backup.run&cursor={Uri.EscapeDataString(cursor)}");
        using var wrongSort = await client.GetAsync($"/ops/audit?limit=1&sort=createdAt&direction=asc&cursor={Uri.EscapeDataString(cursor)}");
        using var wrongDirection = await client.GetAsync($"/ops/audit?limit=1&sort=action&direction=desc&cursor={Uri.EscapeDataString(cursor)}");
        using var wrongResource = await client.GetAsync($"/ops/tenants?limit=1&sort=name&direction=asc&cursor={Uri.EscapeDataString(cursor)}");

        Assert.All(new[] { crossOperator, tamperedResponse, wrongFilter, wrongSort, wrongDirection, wrongResource },
            response => Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode));
        using var changedLimit = await client.GetAsync($"/ops/audit?limit=2&sort=action&direction=asc&cursor={Uri.EscapeDataString(cursor)}");
        Assert.Equal(HttpStatusCode.OK, changedLimit.StatusCode);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Audit_keyset_cursor_ignores_inserts_and_deletes_between_pages()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var store = factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>();
        var createdAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        await SeedAuditsAsync(factory, AuditRecord("a", createdAt), AuditRecord("b", createdAt), AuditRecord("c", createdAt));

        using var first = await client.GetAsync("/ops/audit?sort=createdAt&direction=asc&limit=1");
        using var firstDocument = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.Equal("a", firstDocument.RootElement.GetProperty("items")[0].GetProperty("id").GetString());
        var cursor = firstDocument.RootElement.GetProperty("next_cursor").GetString()!;
        await SeedAuditsAsync(factory, AuditRecord("aa", createdAt));
        Assert.True(await store.DeleteAsync("a", CancellationToken.None));

        using var second = await client.GetAsync($"/ops/audit?sort=createdAt&direction=asc&limit=1&cursor={Uri.EscapeDataString(cursor)}");
        using var secondDocument = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal("b", secondDocument.RootElement.GetProperty("items")[0].GetProperty("id").GetString());
        Assert.Equal(3, secondDocument.RootElement.GetProperty("matched_total").GetInt32());
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Audit_query_validation_rejects_invalid_lengths_controls_ranges_and_sorting()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var service = factory.Services.GetRequiredService<OpsAuditReadService>();
        var utc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var invalidQueries = new[]
        {
            new OpsAuditQuery(Operator: new string('x', 201)),
            new OpsAuditQuery(Action: new string('x', 201)),
            new OpsAuditQuery(Target: new string('x', 501)),
            new OpsAuditQuery(RequestId: new string('x', 201)),
            new OpsAuditQuery(TenantId: new string('x', 201)),
            new OpsAuditQuery(Operator: "bad\noperator"),
            new OpsAuditQuery(Action: "bad\taction"),
            new OpsAuditQuery(Target: "bad\u0001target"),
            new OpsAuditQuery(Cursor: new string('x', 8193)),
            new OpsAuditQuery(Cursor: "bad\ncursor"),
            new OpsAuditQuery(Sort: "reason"),
            new OpsAuditQuery(Sort: "createdAt\n"),
            new OpsAuditQuery(Direction: "sideways"),
            new OpsAuditQuery(Direction: "asc\n"),
            new OpsAuditQuery(Limit: 0),
            new OpsAuditQuery(Limit: 101),
            new OpsAuditQuery(From: utc.ToOffset(TimeSpan.FromHours(1))),
            new OpsAuditQuery(To: utc.ToOffset(TimeSpan.FromHours(-1))),
            new OpsAuditQuery(From: utc, To: utc),
            new OpsAuditQuery(From: utc.AddSeconds(1), To: utc)
        };

        foreach (var query in invalidQueries)
        {
            var exception = await Assert.ThrowsAsync<OpsRequestException>(() =>
                service.ListAsync(query, "operator", CancellationToken.None));
            Assert.Equal(StatusCodes.Status400BadRequest, exception.StatusCode);
        }
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Audit_detail_returns_safe_typed_evidence_and_withholds_raw_free_text()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        const string reason = "raw reason that must not be returned";
        const string unknownValue = "unknown-detail-value";
        var restoreId = Guid.NewGuid().ToString("N");
        var backupId = Guid.NewGuid().ToString("N");
        var evidenceHash = new string('a', 64);
        await SeedAuditsAsync(factory, new OpsAuditRecord("detail-1", "operator-a", "backup.restore_verified",
            restoreId, DateTimeOffset.UtcNow.AddMinutes(-1))
        {
            RequestId = "request-1",
            Reason = reason,
            Details = new Dictionary<string, string?>
            {
                ["tenant_id"] = "tenant-a",
                ["restore_id"] = restoreId,
                ["profile_id"] = "profile-a",
                ["profile_version"] = "7",
                ["backup_set_id"] = "set-a",
                ["components"] = "rustfs,keyvault",
                ["backup_ids"] = backupId,
                ["evidence_sha256"] = evidenceHash,
                ["verification_mode"] = "isolated-manifest",
                ["target_ref"] = "offsite://backup-target",
                ["report_ref"] = "evidence://restore/report",
                ["unknown_key"] = unknownValue
            }
        });

        using var response = await client.GetAsync("/ops/audit/detail-1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal(1, root.GetProperty("schema_version").GetInt32());
        Assert.True(root.GetProperty("reason_recorded").GetBoolean());
        Assert.Equal(ReasonHash(reason), root.GetProperty("reason_sha256").GetString());
        Assert.DoesNotContain(reason, json, StringComparison.Ordinal);
        Assert.DoesNotContain(unknownValue, json, StringComparison.Ordinal);
        Assert.DoesNotContain("offsite://backup-target", json, StringComparison.Ordinal);
        Assert.False(root.TryGetProperty("reason", out _));
        Assert.False(root.TryGetProperty("details", out _));
        var evidence = root.GetProperty("evidence");
        Assert.Equal("backup", evidence.GetProperty("kind").GetString());
        Assert.Equal("tenant-a", evidence.GetProperty("tenant_id").GetString());
        Assert.Equal("profile-a", evidence.GetProperty("profile_id").GetString());
        Assert.Equal(7, evidence.GetProperty("profile_version").GetInt32());
        Assert.Equal(new[] { "rustfs", "keyvault" }, evidence.GetProperty("components").EnumerateArray()
            .Select(item => item.GetString()!));
        Assert.Equal(evidenceHash, evidence.GetProperty("evidence_sha256").GetString());
        Assert.Equal("evidence://restore/report", evidence.GetProperty("report_ref").GetString());
        Assert.Equal(64, evidence.GetProperty("backup_target_sha256").GetString()!.Length);
        Assert.False(evidence.TryGetProperty("target_ref", out _));

        using var missing = await client.GetAsync("/ops/audit/does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Theory]
    [Trait("Category", "OpsAudit")]
    [InlineData("https://user:password@example.test/evidence")]
    [InlineData("https://example.test/evidence?token=secret")]
    [InlineData("https://example.test/evidence#fragment")]
    [InlineData("evidence://host/../secret")]
    [InlineData("evidence://host/%2e%2e/secret")]
    [InlineData("evidence://host/bad\u0001reference")]
    [InlineData("evidence://host/path\\secret")]
    public void Audit_projection_rejects_unsafe_references(string reference)
    {
        var record = new OpsAuditRecord("id", "operator", "backup.restore_verified", "restore", DateTimeOffset.UtcNow)
        {
            Details = new Dictionary<string, string?> { ["report_ref"] = reference }
        };

        var detail = OpsAuditProjection.Detail(record);

        Assert.Null(detail.Evidence.ReportRef);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public void Audit_projection_uses_unknown_evidence_for_unknown_actions_and_malformed_values()
    {
        var unknown = OpsAuditProjection.Detail(new OpsAuditRecord("id", "operator", "custom.action", "target",
            DateTimeOffset.UtcNow)
        {
            Details = new Dictionary<string, string?> { ["tenant_id"] = "tenant-a", ["raw"] = "secret" }
        });
        var malformed = OpsAuditProjection.Detail(new OpsAuditRecord("id", "operator", "backup.restore_verified", "restore",
            DateTimeOffset.UtcNow)
        {
            Details = new Dictionary<string, string?>
            {
                ["profile_version"] = "not-a-number",
                ["evidence_sha256"] = "not-a-hash",
                ["verification_mode"] = "production"
            }
        });

        Assert.Equal(OpsAuditEvidenceKind.Unknown, unknown.Evidence.Kind);
        Assert.Null(unknown.Evidence.TenantId);
        Assert.Null(malformed.Evidence.ProfileVersion);
        Assert.Null(malformed.Evidence.EvidenceSha256);
        Assert.Null(malformed.Evidence.VerificationMode);
    }

    [Theory]
    [Trait("Category", "OpsAudit")]
    [InlineData("Ops Viewer", false)]
    [InlineData("TenantAdmin", false)]
    [InlineData("BillingAdmin", false)]
    [InlineData("SRE", true)]
    [InlineData("OperationsAdmin", true)]
    [InlineData("SecurityAuditor", true)]
    [InlineData("BreakGlassOperator", false)]
    public async Task Audit_endpoints_enforce_the_exact_audit_reader_role_matrix(string role, bool canReadAudit)
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, role));

        using var session = await client.GetAsync("/ops/auth/me");
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        using var sessionDocument = JsonDocument.Parse(await session.Content.ReadAsStringAsync());
        Assert.Equal(canReadAudit, sessionDocument.RootElement.GetProperty("can_read_audit").GetBoolean());
        using var list = await client.GetAsync("/ops/audit");
        using var detail = await client.GetAsync("/ops/audit/missing");
        Assert.Equal(canReadAudit ? HttpStatusCode.OK : HttpStatusCode.Forbidden, list.StatusCode);
        Assert.Equal(canReadAudit ? HttpStatusCode.NotFound : HttpStatusCode.Forbidden, detail.StatusCode);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Audit_endpoints_allow_BreakGlassOperator_with_a_valid_dual_approved_emergency_grant()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var now = DateTimeOffset.UtcNow;
        var grant = new OperatorEmergencyGrantRecord("emergency-1", "test-operator", "Security incident",
            now.AddMinutes(-5), now.AddMinutes(5), "approver-1", "approver-2", true, "Active");
        await factory.Services.GetRequiredService<JsonDocumentStore<OperatorEmergencyGrantRecord>>()
            .PutAsync(grant.Id, grant, CancellationToken.None);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "BreakGlassOperator",
            emergencyGrantId: grant.Id));

        using var session = await client.GetAsync("/ops/auth/me");
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        using var sessionDocument = JsonDocument.Parse(await session.Content.ReadAsStringAsync());
        Assert.True(sessionDocument.RootElement.GetProperty("can_read_audit").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, sessionDocument.RootElement.GetProperty("emergency").ValueKind);
        Assert.Contains(OperatorAuthorization.AuditReadCapability, sessionDocument.RootElement
            .GetProperty("capabilities").EnumerateArray().Select(item => item.GetString()!));
        using var list = await client.GetAsync("/ops/audit");
        using var detail = await client.GetAsync("/ops/audit/missing");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Grant_audits_keep_originating_request_ids_during_reconciliation()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        await factory.Services.GetRequiredService<JsonDocumentStore<TenantAccount>>()
            .PutAsync("demo", new TenantAccount("demo", "Demo", "Active", 1, 0), CancellationToken.None);
        var service = factory.Services.GetRequiredService<OperationsService>();
        var approval = await service.IssueTenantApprovalAsync("demo", "read-only", "tenant-owner", 30,
            CancellationToken.None);
        var grant = await service.CreateGrantAsync("demo", "requester", "read-only", 30, approval.Reference,
            CancellationToken.None, requestId: "grant-create-request");
        await service.ApproveGrantAsync(grant.Id, "approver", CancellationToken.None,
            requestId: "grant-approve-request");
        var audits = factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>();
        var created = Assert.Single(await audits.GetAllAsync(CancellationToken.None),
            audit => audit.Action == "support_grant.created");
        var approved = Assert.Single(await audits.GetAllAsync(CancellationToken.None),
            audit => audit.Action == "support_grant.approved");
        Assert.Equal("grant-create-request", created.RequestId);
        Assert.Equal("grant-approve-request", approved.RequestId);
        var decision = Assert.Single(await factory.Services
            .GetRequiredService<JsonDocumentStore<SupportGrantDecisionRecord>>().GetAllAsync(CancellationToken.None));
        Assert.Equal("grant-approve-request", decision.RequestId);
        Assert.True(await audits.DeleteAsync(approved.Id, CancellationToken.None));

        await service.GrantsAsync(new OpsListQuery(), "reader", CancellationToken.None,
            requestId: "different-reconciliation-request");

        var reconciled = await audits.GetAsync(approved.Id, CancellationToken.None);
        Assert.NotNull(reconciled);
        Assert.Equal("grant-approve-request", reconciled.RequestId);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Tenant_detail_uses_safe_summaries_and_includes_tenant_scoped_restore_audits()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        await factory.Services.GetRequiredService<JsonDocumentStore<TenantAccount>>()
            .PutAsync("demo", new TenantAccount("demo", "Demo", "Active", 1, 0), CancellationToken.None);
        await SeedAuditsAsync(factory, new OpsAuditRecord("restore-audit", "operator", "backup.restore_requested",
            Guid.NewGuid().ToString(), DateTimeOffset.UtcNow.AddMinutes(-1))
        {
            Reason = "raw restore reason",
            Details = new Dictionary<string, string?>
            {
                ["tenant_id"] = "demo",
                ["profile_id"] = "default",
                ["raw_detail"] = "must-not-leak"
            }
        }, new OpsAuditRecord("other-audit", "operator", "backup.restore_requested",
            Guid.NewGuid().ToString(), DateTimeOffset.UtcNow)
        {
            Details = new Dictionary<string, string?> { ["tenant_id"] = "other-tenant" }
        });

        using var response = await client.GetAsync("/ops/tenants/demo");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(json);
        var audit = Assert.Single(document.RootElement.GetProperty("recentAuditEvents").EnumerateArray());
        Assert.Equal("restore-audit", audit.GetProperty("id").GetString());
        Assert.Equal("demo", audit.GetProperty("tenant_id").GetString());
        Assert.True(audit.GetProperty("reason_recorded").GetBoolean());
        Assert.False(audit.TryGetProperty("reason", out _));
        Assert.False(audit.TryGetProperty("details", out _));
        Assert.DoesNotContain("raw restore reason", json, StringComparison.Ordinal);
        Assert.DoesNotContain("must-not-leak", json, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Audit_writer_uses_canonical_json_and_rejects_payload_collisions()
    {
        var path = Path.Combine(Path.GetTempPath(), $"regent-ops-audit-{Guid.NewGuid():N}.json");
        var store = new JsonDocumentStore<OpsAuditRecord>(path);
        var clock = new MutableTimeProvider { UtcNow = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) };
        var first = OpsAuditWriter.Create(clock, "operator", "action", "target", "request", id: "deterministic",
            details: new Dictionary<string, string?> { ["a"] = "1", ["b"] = "2" });
        var reordered = OpsAuditWriter.Create(clock, "operator", "action", "target", "request", id: "deterministic",
            details: new Dictionary<string, string?> { ["b"] = "2", ["a"] = "1" });

        await OpsAuditWriter.WriteAsync(store, first, CancellationToken.None);
        await OpsAuditWriter.WriteAsync(store, reordered, CancellationToken.None);
        Assert.Single(await store.GetAllAsync(CancellationToken.None));
        var collision = await Assert.ThrowsAsync<OpsRequestException>(() =>
            OpsAuditWriter.WriteAsync(store, first with { Reason = "different" }, CancellationToken.None));
        Assert.Equal(StatusCodes.Status409Conflict, collision.StatusCode);
        Assert.Equal(OpsErrorCodes.IdempotencyConflict, collision.Code);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            OpsAuditWriter.WriteAsync(store, OpsAuditWriter.Create(clock, "", "action", "target", null), CancellationToken.None));
        File.Delete(path);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task OpenAPI_exposes_bounded_audit_queries_safe_schemas_and_audit_session_flag()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        var auditGet = paths.GetProperty("/ops/audit").GetProperty("get");
        var parameterNames = auditGet.GetProperty("parameters").EnumerateArray()
            .Where(parameter => parameter.GetProperty("in").GetString() == "query")
            .Select(parameter => parameter.GetProperty("name").GetString()!).ToArray();
        Assert.Equal(new[]
            {
                "operator", "action", "target", "requestId", "tenantId", "from", "to", "sort", "direction", "limit", "cursor"
            }, parameterNames);
        Assert.Equal("#/components/schemas/OpsAuditPageDto", auditGet.GetProperty("responses").GetProperty("200")
            .GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
        Assert.Equal("#/components/schemas/OpsAuditDetailDto", paths.GetProperty("/ops/audit/{id}").GetProperty("get")
            .GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json")
            .GetProperty("schema").GetProperty("$ref").GetString());
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        Assert.True(schemas.GetProperty("OperatorSessionSummaryDto").GetProperty("properties")
            .TryGetProperty("can_read_audit", out _));
        Assert.True(schemas.GetProperty("OpsAuditEvidenceDto").GetProperty("properties")
            .TryGetProperty("kind", out _));
        var summaryProperties = schemas.GetProperty("OpsAuditSummaryDto").GetProperty("properties");
        Assert.False(summaryProperties.TryGetProperty("reason", out _));
        Assert.False(summaryProperties.TryGetProperty("details", out _));
        Assert.False(summaryProperties.TryGetProperty("beforeState", out _));
        Assert.False(summaryProperties.TryGetProperty("afterState", out _));
    }

    private static OpsAuditRecord AuditRecord(string id, DateTimeOffset createdAt, string operatorId = "operator-a",
        string action = "tenant.status_changed", string target = "tenant-a", string? requestId = null,
        string? reason = null, IReadOnlyDictionary<string, string?>? details = null) =>
        new(id, operatorId, action, target, createdAt)
        {
            RequestId = requestId,
            Reason = reason,
            Details = details
        };

    private static async Task SeedAuditsAsync(OperationsWebApplicationFactory factory,
        params OpsAuditRecord[] records)
    {
        var store = factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>();
        foreach (var record in records) await store.PutAsync(record.Id, record, CancellationToken.None);
    }

    private static Dictionary<string, string?> TenantDetails(string tenantId) => new()
    {
        ["tenant_id"] = tenantId
    };

    private static string ReasonHash(string reason) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(reason))).ToLowerInvariant();
}
