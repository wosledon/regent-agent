using RegentAgent.Operations;
using Xunit;

namespace RegentAgent.Operations.Tests;

public sealed class TelemetryProxyContractTests
{
    [Theory]
    [InlineData("deploy/nginx-ops-spa.conf")]
    [InlineData("deploy/nginx-spa.conf")]
    public void Shipped_nginx_template_injects_ingest_key_only_at_telemetry_proxy(string relativePath)
    {
        var template = File.ReadAllText(Path.Combine(RepositoryRoot(), relativePath));
        const string marker = "location /telemetry/ {";
        var locationStart = template.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(locationStart >= 0);
        var locationEnd = template.IndexOf("\n    }", locationStart, StringComparison.Ordinal);
        Assert.True(locationEnd > locationStart);
        var telemetryLocation = template[locationStart..locationEnd];
        var remainingTemplate = template.Remove(locationStart, locationEnd - locationStart);

        Assert.Contains("proxy_pass $operations_upstream;", telemetryLocation, StringComparison.Ordinal);
        Assert.Contains("proxy_set_header X-Regent-Telemetry-Key \"${REGENT_TELEMETRY_INGEST_TOKEN}\";",
            telemetryLocation, StringComparison.Ordinal);
        Assert.Contains("limit_req zone=regent_browser_telemetry burst=5 nodelay;", telemetryLocation,
            StringComparison.Ordinal);
        Assert.Contains("limit_conn regent_browser_telemetry_conn 4;", telemetryLocation, StringComparison.Ordinal);
        Assert.Contains("proxy_set_header X-Forwarded-For $remote_addr;", telemetryLocation, StringComparison.Ordinal);
        Assert.DoesNotContain("$proxy_add_x_forwarded_for", template, StringComparison.Ordinal);
        Assert.Contains("client_max_body_size 1m;", telemetryLocation, StringComparison.Ordinal);
        Assert.DoesNotContain("X-Regent-Telemetry-Key", remainingTemplate, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("proxy-contract-test_only.123+=/~-")]
    public void Shipped_nginx_templates_render_quoted_empty_and_non_empty_tokens(string token)
    {
        foreach (var relativePath in new[] { "deploy/nginx-ops-spa.conf", "deploy/nginx-spa.conf" })
        {
            var template = File.ReadAllText(Path.Combine(RepositoryRoot(), relativePath));
            var rendered = template.Replace("${REGENT_TELEMETRY_INGEST_TOKEN}", token, StringComparison.Ordinal);

            Assert.Contains($"proxy_set_header X-Regent-Telemetry-Key \"{token}\";", rendered,
                StringComparison.Ordinal);
            Assert.DoesNotContain("${REGENT_TELEMETRY_INGEST_TOKEN}", rendered, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Frontend_image_renders_the_template_at_runtime_without_building_the_secret_in()
    {
        var dockerfile = File.ReadAllText(Path.Combine(RepositoryRoot(), "deploy/Dockerfile.frontend"));

        Assert.Contains("ENV NGINX_ENVSUBST_FILTER=\"^REGENT_TELEMETRY_INGEST_TOKEN$\"", dockerfile,
            StringComparison.Ordinal);
        Assert.Contains("COPY ${NGINX_CONF} /etc/nginx/templates/default.conf.template", dockerfile,
            StringComparison.Ordinal);
        Assert.Contains("COPY deploy/nginx-telemetry-limits.conf /etc/nginx/conf.d/00-telemetry-limits.conf",
            dockerfile, StringComparison.Ordinal);
        Assert.Contains("COPY deploy/nginx-entrypoint.sh /usr/local/bin/regent-nginx-entrypoint", dockerfile,
            StringComparison.Ordinal);
        Assert.Contains("ENTRYPOINT [\"/usr/local/bin/regent-nginx-entrypoint\"]", dockerfile,
            StringComparison.Ordinal);
        Assert.DoesNotContain("/etc/nginx/conf.d/default.conf", dockerfile, StringComparison.Ordinal);
        Assert.DoesNotContain("ARG REGENT_TELEMETRY_INGEST_TOKEN", dockerfile, StringComparison.Ordinal);
        Assert.DoesNotContain("ENV REGENT_TELEMETRY_INGEST_TOKEN", dockerfile, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("contains space")]
    [InlineData("semi;colon")]
    [InlineData("quote\"")]
    [InlineData("dollar${token}")]
    [InlineData("line\nbreak")]
    public void Operations_rejects_unsafe_ingest_tokens(string token)
    {
        Assert.Throws<InvalidOperationException>(() =>
            OpsTelemetryIngestKeyMiddleware.ValidateConfiguration(token));
    }

    [Theory]
    [InlineData("")]
    [InlineData("safe-token_123.+/-=")]
    public void Operations_accepts_empty_and_safe_ingest_tokens(string token)
    {
        OpsTelemetryIngestKeyMiddleware.ValidateConfiguration(token);
    }

    [Fact]
    public void Operations_rejects_oversized_ingest_tokens()
    {
        Assert.Throws<InvalidOperationException>(() =>
            OpsTelemetryIngestKeyMiddleware.ValidateConfiguration(new string('a', 257)));
    }

    [Fact]
    public void Shipped_nginx_http_config_defines_browser_telemetry_limit_zones()
    {
        var limits = File.ReadAllText(Path.Combine(RepositoryRoot(), "deploy/nginx-telemetry-limits.conf"));

        Assert.Contains("limit_req_zone $binary_remote_addr zone=regent_browser_telemetry:10m rate=2r/s;",
            limits, StringComparison.Ordinal);
        Assert.Contains("limit_conn_zone $binary_remote_addr zone=regent_browser_telemetry_conn:10m;",
            limits, StringComparison.Ordinal);
    }

    [Fact]
    public void Nginx_entrypoint_rejects_unsafe_or_oversized_tokens_and_allows_empty_default()
    {
        var entrypoint = File.ReadAllText(Path.Combine(RepositoryRoot(), "deploy/nginx-entrypoint.sh"));

        Assert.Contains("token=${REGENT_TELEMETRY_INGEST_TOKEN:-}", entrypoint, StringComparison.Ordinal);
        Assert.Contains("[ \"${#token}\" -gt 256 ]", entrypoint, StringComparison.Ordinal);
        Assert.Contains("*[!A-Za-z0-9._~+/=-]*", entrypoint, StringComparison.Ordinal);
        Assert.Contains("export REGENT_TELEMETRY_INGEST_TOKEN=\"$token\"", entrypoint, StringComparison.Ordinal);
        Assert.Contains("exec /docker-entrypoint.sh \"$@\"", entrypoint, StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_wires_the_same_runtime_token_to_operations_and_both_proxies()
    {
        var compose = File.ReadAllText(Path.Combine(RepositoryRoot(), "compose.yaml"));
        var example = File.ReadAllText(Path.Combine(RepositoryRoot(), ".env.example"));

        Assert.Contains("Telemetry__IngestToken: \"${Telemetry__IngestToken:-}\"", compose, StringComparison.Ordinal);
        Assert.Contains("Telemetry__RetainedSampleLimit: \"${Telemetry__RetainedSampleLimit:-100000}\"", compose,
            StringComparison.Ordinal);
        Assert.Contains("Telemetry__BrowserRateLimitPermitLimit: \"${Telemetry__BrowserRateLimitPermitLimit:-60}\"",
            compose, StringComparison.Ordinal);
        Assert.Contains("Telemetry__BrowserRateLimitWindowSeconds: \"${Telemetry__BrowserRateLimitWindowSeconds:-60}\"",
            compose, StringComparison.Ordinal);
        Assert.Equal(2, compose.Split("REGENT_TELEMETRY_INGEST_TOKEN: \"${Telemetry__IngestToken:-}\"",
            StringSplitOptions.None).Length - 1);
        Assert.Contains("Telemetry__IngestToken=", example, StringComparison.Ordinal);
        Assert.DoesNotContain("Telemetry__IngestToken=operations-tests-only", example, StringComparison.Ordinal);
        Assert.DoesNotContain("VITE_TELEMETRY_INGEST", compose, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("VITE_TELEMETRY_TOKEN", compose, StringComparison.OrdinalIgnoreCase);
        var tokenLine = example.Split('\n').Single(line =>
            line.StartsWith("Telemetry__IngestToken=", StringComparison.Ordinal));
        Assert.Equal("Telemetry__IngestToken=", tokenLine.TrimEnd('\r'));
    }

    [Fact]
    public void Browser_sources_never_read_or_send_the_proxy_ingest_secret()
    {
        var root = RepositoryRoot();
        var sourceRoots = new[]
        {
            Path.Combine(root, "apps", "tenant-dashboard", "src"),
            Path.Combine(root, "apps", "ops-console", "src"),
            Path.Combine(root, "packages", "ui-shared", "src")
        };
        var sourceFiles = sourceRoots
            .Where(Directory.Exists)
            .SelectMany(directory => Directory.GetFiles(directory, "*.*", SearchOption.AllDirectories))
            .Where(path => Path.GetExtension(path) is ".ts" or ".tsx" or ".js" or ".html")
            .ToArray();
        Assert.NotEmpty(sourceFiles);

        foreach (var path in sourceFiles)
        {
            var source = File.ReadAllText(path);
            Assert.DoesNotContain("X-Regent-Telemetry-Key", source, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("REGENT_TELEMETRY_INGEST_TOKEN", source, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("VITE_TELEMETRY_INGEST", source, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("VITE_TELEMETRY_TOKEN", source, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Production_compose_overlay_requires_exact_origin_and_token_and_removes_backend_port()
    {
        var root = RepositoryRoot();
        var production = File.ReadAllText(Path.Combine(root, "compose.production.yaml"));
        var example = File.ReadAllText(Path.Combine(root, ".env.example"));

        Assert.Contains("ASPNETCORE_ENVIRONMENT: Production", production, StringComparison.Ordinal);
        Assert.Contains("Operations__AllowDemoLogin: 'false'", production, StringComparison.Ordinal);
        Assert.Contains("Operations__AllowedOrigins__0: !reset null", production, StringComparison.Ordinal);
        Assert.Contains("Operations__PublicOrigin: \"${OPERATIONS_PUBLIC_ORIGIN:?", production, StringComparison.Ordinal);
        Assert.Contains("Telemetry__IngestToken: \"${Telemetry__IngestToken:?", production, StringComparison.Ordinal);
        Assert.Contains("ports: !reset []", production, StringComparison.Ordinal);
        Assert.Contains("OPERATIONS_PUBLIC_ORIGIN=", example, StringComparison.Ordinal);
        Assert.Contains("Observability__MetricIntervalSeconds=15", example, StringComparison.Ordinal);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "RegentAgent.slnx")))
            directory = directory.Parent;
        return directory?.FullName
            ?? throw new InvalidOperationException("Could not locate the repository root for proxy contract tests.");
    }
}
