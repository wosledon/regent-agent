using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace RegentAgent.Operations.Tests;

public sealed partial class OperationsApiTests
{
    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Real_audit_responses_conform_to_generated_openapi_schema_and_nullability()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var createdAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        var backupId = Guid.NewGuid().ToString("N");
        await SeedAuditsAsync(factory,
            AuditRecord("nullable:audit", createdAt, action: "custom.action", target: "api:latency"),
            AuditRecord("grant:audit", createdAt.AddSeconds(1), action: "support_grant.approved",
                target: "grant:alpha", details: new Dictionary<string, string?>
                {
                    ["tenant_id"] = "tenant:alpha",
                    ["grant_id"] = "grant:alpha",
                    ["approval_ref"] = "approval:alpha",
                    ["scope"] = "read-only"
                }),
            AuditRecord("backup:audit", createdAt.AddSeconds(2), action: "backup.restore_verified",
                target: Guid.NewGuid().ToString(), details: new Dictionary<string, string?>
                {
                    ["tenant_id"] = "tenant:alpha",
                    ["profile_id"] = "profile:alpha",
                    ["profile_version"] = "7",
                    ["components"] = "rustfs,keyvault",
                    ["backup_ids"] = backupId,
                    ["evidence_sha256"] = new string('a', 64),
                    ["verification_mode"] = "isolated-manifest",
                    ["target_ref"] = "s3://bucket/target",
                    ["report_ref"] = "evidence://restore/report"
                }));

