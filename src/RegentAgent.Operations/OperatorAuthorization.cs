using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using RegentAgent.Contracts.Identity;
using RegentAgent.Storage;

namespace RegentAgent.Operations;

public static class OperatorAuthorization
{
    public const string SessionReadCapability = "ops.session.read";
    public const string TenantsReadCapability = "tenants.read";
    public const string TenantsWriteCapability = "tenants.write";
    public const string SupportReadCapability = "support.read";
    public const string SupportWriteCapability = "support.write";
    public const string PlatformReadCapability = "platform.read";
    public const string PlatformWriteCapability = "platform.write";
    public const string ObservabilityReadCapability = "observability.read";
    public const string ObservabilityWriteCapability = "observability.write";
    public const string BackupsReadCapability = "backups.read";
    public const string BackupsWriteCapability = "backups.write";
    public const string RestoresRequestCapability = "restores.request";
    public const string RestoresApproveCapability = "restores.approve";
    public const string AuditReadCapability = "audit.read";

    public const string SessionPolicyName = "Operator:ops.session.read";
    public const string TenantsReadPolicyName = "Operator:tenants.read";
    public const string TenantsWritePolicyName = "Operator:tenants.write";
    public const string SupportReadPolicyName = "Operator:support.read";
    public const string SupportWritePolicyName = "Operator:support.write";
    public const string PlatformReadPolicyName = "Operator:platform.read";
    public const string PlatformWritePolicyName = "Operator:platform.write";
    public const string ObservabilityReadPolicyName = "Operator:observability.read";
    public const string ObservabilityWritePolicyName = "Operator:observability.write";
    public const string BackupsReadPolicyName = "Operator:backups.read";
    public const string BackupsWritePolicyName = "Operator:backups.write";
    public const string RestoresRequestPolicyName = "Operator:restores.request";
    public const string RestoresApprovePolicyName = "Operator:restores.approve";
    public const string AuditReadPolicyName = "Operator:audit.read";

    public static IReadOnlyList<string> KnownRoles { get; } =
        ["SRE", "Ops Viewer", "OperationsAdmin", "TenantAdmin", "SecurityAuditor", "BillingAdmin", "BreakGlassOperator"];

    public static IReadOnlyList<string> ImplementedCapabilities { get; } =
    [
        SessionReadCapability, TenantsReadCapability, TenantsWriteCapability, SupportReadCapability,
        SupportWriteCapability, PlatformReadCapability, PlatformWriteCapability, ObservabilityReadCapability,
        ObservabilityWriteCapability, BackupsReadCapability, BackupsWriteCapability, RestoresRequestCapability,
        RestoresApproveCapability, AuditReadCapability
    ];

    private static readonly Dictionary<string, string[]> CapabilitiesByRole = new(StringComparer.Ordinal)
    {
        ["Ops Viewer"] = [SessionReadCapability, TenantsReadCapability, SupportReadCapability, PlatformReadCapability,
            ObservabilityReadCapability, BackupsReadCapability],
        ["TenantAdmin"] = [SessionReadCapability, TenantsReadCapability, TenantsWriteCapability],
        ["SRE"] = ImplementedCapabilities.ToArray(),
        ["OperationsAdmin"] = ImplementedCapabilities.ToArray(),
        ["SecurityAuditor"] = [SessionReadCapability, SupportReadCapability, PlatformReadCapability,
            ObservabilityReadCapability, AuditReadCapability],
        ["BillingAdmin"] = [SessionReadCapability],
        ["BreakGlassOperator"] = [SessionReadCapability]
    };

    public static string PolicyFor(string capability) => $"Operator:{capability}";

