using System.Collections.Frozen;

namespace RegentAgent.Operations;

internal static class BrowserTelemetryPolicy
{
    private static readonly FrozenSet<string> AllowedMetrics = new[]
    {
        "api.request",
        "browser.error",
        "web.page_view",
        "web.vital.lcp",
        "web.vital.cls",
        "web.vital.inp"
    }.ToFrozenSet(StringComparer.Ordinal);

    public static bool IsAllowedMetric(string metric) => AllowedMetrics.Contains(metric);
}
