#!/usr/bin/env python3
import base64
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest
from itertools import combinations

ROOT = Path(__file__).resolve().parents[1]
COMPOSE = ["docker", "compose", "--env-file", "/dev/null"]
BACKEND_SERVICES = ("controlplane", "gateway", "runner", "operations")
FRONTEND_SERVICES = ("tenant-dashboard", "ops-console")
REQUIRED_RUNTIME_VARIABLES = (
    "POSTGRES_USER",
    "POSTGRES_PASSWORD",
    "CONTROLPLANE_POSTGRES_DSN",
    "RUSTFS_ACCESS_KEY",
    "RUSTFS_SECRET_KEY",
    "Runner__Token",
    "Metering__Token",
    "Gateway__AdminToken",
    "Gateway__KeyVault__ConnectionString",
    "Gateway__MasterKey",
    "Telemetry__IngestToken",
    "CONTROLPLANE_FRONTEND_ORIGIN",
    "OPERATIONS_PUBLIC_ORIGIN",
)
RUNTIME_VARIABLES = set(REQUIRED_RUNTIME_VARIABLES) | {
    "POSTGRES_DB",
    "Storage__S3__ServiceUrl",
    "Storage__S3__Region",
    "Storage__S3__Bucket",
    "Storage__S3__ForcePathStyle",
    "Storage__S3__TimeoutSeconds",
    "Storage__S3__MaxRetries",
    "Gateway__KeyVault__Schema",
    "Gateway__KeyVault__Table",
    "Gateway__KeyVault__CommandTimeoutSeconds",
    "Gateway__KeyVault__RequireTls",
    "Gateway__ProviderMode",
    "AgentIdentity__KeyPath",
    "Identity__Mode",
    "Identity__AllowDemoLogin",
    "ModelCatalog__Mode",
    "Audit__AnchorProvider",
    "DEPLOYMENT_ID",
    "Telemetry__PendingBatchLimit",
    "Telemetry__PendingSampleLimit",
    "Telemetry__RetainedSampleLimit",
    "Telemetry__BrowserRateLimitPermitLimit",
    "Telemetry__BrowserRateLimitWindowSeconds",
    "Telemetry__PendingPayloadByteLimit",
    "Telemetry__PendingAgeLimit",
    "Telemetry__TerminalRetention",
    "Observability__Profile",
    "Observability__Signals__Metrics",
    "Observability__Signals__Logs",
    "Observability__Signals__Traces",
    "Observability__MetricIntervalSeconds",
    "Observability__Sampling",
    "Observability__Redaction",
    "Observability__OtlpEndpoint",
    "Observability__Elasticsearch__Endpoint",
    "ELASTICSEARCH_USERNAME",
    "ELASTICSEARCH_PASSWORD",
    "Observability__ServiceVersion",
}
CONTROLPLANE_DSN = "Host=postgres;Database=compose_test;Username=compose_controlplane;Password=compose-test-postgres-password;SSL Mode=Disable"
KEYVAULT_DSN = "Host=postgres;Database=compose_test;Username=compose_gateway;Password=compose-test-keyvault-password;SSL Mode=VerifyFull"
DSN_KEYWORD_ALIAS_GROUPS = {
    "username": ("Username", "User Name", "UserId", "User ID", "UID"),
    "password": ("Password", "PSW", "PWD"),
    "host": ("Host", "Server"),
    "database": ("Database", "DB"),
    "applicationname": ("Application Name", "ApplicationName"),
    "arraynullabilitymode": ("Array Nullability Mode", "ArrayNullabilityMode"),
    "autoprepareminusages": ("Auto Prepare Min Usages", "AutoPrepareMinUsages"),
    "cancellationtimeout": ("Cancellation Timeout", "CancellationTimeout"),
    "channelbinding": ("Channel Binding", "ChannelBinding"),
    "checkcertificaterevocation": ("Check Certificate Revocation", "CheckCertificateRevocation"),
    "clientencoding": ("Client Encoding", "ClientEncoding"),
    "commandtimeout": ("Command Timeout", "CommandTimeout"),
    "connectionidlelifetime": ("Connection Idle Lifetime", "ConnectionIdleLifetime"),
    "connectionlifetime": ("Connection Lifetime", "ConnectionLifetime", "Load Balance Timeout"),
    "connectionpruninginterval": ("Connection Pruning Interval", "ConnectionPruningInterval"),
    "encoding": ("Encoding",),
    "enlist": ("Enlist",),
    "gssencryptionmode": ("GSS Encryption Mode", "GssEncryptionMode"),
    "hostrecheckseconds": ("Host Recheck Seconds", "HostRecheckSeconds"),
    "includeerrordetail": ("Include Error Detail", "IncludeErrorDetail"),
    "includefailedbatchedcommand": ("Include Failed Batched Command", "IncludeFailedBatchedCommand"),
    "includerealm": ("Include Realm", "IncludeRealm"),
    "internalcommandtimeout": ("Internal Command Timeout", "InternalCommandTimeout"),
    "keepalive": ("Keepalive", "KeepAlive"),
    "kerberosservicename": ("Kerberos Service Name", "KerberosServiceName", "Krbsrvname"),
    "loadbalancehosts": ("Load Balance Hosts", "LoadBalanceHosts"),
    "loadtablecomposites": ("Load Table Composites", "LoadTableComposites"),
    "logparameters": ("Log Parameters", "LogParameters"),
    "maxautoprepare": ("Max Auto Prepare", "MaxAutoPrepare"),
    "maxpoolsize": ("Maximum Pool Size", "MaxPoolSize"),
    "minpoolsize": ("Minimum Pool Size", "MinPoolSize"),
    "multiplexing": ("Multiplexing",),
    "noresetonclose": ("No Reset On Close", "NoResetOnClose"),
    "options": ("Options",),
    "passfile": ("Passfile",),
    "persistsecurityinfo": ("Persist Security Info", "PersistSecurityInfo"),
    "pooling": ("Pooling",),
    "port": ("Port",),
    "readbuffersize": ("Read Buffer Size", "ReadBufferSize"),
    "replicationmode": ("Replication Mode", "ReplicationMode"),
    "requireauth": ("Require Auth", "RequireAuth"),
    "rootcertificate": ("Root Certificate", "RootCertificate"),
    "searchpath": ("Search Path", "SearchPath"),
    "servercompatibilitymode": ("Server Compatibility Mode", "ServerCompatibilityMode"),
    "socketreceivebuffersize": ("Socket Receive Buffer Size", "SocketReceiveBufferSize"),
    "socketsendbuffersize": ("Socket Send Buffer Size", "SocketSendBufferSize"),
    "sslcertificate": ("SSL Certificate", "SslCertificate"),
    "sslkey": ("SSL Key", "SslKey"),
    "sslmode": ("SSL Mode", "SslMode"),
    "sslnegotiation": ("SSL Negotiation", "SslNegotiation"),
    "sslpassword": ("SSL Password", "SslPassword"),
    "targetsessionattributes": ("Target Session Attributes", "TargetSessionAttributes"),
    "tcpkeepalive": ("TCP Keepalive", "TcpKeepAlive"),
    "tcpkeepaliveinterval": ("TCP Keepalive Interval", "TcpKeepAliveInterval"),
    "tcpkeepalivetime": ("TCP Keepalive Time", "TcpKeepAliveTime"),
    "timeout": ("Timeout",),
    "timezone": ("Timezone",),
    "trustservercertificate": ("Trust Server Certificate", "TrustServerCertificate"),
    "writebuffersize": ("Write Buffer Size", "WriteBufferSize"),
    "writecoalescingbufferthresholdbytes": (
        "Write Coalescing Buffer Threshold Bytes", "WriteCoalescingBufferThresholdBytes"),
}
DSN_USERNAME_ALIASES = DSN_KEYWORD_ALIAS_GROUPS["username"]
DSN_PASSWORD_ALIASES = DSN_KEYWORD_ALIAS_GROUPS["password"]
DSN_VARIABLES = (
    ("CONTROLPLANE_POSTGRES_DSN", "Disable", "compose_controlplane", "compose-test-postgres-password"),
    ("Gateway__KeyVault__ConnectionString", "VerifyFull", "compose_gateway", "compose-test-keyvault-password"),
)
PRODUCTION_ENVIRONMENT = {
    "POSTGRES_DB": "compose_test",
    "POSTGRES_USER": "compose_bootstrap",
    "POSTGRES_PASSWORD": "compose-test-postgres-password",
    "CONTROLPLANE_POSTGRES_DSN": CONTROLPLANE_DSN,
    "RUSTFS_ACCESS_KEY": "compose-test-access-key",
    "RUSTFS_SECRET_KEY": "compose-test-secret-key",
    "Storage__S3__ServiceUrl": "http://rustfs:9000",
    "Storage__S3__Region": "us-east-1",
    "Storage__S3__Bucket": "compose-test-artifacts",
    "Storage__S3__ForcePathStyle": "true",
    "Storage__S3__TimeoutSeconds": "120",
    "Storage__S3__MaxRetries": "2",
    "Runner__Token": "compose-test-runner-token",
    "Metering__Token": "compose-test-metering-token",
    "Gateway__AdminToken": "compose-test-admin-token",
    "Gateway__KeyVault__ConnectionString": KEYVAULT_DSN,
    "Gateway__KeyVault__Schema": "keyvault",
    "Gateway__KeyVault__Table": "model_keys",
    "Gateway__KeyVault__CommandTimeoutSeconds": "15",
    "Gateway__KeyVault__RequireTls": "true",
    "Gateway__MasterKey": base64.b64encode(
        hashlib.sha256(b"regent-compose-test-master-key-v1").digest()
    ).decode("ascii"),
    "Telemetry__IngestToken": "compose-test-ingest-token",
    "CONTROLPLANE_FRONTEND_ORIGIN": "https://tenant.example.test",
    "OPERATIONS_PUBLIC_ORIGIN": "https://ops.example.test",
}
OBSERVABILITY_ENVIRONMENT = {
    "Observability__Profile": "elastic",
    "Observability__Signals__Metrics": "false",
    "Observability__Signals__Logs": "true",
    "Observability__Signals__Traces": "false",
    "Observability__MetricIntervalSeconds": "45",
    "Observability__Sampling": "0.25",
    "Observability__Redaction": "strict",
    "Observability__OtlpEndpoint": "https://collector.example.test:4317",
    "Observability__Elasticsearch__Endpoint": "https://elastic.example.test:9200",
    "ELASTICSEARCH_USERNAME": "compose-test-elastic-user",
    "ELASTICSEARCH_PASSWORD": "compose-test-elastic-password",
    "Observability__ServiceVersion": "compose-test-version",
}
def load_known_development_credentials():
    result = subprocess.run(
        [str(ROOT / "scripts/validate-production-runtime.sh"), "--list-known-development-credentials"],
        text=True,
        capture_output=True,
        check=True,
    )
    credentials = {}
    for line in result.stdout.splitlines():
        name, value = line.split("=", 1)
        credentials.setdefault(name, []).append(value)
    return {name: tuple(values) for name, values in credentials.items()}


