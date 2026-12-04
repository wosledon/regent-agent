using System.Text;
using Npgsql;

namespace RegentAgent.Storage.Configuration;

public static class PostgresConnectionStringValidator
{
    internal static readonly string[][] KeywordGroups =
    [
        ["username", "Username", "User Name", "UserID", "User ID", "UID"],
        ["password", "Password", "PSW", "PWD"],
        ["host", "Host", "Server"],
        ["database", "Database", "DB"],
        ["applicationname", "Application Name", "ApplicationName"],
        ["arraynullabilitymode", "Array Nullability Mode", "ArrayNullabilityMode"],
        ["autoprepareminusages", "Auto Prepare Min Usages", "AutoPrepareMinUsages"],
        ["cancellationtimeout", "Cancellation Timeout", "CancellationTimeout"],
        ["channelbinding", "Channel Binding", "ChannelBinding"],
        ["checkcertificaterevocation", "Check Certificate Revocation", "CheckCertificateRevocation"],
        ["clientencoding", "Client Encoding", "ClientEncoding"],
        ["commandtimeout", "Command Timeout", "CommandTimeout"],
        ["connectionidlelifetime", "Connection Idle Lifetime", "ConnectionIdleLifetime"],
        ["connectionlifetime", "Connection Lifetime", "ConnectionLifetime", "Load Balance Timeout"],
        ["connectionpruninginterval", "Connection Pruning Interval", "ConnectionPruningInterval"],
        ["encoding", "Encoding"],
        ["enlist", "Enlist"],
        ["gssencryptionmode", "GSS Encryption Mode", "GssEncryptionMode"],
        ["hostrecheckseconds", "Host Recheck Seconds", "HostRecheckSeconds"],
        ["includeerrordetail", "Include Error Detail", "IncludeErrorDetail"],
        ["includefailedbatchedcommand", "Include Failed Batched Command", "IncludeFailedBatchedCommand"],
        ["includerealm", "Include Realm", "IncludeRealm"],
        ["internalcommandtimeout", "Internal Command Timeout", "InternalCommandTimeout"],
        ["keepalive", "Keepalive", "KeepAlive"],
        ["kerberosservicename", "Kerberos Service Name", "KerberosServiceName", "Krbsrvname"],
        ["loadbalancehosts", "Load Balance Hosts", "LoadBalanceHosts"],
        ["loadtablecomposites", "Load Table Composites", "LoadTableComposites"],
        ["logparameters", "Log Parameters", "LogParameters"],
        ["maxautoprepare", "Max Auto Prepare", "MaxAutoPrepare"],
        ["maxpoolsize", "Maximum Pool Size", "MaxPoolSize"],
        ["minpoolsize", "Minimum Pool Size", "MinPoolSize"],
        ["multiplexing", "Multiplexing"],
        ["noresetonclose", "No Reset On Close", "NoResetOnClose"],
        ["options", "Options"],
        ["passfile", "Passfile"],
        ["persistsecurityinfo", "Persist Security Info", "PersistSecurityInfo"],
        ["pooling", "Pooling"],
        ["port", "Port"],
        ["readbuffersize", "Read Buffer Size", "ReadBufferSize"],
        ["replicationmode", "Replication Mode", "ReplicationMode"],
        ["requireauth", "Require Auth", "RequireAuth"],
        ["rootcertificate", "Root Certificate", "RootCertificate"],
        ["searchpath", "Search Path", "SearchPath"],
        ["servercompatibilitymode", "Server Compatibility Mode", "ServerCompatibilityMode"],
        ["socketreceivebuffersize", "Socket Receive Buffer Size", "SocketReceiveBufferSize"],
        ["socketsendbuffersize", "Socket Send Buffer Size", "SocketSendBufferSize"],
        ["sslcertificate", "SSL Certificate", "SslCertificate"],
        ["sslkey", "SSL Key", "SslKey"],
        ["sslmode", "SSL Mode", "SslMode"],
        ["sslnegotiation", "SSL Negotiation", "SslNegotiation"],
        ["sslpassword", "SSL Password", "SslPassword"],
        ["targetsessionattributes", "Target Session Attributes", "TargetSessionAttributes"],
        ["tcpkeepalive", "TCP Keepalive", "TcpKeepAlive"],
        ["tcpkeepaliveinterval", "TCP Keepalive Interval", "TcpKeepAliveInterval"],
        ["tcpkeepalivetime", "TCP Keepalive Time", "TcpKeepAliveTime"],
        ["timeout", "Timeout"],
        ["timezone", "Timezone"],
        ["trustservercertificate", "Trust Server Certificate", "TrustServerCertificate"],
        ["writebuffersize", "Write Buffer Size", "WriteBufferSize"],
        ["writecoalescingbufferthresholdbytes", "Write Coalescing Buffer Threshold Bytes", "WriteCoalescingBufferThresholdBytes"]
    ];

