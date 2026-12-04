using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using RegentAgent.Observability;
using Xunit;

namespace RegentAgent.ControlPlane.Tests;

public sealed class ObservabilityOptionsTests
{
    [Fact]
    public void Local_profile_is_the_default_and_off_requires_no_endpoint()
    {
        var options = new ObservabilityOptions();
        options.Validate();
        options.Profile = "off";
        options.Validate();
        options.Profile = "LOCAL";
        options.Validate();
        Assert.Equal("local", options.Profile);
    }

    [Fact]
    public void Remote_profiles_require_a_secure_or_internal_otlp_endpoint()
    {
        var options = new ObservabilityOptions { Profile = "otlp" };
        Assert.Throws<InvalidOperationException>(options.Validate);
        options.OtlpEndpoint = "http://collector.example.test:4317";
        Assert.Throws<InvalidOperationException>(options.Validate);
        options.OtlpEndpoint = "http://collector:4317";
        options.Validate();
        options.Profile = "elastic";
        options.OtlpEndpoint = "http://elasticsearch:9200/_otlp";
        Assert.Throws<InvalidOperationException>(options.Validate);
        options.ElasticsearchEndpoint = "http://elasticsearch:9200";
        options.ElasticsearchUsername = "elastic";
        options.ElasticsearchPassword = "test-password";
        options.Validate();
        options.ElasticsearchPassword = string.Empty;
        Assert.Throws<InvalidOperationException>(options.Validate);
    }

    [Fact]
    public void Sampling_and_redaction_are_validated()
    {
        var options = new ObservabilityOptions { Sampling = 1.1 };
        Assert.Throws<InvalidOperationException>(options.Validate);
        options.Sampling = 0.1;
        options.Redaction = "none";
        Assert.Throws<InvalidOperationException>(options.Validate);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(301)]
    public void Metric_interval_is_validated(int intervalSeconds)
    {
        var options = new ObservabilityOptions { MetricIntervalSeconds = intervalSeconds };

        Assert.Throws<InvalidOperationException>(options.Validate);
    }

    [Fact]
    public void Configuration_binds_the_metric_interval_and_off_registers_no_providers()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Observability:Profile"] = "off",
            ["Observability:ServiceName"] = "configured-operations",
            ["Observability:MetricIntervalSeconds"] = "45"
        }).Build();
        var services = new ServiceCollection();
        services.AddRegentObservability(configuration);
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<ObservabilityOptions>();
        Assert.Equal("off", options.Profile);
        Assert.Equal("configured-operations", options.ServiceName);
        Assert.Equal(45, options.MetricIntervalSeconds);
        Assert.Null(provider.GetService<MeterProvider>());
        Assert.Null(provider.GetService<TracerProvider>());
        Assert.Null(provider.GetService<LoggerProvider>());
    }

    [Fact]
    public void Metric_reader_uses_the_configured_export_interval()
    {
        var reader = new MetricReaderOptions();
        var options = new ObservabilityOptions { MetricIntervalSeconds = 42 };

        ObservabilityExtensions.ConfigureMetricReader(reader, options);

        Assert.Equal(42_000, reader.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds);
    }
}