KNOWN_DEVELOPMENT_CREDENTIALS = load_known_development_credentials()
OBSERVABILITY_KEYS = {
    "Observability__Profile",
    "Observability__Signals__Metrics",
    "Observability__Signals__Logs",
    "Observability__Signals__Traces",
    "Observability__MetricIntervalSeconds",
    "Observability__Sampling",
    "Observability__Redaction",
    "Observability__OtlpEndpoint",
    "Observability__Elasticsearch__Endpoint",
    "Observability__Elasticsearch__Username",
    "Observability__Elasticsearch__Password",
    "Observability__ServiceName",
    "Observability__ServiceVersion",
}


def compose_command(*files, arguments=("config", "--format", "json"), overrides=None, profiles=(), project=None, root=ROOT):
    environment = os.environ.copy()
    for name in RUNTIME_VARIABLES:
        environment.pop(name, None)
    environment.update(overrides or {})
    command = [*COMPOSE]
    if project:
        command.extend(("-p", project))
    for path in files:
        command.extend(("-f", path))
    for profile in profiles:
        command.extend(("--profile", profile))
    command.extend(arguments)
    return subprocess.run(command, cwd=root, env=environment, text=True, capture_output=True, check=False)


def compose_config(*files, overrides=None, profiles=()):
    return compose_command(*files, overrides=overrides, profiles=profiles)