    private static readonly Dictionary<string, string> Keywords = BuildKeywords();

    public static NpgsqlConnectionStringBuilder Validate(string? connectionString, string configurationName)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException($"{configurationName} is required.");

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in ParseFields(connectionString, configurationName))
        {
            if (!Keywords.TryGetValue(field.Key.Trim(), out var canonical) || !seen.Add(canonical))
                throw new InvalidOperationException(
                    $"{configurationName} contains an unsupported or duplicate Postgres keyword.");
        }

        try
        {
            return new NpgsqlConnectionStringBuilder(connectionString);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or OverflowException)
        {
            throw new InvalidOperationException($"{configurationName} is not a valid Npgsql connection string.");
        }
    }

    private static List<(string Key, string Value)> ParseFields(string connectionString, string configurationName)
    {
        var fields = new List<(string Key, string Value)>();
        var key = new StringBuilder();
        var value = new StringBuilder();
        var hasField = false;
        var hasEqual = false;
        var valueStarted = false;
        var quoted = false;
        var closedQuote = false;
        var quote = '\0';

        void Reset()
        {
            key.Clear();
            value.Clear();
            hasField = false;
            hasEqual = false;
            valueStarted = false;
            quoted = false;
            closedQuote = false;
            quote = '\0';
        }

        void Emit()
        {
            if (!hasField)
            {
                Reset();
                return;
            }
            if (!hasEqual)
                throw new InvalidOperationException($"{configurationName} must use strict key=value DSN syntax.");
            fields.Add((key.ToString(), quoted ? value.ToString() : value.ToString().Trim()));
            Reset();
        }

        for (var index = 0; index < connectionString.Length; index++)
        {
            var character = connectionString[index];
            if (char.IsControl(character))
                throw new InvalidOperationException($"{configurationName} must not contain control characters.");

            if (quote != '\0')
            {
                if (character != quote)
                {
                    value.Append(character);
                }
                else if (index + 1 < connectionString.Length && connectionString[index + 1] == quote)
                {
                    value.Append(quote);
                    index++;
                }
                else
                {
                    quote = '\0';
                    closedQuote = true;
                }
                continue;
            }

            if (character == ';')
            {
                Emit();
                continue;
            }

            if (!hasEqual)
            {
                if (character == '=')
                {
                    hasEqual = true;
                    hasField = true;
                }
                else
                {
                    key.Append(character);
                    if (!char.IsWhiteSpace(character)) hasField = true;
                }
                continue;
            }

            if (closedQuote)
            {
                if (!char.IsWhiteSpace(character))
                    throw new InvalidOperationException($"{configurationName} contains invalid quoted DSN syntax.");
                continue;
            }

            if (!valueStarted && (character == '\'' || character == '"'))
            {
                quote = character;
                quoted = true;
                valueStarted = true;
                value.Clear();
                continue;
            }

            if (character == '\'' || character == '"')
                throw new InvalidOperationException($"{configurationName} contains invalid quoted DSN syntax.");

            value.Append(character);
            if (!char.IsWhiteSpace(character)) valueStarted = true;
        }

        if (quote != '\0')
            throw new InvalidOperationException($"{configurationName} contains an unterminated DSN quote.");
        Emit();
        return fields;
    }

    private static Dictionary<string, string> BuildKeywords()
    {
        var keywords = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in KeywordGroups)
        foreach (var alias in group)
            keywords[alias] = group[0];
        return keywords;
    }
}