        using var openApiResponse = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApiResponse.StatusCode);
        using var openApi = JsonDocument.Parse(await openApiResponse.Content.ReadAsStringAsync());
        var schemas = openApi.RootElement.GetProperty("components").GetProperty("schemas");
        var summaryProperties = schemas.GetProperty("OpsAuditSummaryDto").GetProperty("properties");
        AssertNullableType(summaryProperties.GetProperty("operator_id"), "string");
        AssertNullableType(summaryProperties.GetProperty("target"), "string");
        AssertNullableType(summaryProperties.GetProperty("before_status"), "string");
        var detailProperties = schemas.GetProperty("OpsAuditDetailDto").GetProperty("properties");
        AssertNullableType(detailProperties.GetProperty("reason_sha256"), "string");
        var evidenceProperties = schemas.GetProperty("OpsAuditEvidenceDto").GetProperty("properties");
        AssertNullableType(evidenceProperties.GetProperty("profile_version"), "integer");
        AssertNullableType(evidenceProperties.GetProperty("components"), "array");
        AssertNullableType(evidenceProperties.GetProperty("backup_ids"), "array");
        AssertNullableType(evidenceProperties.GetProperty("evidence_refs"), "array");
        AssertNullableEnum(evidenceProperties.GetProperty("scope"), "read-only");
        AssertNullableEnum(evidenceProperties.GetProperty("decision"), "approved");
        AssertNullableEnum(evidenceProperties.GetProperty("verification_mode"), "isolated-manifest");

        using var list = await client.GetAsync("/ops/audit?limit=100&sort=id&direction=asc");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var listDocument = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        ValidateJson(listDocument.RootElement, ResponseSchema(openApi, "/ops/audit"), openApi.RootElement, "$");

        foreach (var id in new[] { "nullable:audit", "grant:audit", "backup:audit" })
        {
            using var detail = await client.GetAsync($"/ops/audit/{Uri.EscapeDataString(id)}");
            Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
            using var detailDocument = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());
            ValidateJson(detailDocument.RootElement, ResponseSchema(openApi, "/ops/audit/{id}"), openApi.RootElement, $"$[{id}]");
        }
    }

    private static JsonElement ResponseSchema(JsonDocument document, string path) =>
        document.RootElement.GetProperty("paths").GetProperty(path).GetProperty("get").GetProperty("responses")
            .GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema");

    private static void AssertNullableType(JsonElement schema, string expectedType)
    {
        var type = schema.GetProperty("type");
        var types = type.ValueKind == JsonValueKind.Array
            ? type.EnumerateArray().Select(item => item.GetString()!).ToArray()
            : [type.GetString()!];
        Assert.Contains(expectedType, types);
        Assert.Contains("null", types);
    }

    private static void AssertNullableEnum(JsonElement schema, string expectedValue)
    {
        AssertNullableType(schema, "string");
        var values = schema.GetProperty("enum").EnumerateArray().ToArray();
        Assert.Contains(values, value => value.ValueKind == JsonValueKind.String && value.GetString() == expectedValue);
        Assert.Contains(values, value => value.ValueKind == JsonValueKind.Null);
    }

    private static void ValidateJson(JsonElement value, JsonElement schema, JsonElement document, string path)
    {
        if (schema.TryGetProperty("$ref", out var reference))
        {
            ValidateJson(value, ResolveReference(document, reference.GetString()!), document, path);
            return;
        }
        if (schema.TryGetProperty("allOf", out var allOf))
            foreach (var item in allOf.EnumerateArray()) ValidateJson(value, item, document, path);
        if (schema.TryGetProperty("type", out var type))
        {
            var allowedTypes = type.ValueKind == JsonValueKind.Array
                ? type.EnumerateArray().Select(item => item.GetString()!).ToArray()
                : [type.GetString()!];
            Assert.True(TypeMatches(value, allowedTypes),
                $"{path}: JSON kind {value.ValueKind} does not match types {string.Join(',', allowedTypes)}.");
        }
        if (schema.TryGetProperty("enum", out var enumValues))
            Assert.Contains(enumValues.EnumerateArray(), candidate => JsonElementsEqual(value, candidate));
        if (value.ValueKind == JsonValueKind.Null) return;

        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                ValidateObject(value, schema, document, path);
                break;
            case JsonValueKind.Array:
                ValidateArray(value, schema, document, path);
                break;
            case JsonValueKind.String:
                ValidateString(value, schema, path);
                break;
            case JsonValueKind.Number:
                ValidateNumber(value, schema, path);
                break;
        }
    }

    private static void ValidateObject(JsonElement value, JsonElement schema, JsonElement document, string path)
    {
        if (schema.TryGetProperty("required", out var required))
            foreach (var property in required.EnumerateArray())
                Assert.True(value.TryGetProperty(property.GetString()!, out _),
                    $"{path}: required property {property.GetString()} is missing.");
        if (!schema.TryGetProperty("properties", out var properties)) return;
        foreach (var property in value.EnumerateObject())
        {
            if (!properties.TryGetProperty(property.Name, out var propertySchema))
            {
                Assert.False(schema.TryGetProperty("additionalProperties", out var additional)
                             && additional.ValueKind == JsonValueKind.False,
                    $"{path}: unexpected property {property.Name}.");
                continue;
            }
            ValidateJson(property.Value, propertySchema, document, $"{path}.{property.Name}");
        }
    }

    private static void ValidateArray(JsonElement value, JsonElement schema, JsonElement document, string path)
    {
        if (schema.TryGetProperty("minItems", out var minItems))
            Assert.True(value.GetArrayLength() >= minItems.GetInt32(), $"{path}: too few items.");
        if (schema.TryGetProperty("maxItems", out var maxItems))
            Assert.True(value.GetArrayLength() <= maxItems.GetInt32(), $"{path}: too many items.");
        if (schema.TryGetProperty("uniqueItems", out var uniqueItems) && uniqueItems.GetBoolean())
        {
            var items = value.EnumerateArray().Select(item => item.GetRawText()).ToArray();
            Assert.Equal(items.Length, items.Distinct(StringComparer.Ordinal).Count());
        }
        if (!schema.TryGetProperty("items", out var itemsSchema)) return;
        var index = 0;
        foreach (var item in value.EnumerateArray())
            ValidateJson(item, itemsSchema, document, $"{path}[{index++}]");
    }

    private static void ValidateString(JsonElement value, JsonElement schema, string path)
    {
        var text = value.GetString()!;
        if (schema.TryGetProperty("minLength", out var minLength))
            Assert.True(text.Length >= minLength.GetInt32(), $"{path}: string is too short.");
        if (schema.TryGetProperty("maxLength", out var maxLength))
            Assert.True(text.Length <= maxLength.GetInt32(), $"{path}: string is too long.");
        if (schema.TryGetProperty("pattern", out var pattern))
            Assert.True(Regex.IsMatch(text, pattern.GetString()!), $"{path}: string does not match pattern.");
    }

    private static void ValidateNumber(JsonElement value, JsonElement schema, string path)
    {
        var number = value.GetDecimal();
        if (schema.TryGetProperty("minimum", out var minimum))
            Assert.True(number >= minimum.GetDecimal(), $"{path}: number is below minimum.");
        if (schema.TryGetProperty("maximum", out var maximum))
            Assert.True(number <= maximum.GetDecimal(), $"{path}: number is above maximum.");
    }

    private static bool TypeMatches(JsonElement value, IReadOnlyList<string> allowedTypes)
    {
        var actualType = value.ValueKind switch
        {
            JsonValueKind.Null => "null",
            JsonValueKind.Object => "object",
            JsonValueKind.Array => "array",
            JsonValueKind.String => "string",
            JsonValueKind.Number => IsInteger(value) ? "integer" : "number",
            JsonValueKind.True or JsonValueKind.False => "boolean",
            _ => value.ValueKind.ToString()
        };
        return allowedTypes.Contains(actualType, StringComparer.Ordinal)
               || actualType == "integer" && allowedTypes.Contains("number", StringComparer.Ordinal);
    }

    private static bool IsInteger(JsonElement value) =>
        value.TryGetInt64(out _) || value.TryGetDecimal(out var number) && number == decimal.Truncate(number);

    private static bool JsonElementsEqual(JsonElement left, JsonElement right) =>
        left.ValueKind == right.ValueKind && (left.ValueKind == JsonValueKind.Null
            || left.GetRawText() == right.GetRawText());

    private static JsonElement ResolveReference(JsonElement document, string reference)
    {
        var pointer = reference.TrimStart('#', '/');
        var current = document;
        foreach (var segment in pointer.Split('/', StringSplitOptions.RemoveEmptyEntries))
            current = current.GetProperty(segment.Replace("~1", "/", StringComparison.Ordinal)
                .Replace("~0", "~", StringComparison.Ordinal));
        return current;
    }
}
