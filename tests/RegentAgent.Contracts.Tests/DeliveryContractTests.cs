using System.Text.Json;
using RegentAgent.Contracts.Projects;
using Xunit;

namespace RegentAgent.Contracts.Tests;

public sealed class DeliveryContractTests
{
    [Fact]
    public void Legacy_string_check_results_are_read_as_passed_checks()
    {
        var state = JsonSerializer.Deserialize<ProjectDeliveryState>(
            """{"Evidence":[{"TestResults":["scenario test passed"],"SecurityChecks":["scan passed"]}]}""")!;

        var evidence = Assert.Single(state.Evidence);
        var testResult = Assert.Single(evidence.TestResults);
        Assert.Equal("scenario test passed", testResult.Name);
        Assert.True(testResult.Passed);
        Assert.True(Assert.Single(evidence.SecurityChecks).Passed);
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