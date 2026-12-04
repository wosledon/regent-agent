using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Net.Http.Headers;

namespace RegentAgent.Operations;

internal static class OpsTelemetryContract
{
    public const string Path = "/telemetry/browser";

    public static bool IsPost(HttpContext context)
    {
        if (!HttpMethods.IsPost(context.Request.Method)) return false;
        if (context.GetEndpoint() is RouteEndpoint endpoint
            && string.Equals(endpoint.RoutePattern.RawText, Path, StringComparison.OrdinalIgnoreCase))
            return true;
        return string.Equals(context.Request.Path.Value?.TrimEnd('/'), Path, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsJsonContentType(string? contentType)
    {
        if (!MediaTypeHeaderValue.TryParse(contentType, out var mediaType)) return false;
        var value = mediaType.MediaType.ToString();
        return value.Equals("application/json", StringComparison.OrdinalIgnoreCase)
            || (value.StartsWith("application/", StringComparison.OrdinalIgnoreCase)
                && value.EndsWith("+json", StringComparison.OrdinalIgnoreCase));
    }
}
