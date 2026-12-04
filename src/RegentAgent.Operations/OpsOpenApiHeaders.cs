using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.OpenApi;
using RegentAgent.Contracts.Operations;

namespace RegentAgent.Operations;

internal static class OpsOpenApiHeaders
{
    private const string RequestIdPattern = "^[A-Za-z0-9._:-]{1,128}$";
    private const string StrongETagPattern = "^\"[1-9][0-9]*\"$";
    private const string OperatorCookieScheme = "OperatorCookie";
    private const string OpenApiDocumentPath = "/openapi/{documentName}.json";

    public static void Apply(OpenApiDocument document, bool telemetryIngestTokenConfigured)
    {
        var components = document.Components ??= new OpenApiComponents();
        components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        components.SecuritySchemes[OperatorCookieScheme] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Cookie,
            Name = "regent.ops",
            Description = "Authenticated Operator session cookie issued by POST /auth/dev-login in Development."
        };
        EnsureOpenApiDocumentOperation(document);

        foreach (var (path, pathItem) in document.Paths)
        {
            if (pathItem.Operations is not { } operations) continue;
            foreach (var (method, operation) in operations)
            {
                ApplyAuthorization(document, path, method.ToString(), operation);
                AddRequestId(operation);
                ApplyBrowserTelemetryContract(path, method.ToString(), operation, telemetryIngestTokenConfigured);
                AddResponseHeaders(operation);
                AddBrowserOriginControls(path, operation);
                var verb = method.ToString();
                var isOpsMutation = path.StartsWith("/ops", StringComparison.OrdinalIgnoreCase)
                    && (verb.Equals("POST", StringComparison.OrdinalIgnoreCase)
                        || verb.Equals("PUT", StringComparison.OrdinalIgnoreCase)
                        || verb.Equals("PATCH", StringComparison.OrdinalIgnoreCase)
                        || verb.Equals("DELETE", StringComparison.OrdinalIgnoreCase));
                if (isOpsMutation) ApplyToOpsMutation(path, operation);
                if (path.Equals("/ops/audit", StringComparison.OrdinalIgnoreCase)
                    && verb.Equals("GET", StringComparison.OrdinalIgnoreCase))
                    ApplyAuditQueryConstraints(operation);
            }
        }
        if (document.Components?.Schemas is { } schemas)
        {
            if (schemas.TryGetValue("SloDefinition", out var sloSchema)
                && sloSchema.Properties is { } properties
                && properties.TryGetValue("version", out var version)
                && version is OpenApiSchema concreteVersion)
                concreteVersion.ReadOnly = true;
            if (schemas.TryGetValue("TelemetrySample", out var telemetrySchema)
                && telemetrySchema.Properties is { } telemetryProperties
                && telemetryProperties.TryGetValue("untrusted", out var untrusted)
                && untrusted is OpenApiSchema untrustedSchema)
            {
                untrustedSchema.ReadOnly = true;
                untrustedSchema.Description = "Server-owned trust marker. Untrusted samples are excluded from authoritative SLO evaluation and alert transitions.";
            }
            ApplyAuditEvidenceSchema(schemas);
            ApplyBackupSchemaConstraints(schemas);
            ApplyOperatorSessionSchema(schemas);
            ApplyTenantDetailSchema(schemas);
        }
    }

    private static void ApplyAuthorization(OpenApiDocument document, string path, string method,
        OpenApiOperation operation)
    {
        if (IsOpsPath(path))
        {
            operation.Security =
            [
                new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference(OperatorCookieScheme, document)] = []
                }
            ];
            var policy = OperatorAuthorization.PolicyForEndpoint(path, method);
            SetExtension(operation, "x-authorization-policy", policy);
            SetExtension(operation, "x-required-capability", policy["Operator:".Length..]);
            return;
        }

        if (path.Equals("/auth/logout", StringComparison.OrdinalIgnoreCase))
        {
            operation.Security =
            [
                new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference(OperatorCookieScheme, document)] = []
                }
            ];
            SetExtension(operation, "x-authorization-policy", "Default");
            return;
        }

        operation.Security = [];
        if (path.Equals("/auth/dev-login", StringComparison.OrdinalIgnoreCase))
        {
            operation.Description = AppendDescription(operation.Description,
                "Anonymous development-only endpoint. Returns 404 unless the environment is Development and Operations:AllowDemoLogin is true.");
        }
    }

    private static void ApplyBrowserTelemetryContract(string path, string method, OpenApiOperation operation,
        bool telemetryIngestTokenConfigured)
    {
        if (!path.Equals("/telemetry/browser", StringComparison.OrdinalIgnoreCase)
            || !method.Equals("POST", StringComparison.OrdinalIgnoreCase)) return;

        operation.Description = AppendDescription(operation.Description,
            "Anonymous public browser diagnostics. The proxy-injected X-Regent-Telemetry-Key is a shared transport secret, not caller authentication. Accepted samples are marked untrusted, restricted to the browser metric allowlist, rate-limited, and excluded from authoritative SLO evaluation and alert transitions.");
        ReplaceHeader(operation, "X-Regent-Telemetry-Key", telemetryIngestTokenConfigured,
            "Required when Telemetry:IngestToken is configured; optional and ignored when it is not. Validated before request body processing. This proxy transport credential does not authenticate public callers or make their samples authoritative.",
            new OpenApiSchema { Type = JsonSchemaType.String, MinLength = 1, MaxLength = 256 });
        ReplaceHeader(operation, "Idempotency-Key", false,
            "Optional retry key. Reuse the same key and payload to recover a committed batch without inserting duplicate samples; completed keys replay without reevaluation for 24 hours. After intent retention, reuse returns 409 instead of creating another batch while deterministic samples remain.",
            new OpenApiSchema { Type = JsonSchemaType.String, MinLength = 1, MaxLength = 200 });

        operation.Responses ??= new OpenApiResponses();
        if (operation.Responses.TryGetValue("400", out var badRequest))
            badRequest.Description = "The request body contains malformed JSON, duplicate property names, or an invalid browser telemetry batch.";
        if (operation.Responses.TryGetValue("413", out var payloadTooLarge))
            payloadTooLarge.Description = "The request body exceeds the 1 MiB Operations request body limit.";
        if (operation.Responses.TryGetValue("415", out var unsupportedMediaType))
            unsupportedMediaType.Description = "The request Content-Type is not application/json or an application/*+json type. The response body is empty.";
        if (operation.Responses.TryGetValue("503", out var storageUnavailable))
            storageUnavailable.Description = "Telemetry persistence or evaluation storage is temporarily unavailable. The response does not expose storage details; retry with the same Idempotency-Key when the commit outcome is unknown.";
        operation.Responses["429"] = new OpenApiResponse
        {
            Description = "The public browser telemetry rate limit was exceeded. Retry after the Retry-After interval."
        };
        if (!telemetryIngestTokenConfigured) return;

        operation.Responses["401"] = new OpenApiResponse
        {
            Description = "X-Regent-Telemetry-Key is missing or invalid. The response body is empty."
        };
    }

    private static void SetExtension(OpenApiOperation operation, string name, string value)
    {
        operation.Extensions ??= new Dictionary<string, IOpenApiExtension>();
        operation.Extensions[name] = new JsonNodeExtension(JsonValue.Create(value)!);
    }

    private static bool IsOpsPath(string path) =>
        path.Equals("/ops", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/ops/", StringComparison.OrdinalIgnoreCase);

    private static void EnsureOpenApiDocumentOperation(OpenApiDocument document)
    {
        if (document.Paths.ContainsKey(OpenApiDocumentPath)) return;
        document.Paths[OpenApiDocumentPath] = new OpenApiPathItem
        {
            Operations = new Dictionary<HttpMethod, OpenApiOperation>
            {
                [HttpMethod.Get] = new OpenApiOperation
                {
                    Summary = "Get the Operations OpenAPI document.",
                    Responses = new OpenApiResponses
                    {
                        ["200"] = new OpenApiResponse
                        {
                            Description = "OpenAPI document.",
                            Content = new Dictionary<string, OpenApiMediaType>
                            {
                                ["application/json"] = new OpenApiMediaType
                                {
                                    Schema = new OpenApiSchema { Type = JsonSchemaType.Object }
                                }
                            }
                        }
                    }
                }
            }
        };
    }

    private static void AddBrowserOriginControls(string path, OpenApiOperation operation)
    {
        if (path.Equals("/public-status", StringComparison.OrdinalIgnoreCase)
            && operation.Responses is not null)
        {
            operation.Description = AppendDescription(operation.Description,
                "Anonymous status endpoint. Responses never include credentialed CORS headers.");
            return;
        }

        var protectedPath = path.StartsWith("/ops", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/auth/logout", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/auth/dev-login", StringComparison.OrdinalIgnoreCase);
        if (!protectedPath) return;

        ReplaceHeader(operation, "Origin", false,
            "Optional browser origin. When present it must exactly match Operations:AllowedOrigins, or Operations:PublicOrigin when the allowlist is empty for a same-origin reverse-proxy deployment; otherwise the request returns 403 ORIGIN_NOT_ALLOWED before endpoint, idempotency, state, or audit effects.",
            new OpenApiSchema { Type = JsonSchemaType.String });
        ReplaceHeader(operation, "Sec-Fetch-Site", false,
            "Optional Fetch Metadata. The value cross-site returns 403 ORIGIN_NOT_ALLOWED before endpoint, idempotency, state, or audit effects. Requests without Origin remain compatible with non-browser callers.",
            new OpenApiSchema { Type = JsonSchemaType.String });
        operation.Description = AppendDescription(operation.Description,
            "Operations does not enforce an antiforgery token. Browser CSRF control is exact Origin allowlisting plus rejection of Sec-Fetch-Site: cross-site; CORS is not the authorization control.");
    }

    private static void ApplyOperatorSessionSchema(IDictionary<string, IOpenApiSchema> schemas)
    {
        if (schemas.TryGetValue("OperatorSessionSummaryDto", out var sessionSchema)
            && sessionSchema.Properties is { } properties)
        {
            properties["role"] = EnumSchema(OperatorAuthorization.KnownRoles.ToArray());
            properties["roles"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                MinItems = 1,
                UniqueItems = true,
                Items = EnumSchema(OperatorAuthorization.KnownRoles.ToArray())
            };
            properties["capabilities"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                MinItems = 1,
                UniqueItems = true,
                Items = EnumSchema(OperatorAuthorization.ImplementedCapabilities.ToArray())
            };
            properties["can_write"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Boolean,
                Description = "Derived by the server from the union of valid role capabilities and any valid BreakGlass grant; never accepted from the client."
            };
            properties["can_read_audit"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Boolean,
                Description = "True only when the server-derived capability union contains audit.read."
            };
            sessionSchema.Required!.Add("emergency");
        }

        if (schemas.TryGetValue("OperatorEmergencySessionDto", out var emergencySchema)
            && emergencySchema.Properties is { } emergencyProperties)
        {
            emergencyProperties["approved_by"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                MinItems = 2,
                MaxItems = 2,
                UniqueItems = true,
                Items = new OpenApiSchema { Type = JsonSchemaType.String, MinLength = 1 }
            };
        }
    }

    private static string AppendDescription(string? existing, string addition) =>
        string.IsNullOrWhiteSpace(existing) ? addition : $"{existing}\n\n{addition}";

    private static void ApplyBackupSchemaConstraints(IDictionary<string, IOpenApiSchema> schemas)
    {
        if (schemas.TryGetValue("BackupProfileRecord", out var profileSchema)
            && profileSchema.Properties is { } profileProperties)
        {
            foreach (var propertyName in new[] { "id", "deploymentId" })
            {
                if (profileProperties.TryGetValue(propertyName, out var property)
                    && property is OpenApiSchema concrete)
                {
                    concrete.Type = JsonSchemaType.String;
                    concrete.MinLength = 1;
                    concrete.MaxLength = 200;
                }
            }
            if (profileProperties.TryGetValue("retentionDays", out var retention)
                && retention is OpenApiSchema concreteRetention)
            {
                concreteRetention.Type = JsonSchemaType.Integer;
                concreteRetention.Minimum = "0";
                concreteRetention.Maximum = "3650";
            }
        }

        if (schemas.TryGetValue("BackupProfileUpdateRequest", out var updateSchema)
            && updateSchema.Properties is { } updateProperties
            && updateProperties.TryGetValue("reason", out var reason)
            && reason is OpenApiSchema concreteReason)
        {
            concreteReason.Type = JsonSchemaType.String;
            concreteReason.MinLength = 1;
            concreteReason.MaxLength = 500;
        }
    }

    private static void ApplyTenantDetailSchema(IDictionary<string, IOpenApiSchema> schemas)
    {
        if (!schemas.TryGetValue("TenantDetailDto", out var detailSchema)
            || detailSchema.Properties is not { } properties) return;
        if (properties.TryGetValue("supportGrants", out var supportGrants))
            supportGrants.Description = "Included only when the emergency-aware capability snapshot contains support.read; otherwise empty and support-grant reconciliation is not performed.";
        if (properties.TryGetValue("recentAuditEvents", out var recentAuditEvents))
            recentAuditEvents.Description = "Included only when the caller has tenants.read and the emergency-aware capability snapshot contains audit.read, including a valid BreakGlass grant; otherwise empty.";
    }

    private static void ApplyAuditQueryConstraints(OpenApiOperation operation)
    {
        ReplaceQuerySchema(operation, "operator", 200);
        ReplaceQuerySchema(operation, "action", 200);
        ReplaceQuerySchema(operation, "target", 500);
        ReplaceQuerySchema(operation, "requestId", 200);
        ReplaceQuerySchema(operation, "tenantId", 200);
        ReplaceQuerySchema(operation, "cursor", 8192);
        ReplaceQuerySchema(operation, "sort", 32,
            allowedValues: ["createdAt", "operatorId", "action", "target", "id"]);
        ReplaceQuerySchema(operation, "direction", 8, allowedValues: ["asc", "desc"]);
        ReplaceQuerySchema(operation, "limit", 3, pattern: "^([1-9][0-9]?|100)$");
        ReplaceQuerySchema(operation, "from", 40, pattern: OpsAuditContractLimits.UtcTimestampPattern);
        ReplaceQuerySchema(operation, "to", 40, pattern: OpsAuditContractLimits.UtcTimestampPattern);
    }

    private static void ReplaceQuerySchema(OpenApiOperation operation, string name, int maximumLength,
        string? pattern = null, IReadOnlyList<string>? allowedValues = null)
    {
        if (operation.Parameters is null) return;
        var parameters = operation.Parameters.ToList();
        var index = parameters.FindIndex(candidate =>
            candidate.In == ParameterLocation.Query && string.Equals(candidate.Name, name, StringComparison.Ordinal));
        if (index < 0) return;
        var existing = parameters[index];
        parameters[index] = new OpenApiParameter
        {
            Name = existing.Name,
            In = existing.In,
            Required = existing.Required,
            Description = existing.Description,
            Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                MinLength = 1,
                MaxLength = maximumLength,
                Pattern = pattern,
                Enum = allowedValues?
                    .Select(value => (JsonNode)JsonValue.Create(value)!)
                    .ToArray()
            }
        };
        operation.Parameters = parameters;
    }

    private static void ApplyAuditEvidenceSchema(IDictionary<string, IOpenApiSchema> schemas)
    {
        JsonNode[] Values(params string[] values) => values
            .Select(value => (JsonNode)JsonValue.Create(value)!)
            .ToArray();
        var evidenceKinds = Values("tenant", "grant", "backup", "incident", "observability", "mutation", "unknown");
        schemas["OpsAuditEvidenceKind"] = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Enum = evidenceKinds
        };
        ApplyAuditSummarySchemas(schemas);
        if (!schemas.TryGetValue("OpsAuditEvidenceDto", out var evidenceSchema)
            || evidenceSchema.Properties is not { } properties) return;

        properties["kind"] = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Enum = evidenceKinds
        };
        foreach (var property in new[]
                 {
                     "tenant_id", "grant_id", "profile_id", "backup_set_id", "restore_id", "incident_id",
                     "alert_id", "slo_name", "fingerprint", "service_name", "applicable_silence_id",
                     "sub_action", "mutation_id", "state_kind", "source_audit_id", "source_action"
                 })
            properties[property] = AsNullable(IdentifierSchema());
        foreach (var property in new[] { "approval_ref", "report_ref", "postmortem_ref", "evidence_ref" })
            properties[property] = AsNullable(ReferenceSchema());
        properties["scope"] = NullableEnumSchema("read-only", "diagnostics", "Full", "Tenant");
        properties["decision"] = NullableEnumSchema("created", "approved", "revoked");
        properties["severity"] = NullableEnumSchema("SEV1", "SEV2", "SEV3", "SEV4");
        properties["level"] = NullableEnumSchema("L1", "L2", "L3");
        properties["outcome"] = NullableEnumSchema("applied", "skipped", "conflicting");
        properties["verification_mode"] = NullableEnumSchema("isolated-manifest");
        properties["profile_version"] = AsNullable(new OpenApiSchema
        {
            Type = JsonSchemaType.Integer,
            Minimum = "1"
        });
        properties["components"] = AsNullable(ArraySchema(OpsAuditContractLimits.MaximumComponents,
            EnumSchema("postgres", "postgres_pitr", "rustfs", "keyvault", "offsite", "restore_drills"),
            uniqueItems: true));
        properties["backup_ids"] = AsNullable(ArraySchema(OpsAuditContractLimits.MaximumBackupIds,
            StringSchema(OpsAuditContractLimits.BackupIdLength,
                "^[0-9a-fA-F]{32}(?![\\s\\S])|^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}(?![\\s\\S])"),
            uniqueItems: true));
        properties["evidence_refs"] = AsNullable(ArraySchema(OpsAuditContractLimits.MaximumEvidenceReferences,
            ReferenceSchema()));
        properties["evidence_sha256"] = AsNullable(StringSchema(OpsAuditContractLimits.HashLength,
            OpsAuditContractLimits.Sha256Pattern, OpsAuditContractLimits.HashLength));
        properties["backup_target_sha256"] = AsNullable(StringSchema(OpsAuditContractLimits.HashLength,
            OpsAuditContractLimits.Sha256Pattern, OpsAuditContractLimits.HashLength));
    }

    private static void ApplyAuditSummarySchemas(IDictionary<string, IOpenApiSchema> schemas)
    {
        foreach (var schemaName in new[] { "OpsAuditSummaryDto", "OpsAuditDetailDto" })
        {
            if (!schemas.TryGetValue(schemaName, out var schema) || schema.Properties is not { } properties)
                continue;
            properties["id"] = IdentifierSchema();
            foreach (var property in new[] { "operator_id", "action", "tenant_id", "request_id" })
                properties[property] = AsNullable(IdentifierSchema());
            properties["target"] = AsNullable(StringSchema(OpsAuditContractLimits.IdentifierLength,
                OpsAuditContractLimits.SafeTargetPattern));
            properties["before_status"] = AsNullable(StringSchema(OpsAuditContractLimits.StatusLength));
            properties["after_status"] = AsNullable(StringSchema(OpsAuditContractLimits.StatusLength));
        }
        if (schemas.TryGetValue("OpsAuditDetailDto", out var detail) && detail.Properties is { } detailProperties)
        {
            detailProperties["schema_version"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Integer,
                Minimum = "1",
                Maximum = "1"
            };
            detailProperties["reason_sha256"] = AsNullable(StringSchema(OpsAuditContractLimits.HashLength,
                OpsAuditContractLimits.Sha256Pattern, OpsAuditContractLimits.HashLength));
        }
    }

    private static OpenApiSchema StringSchema(int maximumLength, string? pattern = null, int? minimumLength = null) =>
        new()
        {
            Type = JsonSchemaType.String,
            MinLength = minimumLength ?? 1,
            MaxLength = maximumLength,
            Pattern = pattern
        };

    private static OpenApiSchema IdentifierSchema() =>
        StringSchema(OpsAuditContractLimits.IdentifierLength, OpsAuditContractLimits.SafeIdentifierPattern);

    private static OpenApiSchema ReferenceSchema() =>
        StringSchema(OpsAuditContractLimits.EvidenceReferenceLength, OpsAuditContractLimits.SafeReferencePattern);

    private static OpenApiSchema AsNullable(OpenApiSchema schema)
    {
        schema.Type |= JsonSchemaType.Null;
        return schema;
    }

    private static OpenApiSchema EnumSchema(params string[] values) => new()
    {
        Type = JsonSchemaType.String,
        Enum = values.Select(value => (JsonNode)JsonValue.Create(value)!).ToArray()
    };

    private static OpenApiSchema NullableEnumSchema(params string[] values)
    {
        return new OpenApiSchema
        {
            Type = JsonSchemaType.String | JsonSchemaType.Null,
            Enum = values.Select(value => (JsonNode)JsonValue.Create(value)!).Append<JsonNode>(null!).ToArray()
        };
    }

    private static OpenApiSchema ArraySchema(int maximumItems, OpenApiSchema items, bool uniqueItems = false) => new()
    {
        Type = JsonSchemaType.Array,
        MinItems = 1,
        MaxItems = maximumItems,
        UniqueItems = uniqueItems,
        Items = items
    };

    private static void ApplyToOpsMutation(string path, OpenApiOperation operation)
    {
        if (!string.Equals(path, "/ops/backup-profile/validate", StringComparison.OrdinalIgnoreCase))
        {
            AddRequiredHeader(operation, "Idempotency-Key",
                "Required for Ops mutations. Reuse the same 1-200 character key when retrying the same logical request.",
                new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    MinLength = 1,
                    MaxLength = 200
                });
            AddReplayHeader(operation);
        }
        if (path is "/ops/tenants/{id}/status" or "/ops/backup-profile" or "/ops/observability/slos/{name}")
        {
            AddRequiredHeader(operation, "If-Match",
                "Required strong ETag containing the expected positive integer resource version.",
                new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    MinLength = 3,
                    MaxLength = 12,
                    Pattern = StrongETagPattern
                });
        }
        else if (path.Equals("/ops/observability/slos", StringComparison.OrdinalIgnoreCase))
        {
            ReplaceHeader(operation, "If-Match", false,
                "Required when updating an existing SLO. Omit when creating a new SLO name; stale versions return 412 VERSION_CONFLICT.",
                new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    MinLength = 3,
                    MaxLength = 12,
                    Pattern = StrongETagPattern
                });
        }
    }

    private static void AddRequestId(OpenApiOperation operation)
    {
        ReplaceHeader(operation, OpsRequestIdMiddleware.HeaderName, false,
            "Optional request correlation ID. Invalid or missing values are replaced with a generated ID.",
            RequestIdSchema());
    }

    private static void AddResponseHeaders(OpenApiOperation operation)
    {
        if (operation.Responses is not { } responses) return;
        foreach (var response in responses.Values)
        {
            if (response is null) continue;
            AddResponseHeader(response, OpsRequestIdMiddleware.HeaderName,
                "Request correlation ID used by logs, audit records, and error payloads.", RequestIdSchema());
        }
    }

    private static void AddReplayHeader(OpenApiOperation operation)
    {
        if (operation.Responses is not { } responses) return;
        foreach (var (status, response) in responses)
        {
            if (response is null || !status.StartsWith("2", StringComparison.Ordinal)) continue;
            AddResponseHeader(response, "Idempotency-Replayed",
                "True when the response was replayed from a completed idempotency record.",
                new OpenApiSchema { Type = JsonSchemaType.String });
        }
    }

    private static void AddResponseHeader(IOpenApiResponse response, string name, string description, OpenApiSchema schema)
    {
        if (response is OpenApiResponse concrete)
        {
            concrete.Headers ??= new Dictionary<string, IOpenApiHeader>();
            concrete.Headers[name] = new OpenApiHeader { Description = description, Schema = schema };
            return;
        }
        if (response.Headers is { } headers)
            headers[name] = new OpenApiHeader { Description = description, Schema = schema };
    }

    private static void AddRequiredHeader(OpenApiOperation operation, string name, string description, OpenApiSchema schema) =>
        ReplaceHeader(operation, name, true, description, schema);

    private static void ReplaceHeader(OpenApiOperation operation, string name, bool required,
        string description, OpenApiSchema schema)
    {
        operation.Parameters ??= [];
        var existingIndex = operation.Parameters.ToList().FindIndex(parameter =>
            parameter.In == ParameterLocation.Header
            && string.Equals(parameter.Name, name, StringComparison.OrdinalIgnoreCase));
        var parameter = new OpenApiParameter
        {
            Name = name,
            In = ParameterLocation.Header,
            Required = required,
            Description = description,
            Schema = schema
        };
        if (existingIndex >= 0) operation.Parameters[existingIndex] = parameter;
        else operation.Parameters.Add(parameter);
    }

    private static OpenApiSchema RequestIdSchema() => new()
    {
        Type = JsonSchemaType.String,
        MinLength = 1,
        MaxLength = OpsRequestIdMiddleware.MaximumLength,
        Pattern = RequestIdPattern
    };
}
