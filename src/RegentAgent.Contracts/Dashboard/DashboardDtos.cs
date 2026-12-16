using System.Text.Json.Serialization;
using RegentAgent.Contracts.Enums;
using RegentAgent.Contracts.Primitives;

namespace RegentAgent.Contracts.Dashboard;

public sealed record DashboardCard(
    string Id,
    string Title,
    string Summary,
    string? Metric,
    Severity Severity,
    Freshness Freshness,
    DateTimeOffset DataAt,
    string Href)
{
    public string? TitleKey { get; init; }
    public string? SummaryKey { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DashboardCardSummaryValues? SummaryValues { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DashboardMetricPresentation? MetricPresentation { get; init; }
}

public sealed record DashboardCardSummaryValues
{
    public int? Count { get; init; }
    public int? SecondaryCount { get; init; }
    public int? TotalCount { get; init; }
    public int? ActiveCount { get; init; }
    public long? SpentMinor { get; init; }
    public long? BudgetMinor { get; init; }
    public string? Currency { get; init; }
    public string? EventType { get; init; }
}

public sealed record DashboardMetricPresentation
{
    public required string Kind { get; init; }
    public decimal? Value { get; init; }
    public string? Currency { get; init; }
    public DateTimeOffset? Timestamp { get; init; }
    public string? Text { get; init; }
}

public sealed record DashboardSummary(
    string CompanyName,
    string CompanyStatus,
    IReadOnlyList<DashboardCard> Cards,
    IReadOnlyList<ActionCenterItem> Actions,
    DateTimeOffset GeneratedAt);

public sealed record DashboardInsights(
    IReadOnlyList<DashboardCount> ProjectStages,
    IReadOnlyList<DashboardCount> ActionSources,
    IReadOnlyList<DashboardActivityPoint> Activity,
    IReadOnlyList<DashboardCommandNode> CommandNodes,
    IReadOnlyList<DashboardCommandLink> CommandLinks,
    DateTimeOffset GeneratedAt);

public sealed record DashboardCount(string Key, int Count);

public sealed record DashboardActivityPoint(DateOnly Date, int Count);

public sealed record DashboardCommandNode(string Id, string Label, string Kind, string Detail, string Status, double X, double Y);
public sealed record DashboardCommandLink(string Source, string Target, string Kind);

public sealed record ActionCenterItem(
    Guid Id,
    string SourceType,
    string Title,
    Severity Severity,
    string Owner,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SlaDueAt,
    bool RequiresBossDecision,
    string NextAction,
    string Href,
    string? NextActionKey = null);
