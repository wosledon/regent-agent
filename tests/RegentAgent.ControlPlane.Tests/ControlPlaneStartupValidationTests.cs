namespace RegentAgent.ControlPlane.Tests;

[Collection("ControlPlane HTTP security")]
public sealed class ControlPlaneStartupValidationTests
{
    [Theory]
    [InlineData("Host=db.example;Server=other.example;Database=regent;Username=controlplane;Password=secret")]
    [InlineData("Host=db.example;Database=regent;User=controlplane;Password=secret")]
    [InlineData("Host=db.example;Database=regent;Username=controlplane;Password=secret;Unknown=value")]
    [InlineData("Host=db.example;Database=regent;Username=controlplane;Password=secret;Port=not-a-number")]
    [InlineData("postgres://controlplane:secret@db.example/regent")]
    public void Production_postgres_startup_rejects_ambiguous_or_unsupported_dsns(string dsn)
    {
        using var factory = new ControlPlaneRuntimeFactory("Production", "Postgres", false, dsn);

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("ConnectionStrings:Postgres", exception.ToString(), StringComparison.Ordinal);
    }
}