    public static string PolicyForEndpoint(string route, string method)
    {
        if (route.Equals("/ops/auth/me", StringComparison.OrdinalIgnoreCase)) return SessionPolicyName;
        if (route.StartsWith("/ops/audit", StringComparison.OrdinalIgnoreCase)) return AuditReadPolicyName;
        if (route.StartsWith("/ops/tenants", StringComparison.OrdinalIgnoreCase))
            return HttpMethods.IsGet(method) ? TenantsReadPolicyName : TenantsWritePolicyName;
        if (route.StartsWith("/ops/support-grants", StringComparison.OrdinalIgnoreCase))
            return HttpMethods.IsGet(method) ? SupportReadPolicyName : SupportWritePolicyName;
        if (route.StartsWith("/ops/restores", StringComparison.OrdinalIgnoreCase))
            return route.EndsWith("/approve", StringComparison.OrdinalIgnoreCase)
                ? RestoresApprovePolicyName
                : HttpMethods.IsGet(method) ? BackupsReadPolicyName : RestoresRequestPolicyName;
        if (route.StartsWith("/ops/backup", StringComparison.OrdinalIgnoreCase))
            return HttpMethods.IsGet(method) ? BackupsReadPolicyName : BackupsWritePolicyName;
        if (route.StartsWith("/ops/observability", StringComparison.OrdinalIgnoreCase))
            return HttpMethods.IsGet(method) ? ObservabilityReadPolicyName : ObservabilityWritePolicyName;
        if (route.StartsWith("/ops/status", StringComparison.OrdinalIgnoreCase)
            || route.StartsWith("/ops/incidents", StringComparison.OrdinalIgnoreCase))
            return HttpMethods.IsGet(method) ? PlatformReadPolicyName : PlatformWritePolicyName;
        throw new InvalidOperationException($"Unmapped Ops endpoint {method} {route}.");
    }

    public static string[] Roles(ClaimsPrincipal user) =>
        TryGetRoles(user, out var roles) ? roles : [];

    public static bool CanWrite(IEnumerable<string> roles) =>
        CanWriteCapabilities(CapabilitiesForRoles(roles));

    public static bool CanWriteCapabilities(IEnumerable<string> capabilities) =>
        capabilities.Any(IsWriteCapability);

    public static bool CanReadAudit(IEnumerable<string> roles) =>
        CapabilitiesForRoles(roles).Contains(AuditReadCapability);

    public static IReadOnlyList<string> CapabilitiesForRoles(IEnumerable<string> roles)
    {
        var capabilities = new HashSet<string>(StringComparer.Ordinal);
        foreach (var role in roles)
        {
            if (!CapabilitiesByRole.TryGetValue(role, out var roleCapabilities)) return [];
            foreach (var capability in roleCapabilities) capabilities.Add(capability);
        }
        return ImplementedCapabilities.Where(capabilities.Contains).ToArray();
    }

    public static async Task<OperatorAuthorizationSnapshot> GetSnapshotAsync(ClaimsPrincipal user,
        OperatorEmergencyGrants? emergencyGrants, CancellationToken cancellationToken)
    {
        if (!TryGetRoles(user, out var roles)) return new([], null);
        var capabilities = new HashSet<string>(StringComparer.Ordinal) { SessionReadCapability };
        foreach (var role in roles)
        {
            if (role.Equals("BreakGlassOperator", StringComparison.Ordinal)) continue;
            foreach (var capability in CapabilitiesByRole[role]) capabilities.Add(capability);
        }

        OperatorEmergencySessionDto? emergency = null;
        if (roles.Contains("BreakGlassOperator", StringComparer.Ordinal) && emergencyGrants is not null)
        {
            emergency = await emergencyGrants.GetValidAsync(user, cancellationToken);
            if (emergency is not null)
                foreach (var capability in ImplementedCapabilities) capabilities.Add(capability);
        }

        return new(ImplementedCapabilities.Where(capabilities.Contains).ToArray(), emergency);
    }

