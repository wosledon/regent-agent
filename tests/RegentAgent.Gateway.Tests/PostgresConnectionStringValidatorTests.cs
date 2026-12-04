using Npgsql;
using RegentAgent.Storage.Configuration;

namespace RegentAgent.Gateway.Tests;

public sealed class PostgresConnectionStringValidatorTests
{
    [Fact]
    public void Every_supported_keyword_alias_is_accepted_by_the_shared_validator_and_npgsql()
    {
        foreach (var group in PostgresConnectionStringValidator.KeywordGroups)
        {
            var canonical = group[0];
            foreach (var alias in group.Skip(1))
            {
                var dsn = BuildDsn(canonical, alias, SampleValue(canonical));
                Assert.NotNull(new NpgsqlConnectionStringBuilder(dsn));
                Assert.NotNull(PostgresConnectionStringValidator.Validate(dsn, "Test:Dsn"));
            }
        }
    }

    [Theory]
    [InlineData("User")]
    [InlineData("Unknown Keyword")]
    public void Unsupported_keywords_are_rejected(string keyword)
    {
        var dsn = $"Host=db.example;Database=regent;Username=runtime;Password=secret;{keyword}=value";

        Assert.Throws<InvalidOperationException>(() => PostgresConnectionStringValidator.Validate(dsn, "Test:Dsn"));
    }

    [Fact]
    public void Duplicate_alias_pairs_are_rejected_before_npgsql_last_value_wins()
    {
        string[] dsns =
        [
            "Host=db.example;Server=other.example",
            "Host=db.example;Username=runtime;User ID=runtime",
            "Host=db.example;Password=first;PWD=second",
            "Host=db.example;SSL Mode=Require;SslMode=VerifyFull",
            "Host=db.example;Replication Mode=Logical;ReplicationMode=Physical"
        ];

        foreach (var dsn in dsns)
            Assert.Throws<InvalidOperationException>(() => PostgresConnectionStringValidator.Validate(dsn, "Test:Dsn"));
    }

    [Theory]
    [InlineData("Host=db.example;Port=not-a-number")]
    [InlineData("Host=db.example;Pooling=maybe")]
    [InlineData("Host=db.example;SSL Mode=Invalid")]
    [InlineData("postgres://runtime:secret@db.example/regent")]
    [InlineData("Host=db.example;User ID='unterminated")]
    public void Invalid_values_and_uri_dsns_are_rejected(string dsn)
    {
        Assert.Throws<InvalidOperationException>(() => PostgresConnectionStringValidator.Validate(dsn, "Test:Dsn"));
    }

    [Fact]
    public void Quoted_values_and_escaped_quotes_are_preserved()
    {
        const string dsn = "Host='db.example';Database=\"regent;test\";Username='runtime user';Password='it''s-secret'";
        var connection = PostgresConnectionStringValidator.Validate(dsn, "Test:Dsn");

        Assert.Equal("db.example", connection.Host);
        Assert.Equal("regent;test", connection.Database);
        Assert.Equal("runtime user", connection.Username);
        Assert.Equal("it's-secret", connection.Password);
    }

    private static string BuildDsn(string canonical, string alias, string value)
    {
        var defaults = new Dictionary<string, string>
        {
            ["host"] = "db.example",
            ["database"] = "regent",
            ["username"] = "runtime",
            ["password"] = "secret",
            ["sslmode"] = "VerifyFull"
        };
        var fields = defaults
            .Where(item => item.Key != canonical)
            .Select(item => $"{item.Key}={item.Value}")
            .Append($"{alias}={value}");
        return string.Join(';', fields);
    }

    private static string SampleValue(string canonical) => canonical switch
    {
        "host" => "db.example",
        "database" => "regent",
        "username" => "runtime",
        "password" => "secret",
        "sslmode" => "VerifyFull",
        "port" => "5432",
        "internalcommandtimeout" => "3",
        "clientencoding" or "encoding" => "UTF8",
        "requireauth" => "ScramSHA256",
        "timezone" => "UTC",
        "arraynullabilitymode" => "PerInstance",
        "channelbinding" or "gssencryptionmode" => "Prefer",
        "replicationmode" => "Logical",
        "servercompatibilitymode" => "None",
        "sslnegotiation" => "Postgres",
        "targetsessionattributes" => "Any",
        "checkcertificaterevocation" or "enlist" or "includeerrordetail" or "includefailedbatchedcommand"
            or "includerealm" or "loadbalancehosts" or "loadtablecomposites" or "logparameters"
            or "multiplexing" or "noresetonclose" or "persistsecurityinfo" or "pooling"
            or "tcpkeepalive" or "trustservercertificate" => "true",
        _ => "1"
    };
}