def production_config(overrides=None, profiles=()):
    environment = {**PRODUCTION_ENVIRONMENT, **OBSERVABILITY_ENVIRONMENT, **(overrides or {})}
    return compose_config("compose.yaml", "compose.production.yaml", overrides=environment, profiles=profiles)


def production_guard(overrides=None, *, up=False, project=None, root=ROOT):
    environment = {**PRODUCTION_ENVIRONMENT, **OBSERVABILITY_ENVIRONMENT, **(overrides or {})}
    if up:
        arguments = (
            "up", "--no-build", "--abort-on-container-exit",
            "--exit-code-from", "production-config-guard", "production-config-guard",
        )
    else:
        arguments = ("run", "--rm", "-T", "--no-deps", "production-config-guard")
    return compose_command(
        "compose.yaml",
        "compose.production.yaml",
        arguments=arguments,
        overrides=environment,
        project=project,
        root=root,
    )


def runtime_guard(overrides=None):
    environment = os.environ.copy()
    for name in RUNTIME_VARIABLES:
        environment.pop(name, None)
    environment.update({
        **PRODUCTION_ENVIRONMENT,
        **OBSERVABILITY_ENVIRONMENT,
        "Gateway__KeyVault__Provider": "postgres",
        "Gateway__KeyVault__RequireTls": "true",
        **(overrides or {}),
    })
    return subprocess.run(
        ["sh", str(ROOT / "scripts/validate-production-runtime.sh")],
        cwd=ROOT,
        env=environment,
        text=True,
        capture_output=True,
        check=False,
    )


def production_dsn(ssl_mode, *fields):
    return f"Host=postgres;Database=compose_test;{';'.join(fields)};SSL Mode={ssl_mode}"


def dsn_with_keyword_fields(ssl_mode, username, password, fields, omitted=()):
    defaults = (
        ("Host", "host", "postgres"),
        ("Database", "database", "compose_test"),
        ("Username", "username", username),
        ("Password", "password", password),
        ("SSL Mode", "sslmode", ssl_mode),
    )
    parts = [f"{keyword}={value}" for keyword, canonical, value in defaults if canonical not in omitted]
    parts.extend(fields)
    return ";".join(parts)


def keyword_sample_value(canonical, ssl_mode, username, password):
    boolean_keywords = {
        "checkcertificaterevocation", "enlist", "includeerrordetail", "includefailedbatchedcommand",
        "includerealm", "loadbalancehosts", "loadtablecomposites", "logparameters",
        "multiplexing", "noresetonclose", "persistsecurityinfo", "pooling",
        "tcpkeepalive", "trustservercertificate",
    }
    enum_values = {
        "arraynullabilitymode": "PerInstance",
        "channelbinding": "Prefer",
        "gssencryptionmode": "Prefer",
        "replicationmode": "Logical",
        "servercompatibilitymode": "None",
        "sslnegotiation": "Postgres",
        "targetsessionattributes": "Any",
    }
    if canonical in boolean_keywords:
        return "true"
    if canonical in enum_values:
        return enum_values[canonical]
    if canonical in {"clientencoding", "encoding"}:
        return "UTF8"
    if canonical == "requireauth":
        return "ScramSHA256"
    if canonical == "port":
        return "5432"
    if canonical == "internalcommandtimeout":
        return "3"
    if canonical == "timezone":
        return "UTC"
    return {
        "host": "postgres",
        "database": "compose_test",
        "username": username,
        "password": password,
        "sslmode": ssl_mode,
    }.get(canonical, "1")