    public static void Configure(AuthorizationOptions options)
    {
        foreach (var capability in ImplementedCapabilities)
            options.AddPolicy(PolicyFor(capability), policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new OperatorCapabilityRequirement(capability)));
    }

    private static bool IsWriteCapability(string capability) =>
        capability.EndsWith(".write", StringComparison.Ordinal)
        || capability is RestoresRequestCapability or RestoresApproveCapability;

    private static bool TryGetRoles(ClaimsPrincipal user, out string[] roles)
    {
        roles = [];
        if (user.Identity?.IsAuthenticated != true
            || !HasSingleNonBlankValue(user, ClaimTypes.NameIdentifier)
            || !HasSingleNonBlankValue(user, ClaimTypes.Email)
            || !HasSingleNonBlankValue(user, ClaimTypes.Name)
            || !HasSingleNonBlankValue(user, "auth_method")
            || !HasSingleNonBlankValue(user, "session_kind")
            || !user.FindAll("session_kind").Any(claim => claim.Value.Equals("Operator", StringComparison.OrdinalIgnoreCase)))
            return false;

        var claims = user.FindAll(ClaimTypes.Role).ToArray();
        if (claims.Length == 0) return false;
        var canonical = new List<string>(claims.Length);
        foreach (var claim in claims)
        {
            if (string.IsNullOrWhiteSpace(claim.Value)) return false;
            if (!KnownRoles.Contains(claim.Value, StringComparer.Ordinal)
                || canonical.Contains(claim.Value, StringComparer.Ordinal)) return false;
            canonical.Add(claim.Value);
        }
        roles = canonical.ToArray();
        return true;
    }

    private static bool HasSingleNonBlankValue(ClaimsPrincipal user, string claimType)
    {
        var values = user.FindAll(claimType).ToArray();
        return values.Length == 1 && !string.IsNullOrWhiteSpace(values[0].Value);
    }
}

public sealed record OperatorAuthorizationSnapshot(IReadOnlyList<string> Capabilities,
    OperatorEmergencySessionDto? Emergency);

public sealed record OperatorCapabilityRequirement(string Capability) : IAuthorizationRequirement;

public sealed class OperatorCapabilityHandler(
    OperatorEmergencyGrants emergencyGrants) : AuthorizationHandler<OperatorCapabilityRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context,
        OperatorCapabilityRequirement requirement)
    {
        var snapshot = await OperatorAuthorization.GetSnapshotAsync(context.User, emergencyGrants,
            (context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None);
        if (snapshot.Capabilities.Contains(requirement.Capability, StringComparer.Ordinal))
            context.Succeed(requirement);
    }
}

public sealed record OperatorEmergencyGrantRecord(
    string Id,
    string OperatorId,
    string Reason,
    DateTimeOffset GrantedAt,
    DateTimeOffset ExpiresAt,
    string ApprovedBy1,
    string ApprovedBy2,
    bool StepUpVerified,
    string Status);

public sealed class OperatorEmergencyGrants(
    JsonDocumentStore<OperatorEmergencyGrantRecord> store,
    TimeProvider clock)
{
    public async Task<OperatorEmergencySessionDto?> GetValidAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var grantIds = user.FindAll("emergency_grant_id").ToArray();
        if (grantIds.Length != 1 || string.IsNullOrWhiteSpace(grantIds[0].Value)) return null;
        var operatorId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(operatorId)) return null;
        var grant = await store.GetAsync(grantIds[0].Value, cancellationToken);
        var now = clock.GetUtcNow();
        if (grant is null
            || !grant.Id.Equals(grantIds[0].Value, StringComparison.Ordinal)
            || !grant.OperatorId.Equals(operatorId, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(grant.Reason)
            || grant.GrantedAt > now
            || grant.GrantedAt >= grant.ExpiresAt
            || grant.ExpiresAt <= now
            || grant.ExpiresAt > grant.GrantedAt.AddMinutes(30)
            || string.IsNullOrWhiteSpace(grant.ApprovedBy1)
            || string.IsNullOrWhiteSpace(grant.ApprovedBy2)
            || grant.ApprovedBy1.Equals(grant.ApprovedBy2, StringComparison.OrdinalIgnoreCase)
            || grant.ApprovedBy1.Equals(operatorId, StringComparison.OrdinalIgnoreCase)
            || grant.ApprovedBy2.Equals(operatorId, StringComparison.OrdinalIgnoreCase)
            || !grant.StepUpVerified
            || !grant.Status.Equals("Active", StringComparison.OrdinalIgnoreCase))
            return null;

        return new OperatorEmergencySessionDto(grant.ExpiresAt, grant.Reason,
            [grant.ApprovedBy1, grant.ApprovedBy2]);
    }
}
