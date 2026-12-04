namespace RegentAgent.Operations;

public sealed class OpsRequestException(int statusCode, string code, string message, bool retryable = false) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
    public bool Retryable { get; } = retryable;
}