class ProductionComposeTests(unittest.TestCase):
    def test_each_required_runtime_variable_fails_config_quiet_when_empty(self):
        for variable in REQUIRED_RUNTIME_VARIABLES:
            with self.subTest(variable=variable):
                result = compose_command(
                    "compose.yaml",
                    "compose.production.yaml",
                    arguments=("config", "--quiet"),
                    overrides={**PRODUCTION_ENVIRONMENT, variable: ""},
                )
                self.assertNotEqual(0, result.returncode)
                self.assertIn(variable, result.stderr)

    def test_missing_runtime_variable_fails_up_dry_run(self):
        result = compose_command(
            "compose.yaml",
            "compose.production.yaml",
            arguments=("up", "--dry-run"),
            overrides={**PRODUCTION_ENVIRONMENT, "Telemetry__IngestToken": ""},
        )
        self.assertNotEqual(0, result.returncode)
        self.assertIn("Telemetry__IngestToken", result.stderr)

    def test_known_development_credentials_fail_configuration_guard(self):
        for variable, values in KNOWN_DEVELOPMENT_CREDENTIALS.items():
            for value in values:
                with self.subTest(variable=variable, value=value):
                    result = production_guard({variable: value})
                    self.assertNotEqual(0, result.returncode)
                    self.assertIn(variable, result.stderr)

    def test_known_development_credentials_fail_up(self):
        project = f"regent-compose-guard-{os.getpid()}"
        try:
            for variable, values in KNOWN_DEVELOPMENT_CREDENTIALS.items():
                for value in values:
                    with self.subTest(variable=variable, value=value):
                        result = production_guard({variable: value}, up=True, project=project)
                        self.assertNotEqual(0, result.returncode)
                        self.assertIn(variable, result.stderr)
        finally:
            compose_command(
                "compose.yaml",
                "compose.production.yaml",
                arguments=("down", "--volumes", "--remove-orphans"),
                overrides={**PRODUCTION_ENVIRONMENT, **OBSERVABILITY_ENVIRONMENT},
                project=project,
            )

    def test_whitespace_production_secrets_and_dsns_fail_configuration_guard(self):
        variables = tuple(name for name in REQUIRED_RUNTIME_VARIABLES if not name.endswith("_ORIGIN"))
        for variable in variables:
            for value in (" \t ", " padded-value "):
                with self.subTest(variable=variable, value=value):
                    result = production_guard({variable: value})
                    self.assertNotEqual(0, result.returncode)
                    self.assertIn(variable, result.stderr)
                    self.assertNotIn(value, result.stderr)

    def test_known_development_credentials_embedded_in_runtime_dsns_fail_guard(self):
        for variable in ("CONTROLPLANE_POSTGRES_DSN", "Gateway__KeyVault__ConnectionString"):
            for field, value in (("Username", "regent"), ("Password", "regent_dev_only")):
                with self.subTest(variable=variable, field=field):
                    dsn = f"Host=postgres;Database=compose_test;{field}={value};SSL Mode=VerifyFull"
                    result = production_guard({variable: dsn})
                    self.assertNotEqual(0, result.returncode)
                    self.assertIn(variable, result.stderr)
                    self.assertNotIn(dsn, result.stderr)

    def assert_dsn_rejected(self, variable, dsn):
        result = runtime_guard({variable: dsn})
        self.assertNotEqual(0, result.returncode)
        self.assertIn(variable, result.stderr)
        self.assertNotIn(dsn, result.stderr)
        self.assertNotIn("regent_dev_only", result.stderr)

    def assert_dsn_accepted(self, variable, dsn):
        result = runtime_guard({variable: dsn})
        self.assertEqual(0, result.returncode, result.stderr)

    def test_dsn_parser_rejects_every_known_credential_alias(self):
        for variable, ssl_mode, username, password in DSN_VARIABLES:
            for alias in DSN_USERNAME_ALIASES:
                for variant in (alias, alias.swapcase()):
                    with self.subTest(variable=variable, alias=variant, credential="username"):
                        self.assert_dsn_rejected(variable, dsn_with_keyword_fields(
                            ssl_mode, username, password,
                            [f"{variant}='regent'"], omitted=("username",)))
            for alias in DSN_PASSWORD_ALIASES:
                for variant in (alias, alias.swapcase()):
                    with self.subTest(variable=variable, alias=variant, credential="password"):
                        self.assert_dsn_rejected(variable, dsn_with_keyword_fields(
                            ssl_mode, username, password,
                            [f"{variant}=\"regent_dev_only\""], omitted=("password",)))

    def test_dsn_parser_accepts_every_npgsql_keyword_alias(self):
        for variable, ssl_mode, username, password in DSN_VARIABLES:
            for canonical, aliases in DSN_KEYWORD_ALIAS_GROUPS.items():
                for alias in aliases:
                    value = keyword_sample_value(canonical, ssl_mode, username, password)
                    dsn = dsn_with_keyword_fields(
                        ssl_mode, username, password, [f"{alias}={value}"], omitted=(canonical,))
                    with self.subTest(variable=variable, canonical=canonical, alias=alias):
                        self.assert_dsn_accepted(variable, dsn)

    def test_dsn_parser_rejects_duplicate_fields_and_alias_pairs(self):
        for variable, ssl_mode, username, password in DSN_VARIABLES:
            for canonical, aliases in DSN_KEYWORD_ALIAS_GROUPS.items():
                value = keyword_sample_value(canonical, ssl_mode, username, password)
                pairs = [(alias, alias) for alias in aliases]
                pairs.extend(combinations(aliases, 2))
                for first, second in pairs:
                    dsn = dsn_with_keyword_fields(
                        ssl_mode, username, password,
                        [f"{first}={value}", f"{second}={value}"], omitted=(canonical,))
                    with self.subTest(variable=variable, canonical=canonical, first=first, second=second):
                        self.assert_dsn_rejected(variable, dsn)

    def test_dsn_parser_rejects_uri_schemes_and_quoted_case_bypasses(self):
        for variable, ssl_mode, username, password in DSN_VARIABLES:
            bypasses = [
                f"{scheme}://regent:regent_dev_only@postgres:5432/compose_test"
                for scheme in ("postgres", "postgresql", "POSTGRES", "POSTGRESQL", "PoStGrEs", "PoStGrEsQl")
            ]
            bypasses.extend((
                production_dsn(ssl_mode, "UsErNaMe='regent'", "PaSsWoRd='regent_dev_only'"),
                production_dsn(ssl_mode, 'UserId="regent"', 'PWD="regent_dev_only"'),
                production_dsn(ssl_mode, "User ID='regent'", "Password='regent_dev_only'"),
                production_dsn(ssl_mode, "USERNAME=regent", "PASSWORD=regent_dev_only"),
            ))
            for dsn in bypasses:
                with self.subTest(variable=variable, dsn=dsn):
                    self.assert_dsn_rejected(variable, dsn)

    def test_dsn_parser_accepts_quoted_values_and_case_variants_for_every_alias(self):
        for variable, ssl_mode, username, password in DSN_VARIABLES:
            for canonical, aliases in DSN_KEYWORD_ALIAS_GROUPS.items():
                for alias in aliases:
                    value = keyword_sample_value(canonical, ssl_mode, username, password)
                    dsn = dsn_with_keyword_fields(
                        ssl_mode, username, password,
                        [f"{alias.swapcase()}='{value}'"], omitted=(canonical,))
                    with self.subTest(variable=variable, canonical=canonical, alias=alias):
                        self.assert_dsn_accepted(variable, dsn)
            self.assert_dsn_accepted(variable, production_dsn(
                ssl_mode, f"Username={username}", "Password='compose-test;''password'"))

    def test_runtime_dsns_reject_postgres_bootstrap_identity_with_every_alias(self):
        bootstrap_user = PRODUCTION_ENVIRONMENT["POSTGRES_USER"]
        for variable, ssl_mode, username, password in DSN_VARIABLES:
            for alias in DSN_USERNAME_ALIASES:
                dsn = dsn_with_keyword_fields(
                    ssl_mode, username, password,
                    [f"{alias} = '{bootstrap_user}'"], omitted=("username",))
                with self.subTest(variable=variable, alias=alias):
                    result = runtime_guard({variable: dsn})
                    self.assertNotEqual(0, result.returncode)
                    self.assertIn(variable, result.stderr)
                    self.assertNotIn(bootstrap_user, result.stderr)

    def test_runtime_dsns_reject_shared_roles_and_equivalent_dsns(self):
        for controlplane_alias in DSN_USERNAME_ALIASES:
            for gateway_alias in DSN_USERNAME_ALIASES:
                controlplane = dsn_with_keyword_fields(
                    "Disable", "compose_controlplane", "compose-test-postgres-password",
                    [f"{controlplane_alias}='shared_runtime'"], omitted=("username",))
                gateway = dsn_with_keyword_fields(
                    "VerifyFull", "compose_gateway", "compose-test-keyvault-password",
                    [f"{gateway_alias}='shared_runtime'"], omitted=("username",))
                with self.subTest(controlplane_alias=controlplane_alias, gateway_alias=gateway_alias):
                    result = runtime_guard({
                        "CONTROLPLANE_POSTGRES_DSN": controlplane,
                        "Gateway__KeyVault__ConnectionString": gateway,
                    })
                    self.assertNotEqual(0, result.returncode)
                    self.assertIn("distinct usernames", result.stderr)

        result = runtime_guard({
            "CONTROLPLANE_POSTGRES_DSN": KEYVAULT_DSN,
            "Gateway__KeyVault__ConnectionString": KEYVAULT_DSN,
        })
        self.assertNotEqual(0, result.returncode)
        self.assertIn("distinct", result.stderr)

    def test_dsn_parser_rejects_unsupported_user_alias_and_unknown_keywords(self):
        for variable, ssl_mode, username, password in DSN_VARIABLES:
            for keyword in ("User", "Unknown Keyword"):
                dsn = dsn_with_keyword_fields(
                    ssl_mode, username, password, [f"{keyword}=value"])
                with self.subTest(variable=variable, keyword=keyword):
                    self.assert_dsn_rejected(variable, dsn)

    def test_dsn_parser_accepts_replication_mode_aliases(self):
        for variable, ssl_mode, username, password in DSN_VARIABLES:
            for alias in ("Replication Mode", "ReplicationMode"):
                dsn = dsn_with_keyword_fields(
                    ssl_mode, username, password, [f"{alias}=Logical"])
                with self.subTest(variable=variable, alias=alias):
                    self.assert_dsn_accepted(variable, dsn)

    def test_dsn_parser_rejects_invalid_npgsql_values(self):
        for variable, ssl_mode, username, password in DSN_VARIABLES:
            for field in ("Port=invalid", "Pooling=maybe", "SSL Mode=Invalid"):
                dsn = dsn_with_keyword_fields(
                    ssl_mode, username, password, [field], omitted=("sslmode",) if field.startswith("SSL Mode") else ())
                with self.subTest(variable=variable, field=field):
                    self.assert_dsn_rejected(variable, dsn)

    def test_master_key_rejects_zero_repeated_invalid_and_short_values(self):
        invalid_keys = (
            base64.b64encode(bytes(32)).decode("ascii"),
            base64.b64encode(bytes([7]) * 32).decode("ascii"),
            base64.b64encode(bytes([1]) + bytes(31)).decode("ascii"),
            base64.b64encode(bytes(31) + bytes([1])).decode("ascii"),
            base64.b64encode(bytes(16) + bytes([1]) * 16).decode("ascii"),
            base64.b64encode(bytes([0xFE]) * 16 + bytes([0xFF]) * 16).decode("ascii"),
            base64.b64encode(bytes(23) + bytes([0xFF]) * 9).decode("ascii"),
            base64.b64encode(bytes(16) + bytes([0xFF]) * 16).decode("ascii"),
            base64.b64encode(bytes(24) + bytes([0xFF]) * 8).decode("ascii"),
            base64.b64encode(bytes(25) + bytes([0xFF]) * 7).decode("ascii"),
            base64.b64encode(bytes(range(31))).decode("ascii"),
            "not-base64!",
        )
        for value in invalid_keys:
            with self.subTest(value=value):
                result = production_guard({"Gateway__MasterKey": value})
                self.assertNotEqual(0, result.returncode)
                self.assertIn("Gateway__MasterKey", result.stderr)
                self.assertNotIn(value, result.stderr)

    def test_master_key_rejects_unpadded_and_noncanonical_base64(self):
        canonical = base64.b64encode(
            hashlib.sha256(b"regent-compose-test-master-key-v1").digest()
        ).decode("ascii")
        alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/"
        last_data_index = alphabet.index(canonical[-2])
        mutated = canonical[:-2] + alphabet[(last_data_index // 4 * 4) + (last_data_index + 1) % 4] + "="
        unpadded = canonical.rstrip("=")
        gnu_decode = subprocess.run(
            ["base64", "-d"], input=unpadded.encode("ascii"), capture_output=True, check=False)
        self.assertEqual(0, gnu_decode.returncode, gnu_decode.stderr)

        for value in (unpadded, canonical[:10] + "\n" + canonical[10:], mutated):
            with self.subTest(value=value):
                result = runtime_guard({"Gateway__MasterKey": value})
                self.assertNotEqual(0, result.returncode)
                self.assertIn("Gateway__MasterKey", result.stderr)
                self.assertNotIn(value, result.stderr)

    def test_production_origins_reject_canonical_equivalence(self):
        equivalent_pairs = (
            ("https://tenant.example.test", "https://TENANT.EXAMPLE.TEST"),
            ("https://tenant.example.test", "https://tenant.example.test:443"),
            ("https://TENANT.example.test:443", "https://tenant.example.test:0443"),
            ("https://[2001:db8::1]", "https://[2001:DB8::1]:443"),
        )
        for controlplane, operations in equivalent_pairs:
            with self.subTest(controlplane=controlplane, operations=operations):
                result = runtime_guard({
                    "CONTROLPLANE_FRONTEND_ORIGIN": controlplane,
                    "OPERATIONS_PUBLIC_ORIGIN": operations,
                })
                self.assertNotEqual(0, result.returncode)
                self.assertIn("must be distinct", result.stderr)

        accepted = runtime_guard({
            "CONTROLPLANE_FRONTEND_ORIGIN": "https://TENANT.EXAMPLE.TEST:443",
            "OPERATIONS_PUBLIC_ORIGIN": "https://ops.example.test",
        })
        self.assertEqual(0, accepted.returncode, accepted.stderr)

    def test_production_origins_must_be_exact_non_loopback_https(self):
        for variable in ("CONTROLPLANE_FRONTEND_ORIGIN", "OPERATIONS_PUBLIC_ORIGIN"):
            for value in (
                "http://tenant.example.test",
                "https://tenant.example.test/",
                "https://tenant.example.test/path",
                "https://tenant.example.test?query=1",
                "https://localhost:5173",
                "https://127.0.0.1:5173",
            ):
                with self.subTest(variable=variable, value=value):
                    result = production_guard({variable: value})
                    self.assertNotEqual(0, result.returncode)
                    self.assertIn(variable, result.stderr)

    def test_production_forces_keyvault_tls_and_rejects_disabled_override(self):
        result = production_config({"Gateway__KeyVault__RequireTls": "false"})
        self.assertEqual(0, result.returncode, result.stderr)
        services = json.loads(result.stdout)["services"]
        self.assertEqual("true", services["gateway"]["environment"]["Gateway__KeyVault__RequireTls"])

        rejected = production_guard({"Gateway__KeyVault__RequireTls": "false"})
        self.assertNotEqual(0, rejected.returncode)
        self.assertIn("Gateway__KeyVault__RequireTls", rejected.stderr)

        for ssl_mode in ("Disable", "Require", "VerifyCA"):
            with self.subTest(ssl_mode=ssl_mode):
                rejected = production_guard({
                    "Gateway__KeyVault__ConnectionString":
                        f"Host=postgres;Database=compose_test;Username=compose_gateway;Password=compose-test-keyvault-password;SSL Mode={ssl_mode}"
                })
                self.assertNotEqual(0, rejected.returncode)
                self.assertIn("Gateway__KeyVault__ConnectionString", rejected.stderr)

    def test_production_config_quiet_accepts_complete_runtime_configuration(self):
        result = compose_command(
            "compose.yaml",
            "compose.production.yaml",
            arguments=("config", "--quiet"),
            overrides={**PRODUCTION_ENVIRONMENT, **OBSERVABILITY_ENVIRONMENT},
        )
        self.assertEqual(0, result.returncode, result.stderr)
        guard = production_guard()
        self.assertEqual(0, guard.returncode, guard.stderr)

    def test_tracked_production_files_validate_without_override_or_local_env(self):
        tracked_runtime_files = (
            "compose.yaml",
            "compose.production.yaml",
            ".env.example",
            ".dockerignore",
            "deploy/Dockerfile.backend",
            "deploy/Dockerfile.frontend",
            "deploy/nginx-spa.conf",
            "deploy/nginx-ops-spa.conf",
            "deploy/nginx-entrypoint.sh",
            "deploy/nginx-telemetry-limits.conf",
            "scripts/validate-production-runtime.sh",
        )
        with tempfile.TemporaryDirectory(prefix="regent-clean-compose-") as directory:
            root = Path(directory)
            for relative in tracked_runtime_files:
                destination = root / relative
                destination.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(ROOT / relative, destination)
            self.assertFalse((root / "compose.override.yaml").exists())
            self.assertFalse((root / ".env").exists())

            result = compose_command(
                "compose.yaml",
                "compose.production.yaml",
                arguments=("config", "--quiet"),
                overrides={**PRODUCTION_ENVIRONMENT, **OBSERVABILITY_ENVIRONMENT},
                root=root,
            )
            self.assertEqual(0, result.returncode, result.stderr)
            guard = production_guard(root=root)
            self.assertEqual(0, guard.returncode, guard.stderr)

    def test_build_does_not_require_runtime_secrets_or_origins(self):
        result = compose_command("compose.yaml", arguments=("build", "--print"))
        self.assertEqual(0, result.returncode, result.stderr)
        build = json.loads(result.stdout)
        self.assertEqual(
            {"controlplane", "gateway", "runner", "operations", "tenant-dashboard", "ops-console"},
            set(build["target"]),
        )
        allowed_arguments = {"PROJECT", "APP", "HTML_DIR", "NGINX_CONF"}
        for target in build["target"].values():
            self.assertLessEqual(set(target.get("args", {})), allowed_arguments)
        for value in PRODUCTION_ENVIRONMENT.values():
            self.assertNotIn(value, result.stdout)

    def test_production_merged_configuration_covers_every_service(self):
        result = production_config(profiles=("observability",))
        self.assertEqual(0, result.returncode, result.stderr)
        services = json.loads(result.stdout)["services"]
        self.assertEqual(
            {"production-config-guard", "postgres", "rustfs", "otel-collector", *BACKEND_SERVICES, *FRONTEND_SERVICES},
            set(services),
        )
        self.assertEqual(
            "service_completed_successfully",
            services["postgres"]["depends_on"]["production-config-guard"]["condition"],
        )
        self.assertEqual(
            "service_completed_successfully",
            services["rustfs"]["depends_on"]["production-config-guard"]["condition"],
        )
        for name in ("otel-collector", "operations"):
            with self.subTest(guard_dependency=name):
                self.assertEqual(
                    "service_completed_successfully",
                    services[name]["depends_on"]["production-config-guard"]["condition"],
                )

        for name in BACKEND_SERVICES:
            with self.subTest(service=name):
                environment = services[name]["environment"]
                self.assertEqual("Production", environment["ASPNETCORE_ENVIRONMENT"])
                self.assertLessEqual(
                    {key for key in environment if key.startswith("Observability__")},
                    OBSERVABILITY_KEYS,
                )
        self.assertEqual("Production", services["runner"]["environment"]["DOTNET_ENVIRONMENT"])

        for name in ("postgres", "rustfs"):
            self.assertFalse(services[name].get("profiles"))
        for name, service in services.items():
            with self.subTest(ports=name):
                if name in FRONTEND_SERVICES:
                    self.assertTrue(service.get("ports"))
                    self.assertTrue(all(port.get("host_ip") == "127.0.0.1" for port in service["ports"]))
                else:
                    self.assertFalse(service.get("ports"))

    def test_production_storage_keyvault_tokens_and_origins_are_injected(self):
        result = production_config()
        self.assertEqual(0, result.returncode, result.stderr)
        services = json.loads(result.stdout)["services"]
        controlplane = services["controlplane"]["environment"]
        self.assertEqual("Postgres", controlplane["Storage__Provider"])
        self.assertEqual("false", controlplane["Storage__UseInMemory"])
        self.assertEqual(CONTROLPLANE_DSN, controlplane["ConnectionStrings__Postgres"])
        self.assertEqual("S3", controlplane["Storage__ObjectProvider"])
        self.assertEqual("http://rustfs:9000", controlplane["Storage__S3__ServiceUrl"])
        self.assertEqual("compose-test-artifacts", controlplane["Storage__S3__Bucket"])
        self.assertEqual("compose-test-access-key", controlplane["Storage__S3__AccessKey"])
        self.assertEqual("compose-test-secret-key", controlplane["Storage__S3__SecretKey"])
        self.assertEqual("true", controlplane["Storage__S3__ForcePathStyle"])
        self.assertEqual("120", controlplane["Storage__S3__TimeoutSeconds"])
        self.assertEqual("2", controlplane["Storage__S3__MaxRetries"])
        self.assertEqual("compose-test-runner-token", controlplane["Runner__Token"])
        self.assertEqual("compose-test-metering-token", controlplane["Metering__Token"])
        self.assertEqual("https://tenant.example.test", controlplane["Frontend__Origins__0"])
        self.assertEqual("https://tenant.example.test", controlplane["Frontend__TenantUrl"])
        self.assertFalse(any(key.startswith("Frontend__Origins__") and "localhost" in value
                             for key, value in controlplane.items()))
        self.assertEqual("false", controlplane["Identity__AllowDemoLogin"])

        gateway = services["gateway"]["environment"]
        self.assertEqual("compose-test-admin-token", gateway["Gateway__AdminToken"])
        self.assertEqual("compose-test-metering-token", gateway["Gateway__MeteringToken"])
        self.assertEqual("postgres", gateway["Gateway__KeyVault__Provider"])
        self.assertEqual(KEYVAULT_DSN, gateway["Gateway__KeyVault__ConnectionString"])
        self.assertEqual("keyvault", gateway["Gateway__KeyVault__Schema"])
        self.assertEqual("model_keys", gateway["Gateway__KeyVault__Table"])
        self.assertEqual("15", gateway["Gateway__KeyVault__CommandTimeoutSeconds"])
        self.assertEqual("true", gateway["Gateway__KeyVault__RequireTls"])
        self.assertEqual(PRODUCTION_ENVIRONMENT["Gateway__MasterKey"], gateway["Gateway__MasterKey"])
        self.assertEqual("compose-test-runner-token", services["runner"]["environment"]["Runner__Token"])

        operations = services["operations"]["environment"]
        self.assertEqual("false", operations["Operations__AllowDemoLogin"])
        self.assertEqual("https://ops.example.test", operations["Operations__PublicOrigin"])
        self.assertFalse(any(key.startswith("Operations__AllowedOrigins__") for key in operations))
        self.assertEqual("compose-test-ingest-token", operations["Telemetry__IngestToken"])
        for name in FRONTEND_SERVICES:
            self.assertEqual(
                "compose-test-ingest-token",
                services[name]["environment"]["REGENT_TELEMETRY_INGEST_TOKEN"],
            )

    def test_non_default_observability_settings_reach_every_backend(self):
        result = production_config()
        self.assertEqual(0, result.returncode, result.stderr)
        services = json.loads(result.stdout)["services"]
        expected = {
            "Observability__Profile": "elastic",
            "Observability__Signals__Metrics": "false",
            "Observability__Signals__Logs": "true",
            "Observability__Signals__Traces": "false",
            "Observability__MetricIntervalSeconds": "45",
            "Observability__Sampling": "0.25",
            "Observability__Redaction": "strict",
            "Observability__OtlpEndpoint": "https://collector.example.test:4317",
            "Observability__Elasticsearch__Endpoint": "https://elastic.example.test:9200",
            "Observability__Elasticsearch__Username": "compose-test-elastic-user",
            "Observability__Elasticsearch__Password": "compose-test-elastic-password",
            "Observability__ServiceVersion": "compose-test-version",
        }
        service_names = {
            "controlplane": "regent-controlplane",
            "gateway": "regent-gateway",
            "runner": "regent-runner",
            "operations": "regent-operations",
        }
        for name, service_name in service_names.items():
            with self.subTest(service=name):
                environment = services[name]["environment"]
                for key, value in expected.items():
                    self.assertEqual(value, environment[key])
                self.assertEqual(service_name, environment["Observability__ServiceName"])

    def test_env_example_only_advertises_compose_inputs(self):
        compose_text = (ROOT / "compose.yaml").read_text(encoding="utf-8")
        compose_text += (ROOT / "compose.production.yaml").read_text(encoding="utf-8")
        example = {}
        for line in (ROOT / ".env.example").read_text(encoding="utf-8").splitlines():
            if not line or line.startswith("#"):
                continue
            key, separator, value = line.partition("=")
            with self.subTest(variable=key):
                self.assertEqual("=", separator)
                self.assertIn("${" + key, compose_text)
            example[key] = value
        for variable in ("POSTGRES_USER", "POSTGRES_PASSWORD", "RUSTFS_ACCESS_KEY", "RUSTFS_SECRET_KEY"):
            with self.subTest(production_value=variable):
                self.assertEqual("", example[variable])

    def test_base_development_compose_remains_local_only(self):
        result = compose_config(
            "compose.yaml",
            profiles=("postgres", "rustfs", "observability"),
        )
        self.assertEqual(0, result.returncode, result.stderr)
        services = json.loads(result.stdout)["services"]
        for name in BACKEND_SERVICES:
            with self.subTest(service=name):
                self.assertEqual("Development", services[name]["environment"]["ASPNETCORE_ENVIRONMENT"])
        self.assertEqual("Development", services["runner"]["environment"]["DOTNET_ENVIRONMENT"])
        self.assertEqual("http://localhost:5173", services["controlplane"]["environment"]["Frontend__Origins__0"])
        self.assertEqual("http://localhost:4173", services["operations"]["environment"]["Operations__AllowedOrigins__0"])
        self.assertEqual("Sqlite", services["controlplane"]["environment"]["Storage__Provider"])
        self.assertEqual("Local", services["controlplane"]["environment"]["Storage__ObjectProvider"])
        self.assertEqual("local", services["gateway"]["environment"]["Gateway__KeyVault__Provider"])
        self.assertEqual("regent", services["postgres"]["environment"]["POSTGRES_USER"])
        self.assertEqual("regent_dev_only", services["postgres"]["environment"]["POSTGRES_PASSWORD"])
        self.assertEqual("regent", services["rustfs"]["environment"]["RUSTFS_ACCESS_KEY"])
        self.assertEqual("regent_dev_only", services["rustfs"]["environment"]["RUSTFS_SECRET_KEY"])
        for name, service in services.items():
            for port in service.get("ports", []):
                with self.subTest(port=name, published=port.get("published")):
                    self.assertEqual("127.0.0.1", port.get("host_ip"))


if __name__ == "__main__":
    unittest.main()
