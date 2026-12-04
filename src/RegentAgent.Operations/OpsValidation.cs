using RegentAgent.Contracts.Operations;

namespace RegentAgent.Operations;

internal static class OpsValidation
{
    public static string RequiredText(string? value, string field, int maximumLength)
    {
        var normalized = value?.Trim() ?? string.Empty;
        if (normalized.Length == 0 || normalized.Length > maximumLength)
            throw InvalidArgument($"{field} is required and must be at most {maximumLength} characters.");
        return normalized;
    }

    public static string? OptionalText(string? value, string field, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = value.Trim();
        if (normalized.Length > maximumLength)
            throw InvalidArgument($"{field} must be at most {maximumLength} characters.");
        return normalized;
    }

    public static int ListLimit(int? limit)
    {
        var normalized = limit ?? 50;
        if (normalized is < 1 or > 100)
            throw InvalidArgument("Limit must be between 1 and 100.");
        return normalized;
    }

    public static string OperatorId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new OpsRequestException(StatusCodes.Status403Forbidden, "FORBIDDEN",
                "An authenticated operator is required.");
        return RequiredText(value, "Operator", 200);
    }

    public static OpsRequestException InvalidArgument(string message) =>
        new(StatusCodes.Status400BadRequest, OpsErrorCodes.InvalidArgument, message);

    public static OpsRequestException InvalidTransition(string message) =>
        new(StatusCodes.Status409Conflict, OpsErrorCodes.InvalidTransition, message);
}
