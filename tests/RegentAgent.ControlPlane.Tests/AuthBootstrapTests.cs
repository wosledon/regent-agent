using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using RegentAgent.Contracts.Identity;
using RegentAgent.Operations;
using Xunit;

namespace RegentAgent.ControlPlane.Tests;

public sealed class AuthBootstrapTests
{
    [Fact]
    public void Operator_authorization_registers_every_implemented_capability_policy()
    {
        var options = new AuthorizationOptions();
        OperatorAuthorization.Configure(options);

        Assert.Equal(
            ["SRE", "Ops Viewer", "OperationsAdmin", "TenantAdmin", "SecurityAuditor", "BillingAdmin", "BreakGlassOperator"],
            OperatorAuthorization.KnownRoles);
        foreach (var capability in OperatorAuthorization.ImplementedCapabilities)
        {
            var policy = options.GetPolicy(OperatorAuthorization.PolicyFor(capability));
            Assert.NotNull(policy);
            Assert.Contains(policy.Requirements, requirement => requirement is OperatorCapabilityRequirement);
            Assert.Contains(policy.Requirements, requirement => requirement is DenyAnonymousAuthorizationRequirement);
        }
    }

    [Theory]
    [InlineData("Ops Viewer", false, false)]
    [InlineData("TenantAdmin", true, false)]
    [InlineData("SRE", true, true)]
    [InlineData("OperationsAdmin", true, true)]
    [InlineData("SecurityAuditor", false, true)]
    [InlineData("BillingAdmin", false, false)]
    [InlineData("BreakGlassOperator", false, false)]
    public void Operator_role_matrix_is_explicit_and_does_not_infer_writes(string role, bool canWrite, bool canReadAudit)
    {
        var capabilities = OperatorAuthorization.CapabilitiesForRoles([role]);

        Assert.Contains(OperatorAuthorization.SessionReadCapability, capabilities);
        Assert.Equal(canWrite, OperatorAuthorization.CanWrite([role]));
        Assert.Equal(canReadAudit, OperatorAuthorization.CanReadAudit([role]));
        Assert.DoesNotContain(capabilities, capability => capability == "billing.write");
        if (role is "SecurityAuditor" or "BillingAdmin" or "BreakGlassOperator")
            Assert.DoesNotContain(capabilities, capability => capability.EndsWith(".write", StringComparison.Ordinal));
    }

    [Fact]
    public void Operator_role_union_is_exact_and_unknown_roles_fail_closed()
    {
        Assert.Equal(OperatorAuthorization.CapabilitiesForRoles(["SRE"]),
            OperatorAuthorization.CapabilitiesForRoles(["Ops Viewer", "SRE"]));
        var union = OperatorAuthorization.CapabilitiesForRoles(["TenantAdmin", "SecurityAuditor"]);
        Assert.Equal(union, OperatorAuthorization.CapabilitiesForRoles(["SecurityAuditor", "TenantAdmin"]));
        Assert.Contains(OperatorAuthorization.TenantsWriteCapability, union);
        Assert.Contains(OperatorAuthorization.AuditReadCapability, union);
        Assert.DoesNotContain(OperatorAuthorization.SupportWriteCapability, union);
        Assert.Empty(OperatorAuthorization.CapabilitiesForRoles(["UnknownRole"]));
        Assert.Empty(OperatorAuthorization.CapabilitiesForRoles(["SRE", "UnknownRole"]));
        Assert.Empty(OperatorAuthorization.CapabilitiesForRoles(["sre"]));
        Assert.Empty(OperatorAuthorization.CapabilitiesForRoles(["Sre"]));
        Assert.Empty(OperatorAuthorization.CapabilitiesForRoles(["operationsadmin"]));
        Assert.Empty(OperatorAuthorization.CapabilitiesForRoles(["TenantAdmin", "securityauditor"]));
    }

    [Fact]
    public void Operator_emergency_summary_member_is_required_but_nullable()
    {
        var emergency = Assert.Single(typeof(OperatorSessionSummaryDto).GetConstructors()
            .SelectMany(constructor => constructor.GetParameters()), parameter => parameter.Name == "Emergency");

        Assert.False(emergency.IsOptional);
        Assert.Equal(typeof(OperatorEmergencySessionDto),
            Nullable.GetUnderlyingType(emergency.ParameterType) ?? emergency.ParameterType);
    }

    [Fact]
    public void Operator_bootstrap_summary_has_no_tenant_or_session_identifier()
    {
        var summary = new OperatorSessionSummaryDto(
            "operator@example.test",
            "Demo Operator",
            "SRE",
            "Cookie",
            "Operator",
            ["ops.session.read"],
            "operator-42",
            ["SRE"],
            true,
            true,
            null);

        using var document = JsonDocument.Parse(JsonSerializer.Serialize(summary, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var root = document.RootElement;

        Assert.Equal(new[] { "email", "display_name", "role", "auth_method", "session_kind", "capabilities", "operator_id", "roles", "can_write", "can_read_audit", "emergency" },
            root.EnumerateObject().Select(property => property.Name));
        Assert.Equal("operator-42", root.GetProperty("operator_id").GetString());
        Assert.Equal("""["SRE"]""", root.GetProperty("roles").GetRawText());
        Assert.True(root.GetProperty("can_write").GetBoolean());
        Assert.True(root.GetProperty("can_read_audit").GetBoolean());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("emergency").ValueKind);
        Assert.False(root.TryGetProperty("tenant_id", out _));
        Assert.False(root.TryGetProperty("session_id", out _));
    }
}
