using RegentAgent.Contracts.Identity;

namespace RegentAgent.ControlPlane.Identity;

public static class FrontendCallbackRedirect
{
    public static string Resolve(string? configuredUrl, bool production)
    {
        if (!production)
            return string.IsNullOrWhiteSpace(configuredUrl) ? "http://localhost:5173" : configuredUrl;

        if (string.IsNullOrWhiteSpace(configuredUrl))
            throw new InvalidOperationException("Production ControlPlane requires Frontend:TenantUrl.");
        FrontendOriginPolicy.ValidateExactOrigins([configuredUrl], true, "Frontend:TenantUrl",
            "http://localhost:4173", "https://localhost:4173");
        if (new Uri(configuredUrl, UriKind.Absolute).IsLoopback)
            throw new InvalidOperationException("Production Frontend:TenantUrl must not use a loopback host.");
        return configuredUrl;
    }
}
