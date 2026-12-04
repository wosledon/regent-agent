using RegentAgent.Gateway.KeyVault;
using Xunit;

namespace RegentAgent.Gateway.Tests;

public sealed class PostgresKeyVaultOptionsTests
{
    [Fact]
    public void Postgres_keyvault_requires_verify_full_and_safe_identifiers()
    {
        var options = new PostgresKeyVaultOptions { ConnectionString = "Host=db.example;SslMode=VerifyFull" };
        options.Validate();

        Assert.Throws<InvalidOperationException>(() => new PostgresKeyVaultOptions().Validate());
        Assert.Throws<InvalidOperationException>(() => new PostgresKeyVaultOptions
        {
            ConnectionString = "Host=db.example;SslMode=VerifyFull", Schema = "keyvault;DROP TABLE model_keys"
        }.Validate());
    }

    [Theory]
    [InlineData("Disable")]
    [InlineData("Require")]
    [InlineData("VerifyCA")]
    public void Postgres_keyvault_rejects_tls_without_hostname_verification(string sslMode)
    {
        var options = new PostgresKeyVaultOptions { ConnectionString = $"Host=db.example;SslMode={sslMode}" };

        Assert.Throws<InvalidOperationException>(() => options.Validate());
    }
}
