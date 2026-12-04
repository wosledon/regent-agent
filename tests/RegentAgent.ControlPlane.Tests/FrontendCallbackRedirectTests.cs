using RegentAgent.ControlPlane.Identity;
using Xunit;

namespace RegentAgent.ControlPlane.Tests;

public sealed class FrontendCallbackRedirectTests
{
    [Fact]
    public void Production_callback_uses_the_configured_exact_https_origin()
    {
        Assert.Equal("https://tenant.example.test",
            FrontendCallbackRedirect.Resolve("https://tenant.example.test", production: true));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://tenant.example.test")]
    [InlineData("https://tenant.example.test/")]
    [InlineData("https://tenant.example.test/path")]
    [InlineData("https://tenant.example.test?query=1")]
    [InlineData("https://user@tenant.example.test")]
    [InlineData("https://localhost:5173")]
    [InlineData("https://127.0.0.1:5173")]
    [InlineData("https://[::1]:5173")]
    public void Production_callback_rejects_missing_or_unsafe_redirects(string? configuredUrl)
    {
        Assert.ThrowsAny<InvalidOperationException>(() =>
            FrontendCallbackRedirect.Resolve(configuredUrl, production: true));
    }

    [Fact]
    public void Development_callback_keeps_the_local_default()
    {
        Assert.Equal("http://localhost:5173", FrontendCallbackRedirect.Resolve(null, production: false));
    }
}
