using RegentAgent.Contracts.Primitives;

namespace RegentAgent.Contracts.Runtime;

public sealed record RunnerRegistration(string RunnerId, IReadOnlyList<string> Capabilities);
public sealed record RunnerHeartbeat(string RunnerId, string Status, int ActiveTasks);
public sealed record TaskModelRoute(string Provider, string ModelId, string Protocol, string? KeyRef, string? BaseUrl,
    decimal? InputPricePerMillion, decimal? OutputPricePerMillion, string? Currency, string? PriceVersion);

public sealed record TaskClaim(Guid TaskId, string Title, string TaskType, Guid ProjectId, string LeaseToken,
    DateTimeOffset LeaseExpiresAt, Guid TenantId, Guid EmployeeId, string AssignmentToken,
    DateTimeOffset AssignmentExpiresAt, IReadOnlyList<string> Scopes, string RunnerId,
    TaskModelRoute? Model = null);
public sealed record TaskCheckpoint(string LeaseToken, string CheckpointJson);
public sealed record TaskCompletion(string LeaseToken, string Output, string Status, IReadOnlyList<string> EvidenceRefs);
