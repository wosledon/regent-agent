namespace RegentAgent.Operations;

public sealed class OpsRequestIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Request-Id";
    public const int MaximumLength = 128;

    public Task InvokeAsync(HttpContext context)
    {
        var requestId = context.Request.Headers[HeaderName];
        if (requestId.Count != 1 || !IsValid(requestId[0]))
            requestId = Guid.NewGuid().ToString("N");

        context.TraceIdentifier = requestId.ToString();
        context.Response.Headers[HeaderName] = requestId.ToString();
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = context.TraceIdentifier;
            return Task.CompletedTask;
        });
        return next(context);
    }

    private static bool IsValid(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Length <= MaximumLength
        && value.All(character => character is >= 'a' and <= 'z'
            or >= 'A' and <= 'Z'
            or >= '0' and <= '9'
            or '-' or '.' or '_' or ':');
}
