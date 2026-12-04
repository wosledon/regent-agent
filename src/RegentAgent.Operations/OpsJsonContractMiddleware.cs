using System.Text.Json;
using RegentAgent.Contracts.Operations;

namespace RegentAgent.Operations;

public sealed class OpsJsonContractMiddleware(RequestDelegate next)
{
    private const int MaximumRequestBodyBytes = 1024 * 1024;

    public async Task InvokeAsync(HttpContext context)
    {
        if (!IsWrite(context))
        {
            await next(context);
            return;
        }
        if (context.Request.ContentLength > MaximumRequestBodyBytes)
        {
            await OpsErrorWriter.WriteAsync(context, RequestBodyTooLargeStatusCode(context),
                OpsErrorCodes.InvalidArgument, "The request body is too large.");
            return;
        }

        context.Request.EnableBuffering();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (true)
        {
            var remaining = MaximumRequestBodyBytes + 1 - (int)buffer.Length;
            var read = await context.Request.Body.ReadAsync(chunk.AsMemory(0, Math.Min(chunk.Length, remaining)),
                context.RequestAborted);
            if (read == 0) break;
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaximumRequestBodyBytes)
            {
                context.Request.Body.Position = 0;
                await OpsErrorWriter.WriteAsync(context, RequestBodyTooLargeStatusCode(context),
                    OpsErrorCodes.InvalidArgument, "The request body is too large.");
                return;
            }
        }

        var body = buffer.ToArray();
        context.Request.Body.Position = 0;
        if (OpsTelemetryContract.IsPost(context)
            && !OpsTelemetryContract.IsJsonContentType(context.Request.ContentType))
        {
            context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
            return;
        }
        if (body.Length == 0)
        {
            await next(context);
            return;
        }
        if (!TryValidateJson(body, out var duplicateProperty))
        {
            await OpsErrorWriter.WriteAsync(context, StatusCodes.Status400BadRequest,
                OpsErrorCodes.InvalidArgument, "The request body must contain valid JSON.");
            return;
        }
        if (!duplicateProperty)
        {
            await next(context);
            return;
        }

        await OpsErrorWriter.WriteAsync(context, StatusCodes.Status400BadRequest,
            OpsErrorCodes.InvalidArgument, "JSON request bodies must not contain duplicate property names.");
    }

    private static bool IsWrite(HttpContext context) =>
        HttpMethods.IsPost(context.Request.Method)
        || HttpMethods.IsPut(context.Request.Method)
        || HttpMethods.IsPatch(context.Request.Method)
        || HttpMethods.IsDelete(context.Request.Method);

    // Browser telemetry publishes standard 413 semantics; other Operations writes retain their existing 400 contract.
    private static int RequestBodyTooLargeStatusCode(HttpContext context) =>
        OpsTelemetryContract.IsPost(context)
            ? StatusCodes.Status413PayloadTooLarge
            : StatusCodes.Status400BadRequest;

    private static bool TryValidateJson(byte[] body, out bool duplicateProperty)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            duplicateProperty = ContainsDuplicateProperty(document.RootElement);
            return true;
        }
        catch (JsonException)
        {
            duplicateProperty = false;
            return false;
        }
    }

    private static bool ContainsDuplicateProperty(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in element.EnumerateObject())
                if (!names.Add(property.Name) || ContainsDuplicateProperty(property.Value))
                    return true;
            return false;
        }
        if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray())
                if (ContainsDuplicateProperty(item))
                    return true;
        return false;
    }
}
