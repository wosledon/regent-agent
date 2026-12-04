namespace RegentAgent.ControlPlane.Api;

public sealed class ControlPlaneOriginValidator(RequestDelegate next, IConfiguration configuration)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)
            || HttpMethods.IsOptions(context.Request.Method) || HttpMethods.IsTrace(context.Request.Method))
        {
            await next(context);
            return;
        }

        var fetchSites = context.Request.Headers["Sec-Fetch-Site"];
        if (fetchSites.Count > 1 || fetchSites.Any(value =>
                string.Equals(value, "cross-site", StringComparison.OrdinalIgnoreCase)))
        {
            await RejectAsync(context);
            return;
        }

        if (context.Request.Headers.TryGetValue("Origin", out var origins))
        {
            var allowedOrigins = configuration.GetSection("Frontend:Origins").Get<string[]>() ?? [];
            var originAllowed = origins.Count == 1 && allowedOrigins.Contains(origins[0], StringComparer.Ordinal);
            if (!originAllowed)
            {
                await RejectAsync(context);
                return;
            }
        }

        await next(context);
    }

    private static Task RejectAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return context.Response.WriteAsJsonAsync(new
        {
            request_id = context.TraceIdentifier,
            error = new
            {
                code = "ORIGIN_NOT_ALLOWED",
                message = "The request origin is not allowed.",
                retryable = false
            }
        }, context.RequestAborted);
    }
}
