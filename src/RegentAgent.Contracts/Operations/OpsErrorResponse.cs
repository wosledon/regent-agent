using System.Text.Json.Serialization;

namespace RegentAgent.Contracts.Operations;

public sealed record OpsErrorResponse(
    [property: JsonPropertyName("request_id")] string RequestId,
    [property: JsonPropertyName("error")] OpsErrorBody Error);

public sealed record OpsErrorBody(string Code, string Message, bool Retryable = false);
