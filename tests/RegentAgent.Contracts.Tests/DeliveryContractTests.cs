using System.Text.Json;
using RegentAgent.Contracts.Projects;
using Xunit;

namespace RegentAgent.Contracts.Tests;

public sealed class DeliveryContractTests
{
    [Fact]
    public void Legacy_string_check_results_are_read_as_passed_checks()
    {
        var options = new JsonSerializerOptions { Converters = { new DeliveryCheckResultConverter() } };
        var state = JsonSerializer.Deserialize<ProjectDeliveryState>(
            """{"Evidence":[{"TestResults":["scenario test passed"],"SecurityChecks":["scan passed"]}]}""", options)!;

        var evidence = Assert.Single(state.Evidence);
        var testResult = Assert.Single(evidence.TestResults);
        Assert.Equal("scenario test passed", testResult.Name);
        Assert.True(testResult.Passed);
        Assert.True(Assert.Single(evidence.SecurityChecks).Passed);
    }

    [Fact]
    public void Check_results_roundtrip_as_objects_through_the_storage_converter()
    {
        var options = new JsonSerializerOptions { Converters = { new DeliveryCheckResultConverter() } };
        var original = new DeliveryCheckResult("tests", true, "ref-1");

        var json = JsonSerializer.Serialize(original, options);
        var restored = JsonSerializer.Deserialize<DeliveryCheckResult>(json, options);

        Assert.Contains("\"Name\"", json);
        Assert.Equal(original, restored);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Check_results_roundtrip_with_pascal_and_camel_case(bool webDefaults)
    {
        var options = webDefaults
            ? new JsonSerializerOptions(JsonSerializerDefaults.Web)
            : new JsonSerializerOptions();
        var original = new DeliveryCheckResult("tests", true, "ref-1");

        var json = JsonSerializer.Serialize(original, options);
        var restored = JsonSerializer.Deserialize<DeliveryCheckResult>(json, options);

        Assert.Equal(original, restored);
    }
}