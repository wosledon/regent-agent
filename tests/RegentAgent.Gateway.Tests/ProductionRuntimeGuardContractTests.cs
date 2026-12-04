using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Npgsql;
using RegentAgent.Gateway.KeyVault;
using RegentAgent.Storage.Configuration;

namespace RegentAgent.Gateway.Tests;

public sealed class ProductionRuntimeGuardContractTests
{
    [Fact]
    public async Task Guard_accepted_keyword_aliases_are_accepted_by_npgsql()
    {
        foreach (var group in PostgresConnectionStringValidator.KeywordGroups)
        {
            var canonical = group[0];
            foreach (var alias in group.Skip(1))
            {
                var dsn = BuildDsn(canonical, alias, SampleValue(canonical));
                var guard = await RunGuardAsync(dsn);

                Assert.True(guard.ExitCode == 0, $"{alias} ({dsn}): {guard.StandardError}");
                Assert.NotNull(new NpgsqlConnectionStringBuilder(dsn));
            }
        }
    }

    [Theory]
    [InlineData("Host=db.example;Database=regent;User=runtime;Password=secret;SSL Mode=VerifyFull")]
    [InlineData("Host=db.example;Database=regent;Username=runtime;Password=secret;Unknown=value;SSL Mode=VerifyFull")]
    [InlineData("Host=db.example;Database=regent;Username=runtime;Password=secret;Port=invalid;SSL Mode=VerifyFull")]
    [InlineData("Host=db.example;Database=regent;Username=runtime;Password=secret;Pooling=invalid;SSL Mode=VerifyFull")]
    [InlineData("Host=db.example;Database=regent;Username=runtime;Password=secret;SSL Mode=Invalid")]
    public async Task Guard_rejects_dsns_that_npgsql_also_rejects(string dsn)
    {
        var guard = await RunGuardAsync(dsn);

        Assert.NotEqual(0, guard.ExitCode);
        Assert.ThrowsAny<ArgumentException>(() => new NpgsqlConnectionStringBuilder(dsn));
    }

    [Theory]
    [InlineData("Host=db.example;Server=other.example;Database=regent;Username=runtime;Password=secret;SSL Mode=VerifyFull")]
    [InlineData("Host=db.example;Database=regent;Username=runtime;User ID=runtime;Password=secret;SSL Mode=VerifyFull")]
    [InlineData("Host=db.example;Database=regent;Username=runtime;Password=secret;Replication Mode=Logical;ReplicationMode=Physical;SSL Mode=VerifyFull")]
    [InlineData("postgres://runtime:secret@db.example/regent")]
    public async Task Guard_rejects_ambiguous_or_non_key_value_dsns(string dsn)
    {
        var guard = await RunGuardAsync(dsn);

        Assert.NotEqual(0, guard.ExitCode);
    }

    [Fact]
    public async Task Master_key_guard_and_application_acceptance_match()
    {
        var boundary = new byte[32];
        for (var index = 0; index < 16; index++) boundary[16 + index] = (byte)(0xF0 + index);
        var lowWeight = new byte[32];
        Array.Fill(lowWeight, (byte)0x01, 16, 16);
        byte[][] keys =
        [
            SHA256.HashData(Encoding.UTF8.GetBytes("regent-guard-contract-key")),
            new byte[32],
            Enumerable.Repeat((byte)0xFF, 9).Concat(new byte[23]).ToArray(),
            Enumerable.Repeat((byte)0xFF, 16).Concat(new byte[16]).ToArray(),
            lowWeight,
            boundary
        ];

        foreach (var key in keys)
        {
            var applicationAccepted = true;
            try { MasterKeyValidator.Validate(key); }
            catch (InvalidOperationException) { applicationAccepted = false; }
            var guard = await RunGuardAsync(ValidControlPlaneDsn(), Convert.ToBase64String(key));
            Assert.Equal(applicationAccepted, guard.ExitCode == 0);
        }

        var canonical = Convert.ToBase64String(keys[0]);
        var unpadded = canonical.TrimEnd('=');
        Assert.Throws<InvalidOperationException>(() => MasterKeyValidator.DecodeConfiguredKey(unpadded));
        var unpaddedGuard = await RunGuardAsync(ValidControlPlaneDsn(), unpadded);
        Assert.NotEqual(0, unpaddedGuard.ExitCode);
    }

    private static string ValidControlPlaneDsn() =>
        "Host=db.example;Database=regent;Username=runtime;Password=secret;SSL Mode=VerifyFull";

    private static async Task<(int ExitCode, string StandardError)> RunGuardAsync(
        string controlPlaneDsn, string? masterKey = null)
    {
        var root = FindRepositoryRoot();
        var startInfo = new ProcessStartInfo("sh")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add(Path.Combine(root, "scripts", "validate-production-runtime.sh"));
        var environment = new Dictionary<string, string>
        {
            ["POSTGRES_USER"] = "compose_bootstrap",
            ["POSTGRES_PASSWORD"] = "compose-test-postgres-password",
            ["CONTROLPLANE_POSTGRES_DSN"] = controlPlaneDsn,
            ["RUSTFS_ACCESS_KEY"] = "compose-test-access-key",
            ["RUSTFS_SECRET_KEY"] = "compose-test-secret-key",
            ["Runner__Token"] = "compose-test-runner-token",
            ["Metering__Token"] = "compose-test-metering-token",
            ["Gateway__AdminToken"] = "compose-test-admin-token",
            ["Gateway__KeyVault__Provider"] = "postgres",
            ["Gateway__KeyVault__RequireTls"] = "true",
            ["Gateway__KeyVault__ConnectionString"] = "Host=postgres;Database=compose_test;Username=compose_gateway;Password=compose-test-keyvault-password;SSL Mode=VerifyFull",
            ["Gateway__MasterKey"] = masterKey ?? Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes("regent-guard-contract-key"))),
            ["Telemetry__IngestToken"] = "compose-test-ingest-token",
            ["CONTROLPLANE_FRONTEND_ORIGIN"] = "https://tenant.example.test",
            ["OPERATIONS_PUBLIC_ORIGIN"] = "https://ops.example.test"
        };
        foreach (var (name, value) in environment) startInfo.Environment[name] = value;
        using var process = Process.Start(startInfo)!;
        var error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, error);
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
        return string.Join(';', defaults
            .Where(item => item.Key != canonical)
            .Select(item => $"{item.Key}={item.Value}")
            .Append($"{alias}={value}"));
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

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "scripts", "validate-production-runtime.sh"))) return directory.FullName;
        }
        throw new InvalidOperationException("Repository root was not found.");
    }
}
