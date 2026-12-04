using RegentAgent.Contracts.Operations;

namespace RegentAgent.Operations;

internal static class OpsErrorWriter
{
    public static Task WriteAsync(HttpContext context, int statusCode, string code, string message,
        bool retryable = false)
    {
        context.Response.StatusCode = statusCode;
        return context.Response.WriteAsJsonAsync(new OpsErrorResponse(context.TraceIdentifier,
            new OpsErrorBody(code, message, retryable)));
    }
}
