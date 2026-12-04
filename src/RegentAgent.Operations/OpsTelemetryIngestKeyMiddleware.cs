using System.Security.Cryptography;
using System.Text;

namespace RegentAgent.Operations;

public sealed class OpsTelemetryIngestKeyMiddleware(RequestDelegate next, IConfiguration configuration)
{
    public const int MaximumTokenLength = 256;
    private const string TelemetryKeyHeader = "X-Regent-Telemetry-Key";
    private readonly byte[]? ingestToken = CreateTokenBytes(configuration["Telemetry:IngestToken"]);

    public async Task InvokeAsync(HttpContext context)
    {
        if (ingestToken is null || !OpsTelemetryContract.IsPost(context))
        {
            await next(context);
            return;
        }

        var suppliedToken = context.Request.Headers[TelemetryKeyHeader].ToString();
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(suppliedToken), ingestToken))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        await next(context);
    }


    public static void ValidateConfiguration(string? token)
    {
        if (string.IsNullOrEmpty(token)) return;
        if (token.Length > MaximumTokenLength || !token.All(IsSafeTokenCharacter))
            throw new InvalidOperationException(
                "Telemetry:IngestToken must be empty or contain at most 256 characters from A-Z, a-z, 0-9, '.', '_', '~', '+', '/', '-', and '='.");
    }

    private static bool IsSafeTokenCharacter(char character) =>
        char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '~' or '+' or '/' or '-' or '=';

    private static byte[]? CreateTokenBytes(string? token) =>
        string.IsNullOrEmpty(token) ? null : Encoding.UTF8.GetBytes(token);
}
