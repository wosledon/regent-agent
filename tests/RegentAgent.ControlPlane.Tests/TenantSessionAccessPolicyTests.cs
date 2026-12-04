using Microsoft.AspNetCore.Http;
using RegentAgent.ControlPlane.Application;
using RegentAgent.ControlPlane.Identity;
using Xunit;

namespace RegentAgent.ControlPlane.Tests;

public sealed class TenantSessionAccessPolicyTests
{
    [Theory]
    [InlineData("Standard", "[]", false)]
    [InlineData("standard", "[]", false)]
    [InlineData("Standard", "[\"account.access\"]", true)]
    [InlineData("Standard", "[\"sso.restore\",\"account.access\"]", true)]
    [InlineData("Emergency", "[]", true)]
    [InlineData("Restricted", "[\"sso.restore\"]", true)]
    [InlineData("Standard", "", true)]
    [InlineData("Standard", "{invalid", true)]
    [InlineData("Standard", "[\" \"]", true)]
    public void Restriction_matches_session_kind_and_validated_allowlist(string sessionKind, string allowedActionsJson,
        bool expected)
    {
        var session = new AuthSessionRecord { SessionKind = sessionKind, AllowedActionsJson = allowedActionsJson };

        Assert.Equal(expected, TenantSessionAccessPolicy.IsRestricted(session));
        Assert.Equal(!expected, TenantSessionAccessPolicy.CanUseRealtime(session));
    }

    [Fact]
    public void Allowed_actions_are_safe_ordinal_and_deterministic()
    {
        var session = new AuthSessionRecord
        {
            SessionKind = "Standard",
            AllowedActionsJson = "[\"account.access\",\"sso.restore\",\"account.access\"]"
        };

        Assert.Equal(["account.access", "sso.restore"], TenantSessionAccessPolicy.GetAllowedActions(session));
        Assert.True(TenantSessionAccessPolicy.RequestAllowed(session,
            new PathString("/v1/tenants/11111111-1111-1111-1111-111111111111/authentication-policy"),
            HttpMethods.Get, Guid.Parse("11111111-1111-1111-1111-111111111111")));
        Assert.False(TenantSessionAccessPolicy.RequestAllowed(session,
            new PathString("/v1/tenants/11111111-1111-1111-1111-111111111111/authentication-policy"),
            HttpMethods.Get, Guid.Parse("22222222-2222-2222-2222-222222222222")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[null]")]
    [InlineData("[42]")]
    [InlineData("[\"sso.restore\",\" \"]")]
    [InlineData("{invalid")]
    public void Malformed_allowlists_fail_closed_without_exposing_values(string allowedActionsJson)
    {
        var session = new AuthSessionRecord { SessionKind = "Standard", AllowedActionsJson = allowedActionsJson };

        Assert.True(TenantSessionAccessPolicy.IsRestricted(session));
        Assert.Empty(TenantSessionAccessPolicy.GetAllowedActions(session));
        Assert.False(TenantSessionAccessPolicy.RequestAllowed(session, new PathString("/auth/me"),
            HttpMethods.Get, Guid.NewGuid()));
    }

    [Fact]
    public void Action_matching_is_ordinal_and_does_not_trim_or_ignore_case()
    {
        var session = new AuthSessionRecord { SessionKind = "Emergency", AllowedActionsJson = "[\"sso.restore \"]" };
        var tenantId = Guid.NewGuid();
        var path = new PathString($"/v1/tenants/{tenantId}/authentication-policy");

        Assert.False(TenantSessionAccessPolicy.RequestAllowed(session, path, HttpMethods.Get, tenantId));
    }
}
