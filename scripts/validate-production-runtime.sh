#!/bin/sh
set -eu

fail() {
    printf 'Production configuration rejected: %s\n' "$1" >&2
    exit 1
}

known_development_credentials() {
    printf '%s\n' \
        'POSTGRES_USER=regent' \
        'POSTGRES_USER=postgres' \
        'POSTGRES_PASSWORD=regent_dev_only' \
        'POSTGRES_PASSWORD=regent_test_only' \
        'POSTGRES_PASSWORD=postgres' \
        'POSTGRES_PASSWORD=password' \
        'POSTGRES_PASSWORD=changeit' \
        'POSTGRES_PASSWORD=changeme' \
        'RUSTFS_ACCESS_KEY=regent' \
        'RUSTFS_ACCESS_KEY=rustfs' \
        'RUSTFS_ACCESS_KEY=rustfsadmin' \
        'RUSTFS_ACCESS_KEY=minioadmin' \
        'RUSTFS_SECRET_KEY=regent_dev_only' \
        'RUSTFS_SECRET_KEY=rustfs_dev_only' \
        'RUSTFS_SECRET_KEY=rustfsadmin' \
        'RUSTFS_SECRET_KEY=minioadmin' \
        'RUSTFS_SECRET_KEY=password' \
        'RUSTFS_SECRET_KEY=changeit' \
        'RUSTFS_SECRET_KEY=changeme'
}

if [ "${1:-}" = "--list-known-development-credentials" ]; then
    known_development_credentials
    exit 0
fi

require_non_empty() {
    name=$1
    value=$(printenv "$name" 2>/dev/null || true)
    case "$value" in
        *[![:space:]]*) ;;
        *) fail "$name must be non-empty" ;;
    esac
    case "$value" in
        [[:space:]]*|*[[:space:]]) fail "$name must not have leading or trailing whitespace" ;;
    esac
}

for name in \
    POSTGRES_USER POSTGRES_PASSWORD CONTROLPLANE_POSTGRES_DSN \
    RUSTFS_ACCESS_KEY RUSTFS_SECRET_KEY Runner__Token Metering__Token \
    Gateway__AdminToken Gateway__KeyVault__ConnectionString Gateway__MasterKey \
    Telemetry__IngestToken CONTROLPLANE_FRONTEND_ORIGIN OPERATIONS_PUBLIC_ORIGIN
do
    require_non_empty "$name"
done

is_known_development_credential() {
    candidate=$1
    for credential in $(known_development_credentials); do
        if [ "$candidate" = "${credential#*=}" ]; then
            return 0
        fi
    done
    return 1
}

for credential in $(known_development_credentials); do
    name=${credential%%=*}
    value=$(printenv "$name" 2>/dev/null || true)
    if is_known_development_credential "$value"; then
        fail "$name must not use a known development credential"
    fi
done

parse_dsn() {
    name=$1
    dsn=$2
    case "$dsn" in
        *://*)
            dsn_before_uri=${dsn%%://*}
            case "$dsn_before_uri" in
                *=*) ;;
                *) fail "$name must use key=value DSN syntax, not a URI" ;;
            esac
            ;;
    esac

    if ! parsed_dsn=$(printf '%s' "$dsn" | awk '
        function trim(text) {
            sub(/^[[:space:]]+/, "", text)
            sub(/[[:space:]]+$/, "", text)
            return text
        }
        BEGIN {
            split("username password host database applicationname arraynullabilitymode autoprepareminusages cancellationtimeout channelbinding checkcertificaterevocation clientencoding commandtimeout connectionidlelifetime connectionlifetime connectionpruninginterval encoding enlist gssencryptionmode hostrecheckseconds includeerrordetail includefailedbatchedcommand includerealm internalcommandtimeout keepalive kerberosservicename loadbalancehosts loadtablecomposites logparameters maxautoprepare maxpoolsize minpoolsize multiplexing noresetonclose options passfile persistsecurityinfo pooling port readbuffersize replicationmode requireauth rootcertificate searchpath servercompatibilitymode socketreceivebuffersize socketsendbuffersize sslcertificate sslkey sslmode sslnegotiation sslpassword targetsessionattributes tcpkeepalive tcpkeepaliveinterval tcpkeepalivetime timeout timezone trustservercertificate writebuffersize writecoalescingbufferthresholdbytes", keys, " ")
            for (i in keys) known[keys[i]] = 1
            split("user name|user id|application name|array nullability mode|auto prepare min usages|cancellation timeout|channel binding|check certificate revocation|client encoding|command timeout|connection idle lifetime|connection lifetime|load balance timeout|connection pruning interval|gss encryption mode|host recheck seconds|include error detail|include failed batched command|include realm|internal command timeout|kerberos service name|load balance hosts|load table composites|log parameters|max auto prepare|maximum pool size|minimum pool size|no reset on close|persist security info|read buffer size|replication mode|require auth|root certificate|search path|server compatibility mode|socket receive buffer size|socket send buffer size|ssl certificate|ssl key|ssl mode|ssl negotiation|ssl password|target session attributes|tcp keepalive|tcp keepalive interval|tcp keepalive time|trust server certificate|write buffer size|write coalescing buffer threshold bytes", names, "|")
            for (i in names) {
                display_aliases[names[i]] = names[i]
                gsub(/ /, "", display_aliases[names[i]])
            }
            split("checkcertificaterevocation enlist includeerrordetail includefailedbatchedcommand includerealm loadbalancehosts loadtablecomposites logparameters multiplexing noresetonclose persistsecurityinfo pooling tcpkeepalive trustservercertificate", keys, " ")
            for (i in keys) boolean_key[keys[i]] = 1
            split("autoprepareminusages cancellationtimeout commandtimeout connectionidlelifetime keepalive connectionlifetime connectionpruninginterval hostrecheckseconds internalcommandtimeout maxautoprepare maxpoolsize minpoolsize readbuffersize socketreceivebuffersize socketsendbuffersize tcpkeepaliveinterval tcpkeepalivetime timeout writebuffersize writecoalescingbufferthresholdbytes", keys, " ")
            for (i in keys) integer_key[keys[i]] = 1
        }
        function canonical_key(text,    canonical) {
            canonical = tolower(trim(text))
            if (canonical in display_aliases) canonical = display_aliases[canonical]
            if (canonical == "userid" || canonical == "uid") canonical = "username"
            else if (canonical == "psw" || canonical == "pwd") canonical = "password"
            else if (canonical == "server") canonical = "host"
            else if (canonical == "db") canonical = "database"
            else if (canonical == "loadbalancetimeout") canonical = "connectionlifetime"
            else if (canonical == "krbsrvname") canonical = "kerberosservicename"
            else if (canonical == "maximumpoolsize") canonical = "maxpoolsize"
            else if (canonical == "minimumpoolsize") canonical = "minpoolsize"
            if (!(canonical in known)) exit 1
            return canonical
        }
        function valid_value(key, value,    lower) {
            lower = tolower(value)
            if (key in boolean_key) return lower == "true" || lower == "false"
            if (key == "port") return value ~ /^[0-9]+$/ && value + 0 >= 1 && value + 0 <= 65535
            if (key == "internalcommandtimeout") return value ~ /^[0-9]+$/ && value + 0 >= 3 && value + 0 <= 2147483647
            if (key in integer_key) return value ~ /^[0-9]+$/ && value + 0 >= 1 && value + 0 <= 2147483647
            if (key == "clientencoding" || key == "encoding") return lower == "utf8" || lower == "utf-8"
            if (key == "requireauth") return lower == "scramsha256"
            if (key == "arraynullabilitymode") return lower ~ /^(perinstance|perattribute)$/
            if (key == "channelbinding" || key == "gssencryptionmode") return lower ~ /^(prefer|require|disable)$/
            if (key == "replicationmode") return lower ~ /^(off|physical|logical)$/
            if (key == "servercompatibilitymode") return lower ~ /^(none|notypeloading|redshift)$/
            if (key == "sslmode") return lower ~ /^(disable|allow|prefer|require|verifyca|verifyfull)$/
            if (key == "sslnegotiation") return lower ~ /^(postgres|direct)$/
            if (key == "targetsessionattributes") return lower ~ /^(any|readwrite|readonly|primary|standby|preferprimary)$/
            return 1
        }
        function emit_field(    canonical) {
            if (!has_field) return
            if (!has_equal) exit 1
            canonical = canonical_key(key)
            if (canonical == "" || canonical ~ /["\047[:cntrl:]]/) exit 1
            if (canonical in seen) exit 1
            if (!quoted) value = trim(value)
            if (!valid_value(canonical, value)) exit 1
            seen[canonical] = 1
            print canonical "=" value
        }
        {
            if (NR > 1) exit 1
            for (i = 1; i <= length($0); i++) {
                character = substr($0, i, 1)
                if (character ~ /[[:cntrl:]]/) exit 1
                if (quote != "") {
                    if (character == quote) {
                        if (substr($0, i + 1, 1) == quote) {
                            value = value quote
                            i++
                        } else {
                            quote = ""
                            closed_quote = 1
                        }
                    } else {
                        value = value character
                    }
                    continue
                }
                if (character == ";") {
                    emit_field()
                    key = ""; value = ""; has_field = 0; has_equal = 0
                    value_started = 0; quoted = 0; closed_quote = 0
                    continue
                }
                if (!has_equal) {
                    if (character == "=") {
                        has_equal = 1
                        has_field = 1
                    } else {
                        key = key character
                        if (character !~ /[[:space:]]/) has_field = 1
                    }
                    continue
                }
                has_field = 1
                if (closed_quote) {
                    if (character !~ /[[:space:]]/) exit 1
                    continue
                }
                if (!value_started && (character == "\"" || character == "\047")) {
                    quote = character
                    quoted = 1
                    value_started = 1
                    value = ""
                    continue
                }
                if (character == "\"" || character == "\047") exit 1
                value = value character
                if (character !~ /[[:space:]]/) value_started = 1
            }
            if (quote != "") exit 1
            emit_field()
        }
    '); then
        fail "$name must be a strict key=value DSN without duplicate fields"
    fi

    parsed_username=
    parsed_password=
    parsed_host=
    parsed_sslmode=
    while IFS='=' read -r key value; do
        case "$key" in
            username) parsed_username=$value ;;
            password) parsed_password=$value ;;
            host) parsed_host=$value ;;
            sslmode) parsed_sslmode=$value ;;
        esac
    done <<EOF
$parsed_dsn
EOF

    if is_known_development_credential "$parsed_username" || is_known_development_credential "$parsed_password"; then
        fail "$name must not contain known development credentials"
    fi
}

parse_dsn CONTROLPLANE_POSTGRES_DSN "$CONTROLPLANE_POSTGRES_DSN"
controlplane_username=$parsed_username
controlplane_canonical_dsn=$(printf '%s\n' "$parsed_dsn" | LC_ALL=C sort)
parse_dsn Gateway__KeyVault__ConnectionString "$Gateway__KeyVault__ConnectionString"
gateway_username=$parsed_username
gateway_canonical_dsn=$(printf '%s\n' "$parsed_dsn" | LC_ALL=C sort)

if [ "$controlplane_username" = "$POSTGRES_USER" ]; then
    fail "CONTROLPLANE_POSTGRES_DSN must not use the POSTGRES_USER bootstrap identity"
fi
if [ "$gateway_username" = "$POSTGRES_USER" ]; then
    fail "Gateway__KeyVault__ConnectionString must not use the POSTGRES_USER bootstrap identity"
fi
if [ "$controlplane_username" = "$gateway_username" ]; then
    fail "ControlPlane and Gateway runtime DSNs must use distinct usernames"
fi
if [ "$controlplane_canonical_dsn" = "$gateway_canonical_dsn" ]; then
    fail "ControlPlane and Gateway runtime DSNs must be distinct"
fi

keyvault_provider=${Gateway__KeyVault__Provider:-local}
case "$keyvault_provider" in
    postgres|Postgres|POSTGRES)
        keyvault_require_tls=${Gateway__KeyVault__RequireTls:-true}
        case "$keyvault_require_tls" in
            true|TRUE|True) ;;
            *) fail "Gateway__KeyVault__RequireTls must be true when Gateway__KeyVault__Provider is postgres" ;;
        esac
        keyvault_ssl_mode=$(printf '%s' "$parsed_sslmode" | tr '[:upper:]' '[:lower:]')
        [ "$keyvault_ssl_mode" = verifyfull ] || fail "Gateway__KeyVault__ConnectionString must use SslMode=VerifyFull"
        [ -n "$parsed_host" ] || fail "Gateway__KeyVault__ConnectionString must include Host"
        ;;
    *) fail "Gateway__KeyVault__Provider must be postgres in production" ;;
esac

validate_master_key() {
    key_file=$(mktemp)
    trap 'rm -f "$key_file"' EXIT HUP INT TERM
    key_value=$Gateway__MasterKey
    case "$key_value" in *[!A-Za-z0-9+/=]*) fail "Gateway__MasterKey must be canonical base64" ;; esac
    [ "${#key_value}" -eq 44 ] || fail "Gateway__MasterKey must be canonical base64 for 32 bytes"
    case "$key_value" in *=*) ;; *) fail "Gateway__MasterKey must be canonical base64" ;; esac
    [ "${key_value#*=}" = "" ] || fail "Gateway__MasterKey must be canonical base64"
    key_prefix=${key_value%=}
    case "$key_prefix" in *[!A-Za-z0-9+/]*) fail "Gateway__MasterKey must be canonical base64" ;; esac
    if ! printf '%s' "$key_value" | base64 -d > "$key_file" 2>/dev/null; then
        fail "Gateway__MasterKey must be valid base64"
    fi
    canonical_key=$(base64 "$key_file" | tr -d '\n')
    [ "$canonical_key" = "$key_value" ] || fail "Gateway__MasterKey must be canonical base64"
    [ "$(wc -c < "$key_file" | tr -d '[:space:]')" -eq 32 ] || fail "Gateway__MasterKey must decode to 32 bytes"
    if od -An -v -tu1 "$key_file" | awk '
        BEGIN {
            for (value = 0; value < 256; value++) {
                bits = value
                ones = 0
                while (bits > 0) {
                    ones += bits % 2
                    bits = int(bits / 2)
                }
                popcount[value] = ones
            }
        }
        { for (i = 1; i <= NF; i++) {
            byte = $i
            count++
            set_bits += popcount[byte]
            frequency[byte]++
            if (frequency[byte] > max_frequency) max_frequency = frequency[byte]
        } }
        END {
            for (byte in frequency) distinct++
            exit (count == 32 && set_bits >= 64 && set_bits <= 192 && max_frequency <= 16 && distinct >= 8)
        }
    '; then
        fail "Gateway__MasterKey must have sufficient byte and bit entropy"
    fi
    rm -f "$key_file"
    trap - EXIT HUP INT TERM
}

validate_master_key

parse_https_origin() {
    name=$1
    value=$2
    case "$value" in https://*) ;; *) fail "$name must be an exact HTTPS origin" ;; esac
    authority=${value#https://}
    case "$authority" in
        ''|*/*|*\?*|*\#*|*@*|*[[:space:]]*) fail "$name must be an exact HTTPS origin" ;;
    esac
    case "$authority" in
        \[*\]:*)
            origin_host=${authority%%]*}
            origin_host="$origin_host]"
            origin_port=${authority#*]:}
            ;;
        \[*\]) origin_host=$authority; origin_port= ;;
        *:*)
            origin_host=${authority%:*}
            origin_port=${authority##*:}
            case "$origin_host" in *:*) fail "$name must be an exact HTTPS origin" ;; esac
            ;;
        *) origin_host=$authority; origin_port= ;;
    esac
    [ -n "$origin_host" ] || fail "$name must be an exact HTTPS origin"
    if [ -n "$origin_port" ]; then
        case "$origin_port" in *[!0-9]*) fail "$name must be an exact HTTPS origin" ;; esac
        [ "${#origin_port}" -le 5 ] || fail "$name must be an exact HTTPS origin"
        [ "$origin_port" -ge 1 ] && [ "$origin_port" -le 65535 ] || fail "$name must be an exact HTTPS origin"
    fi
}

validate_https_origin() {
    parse_https_origin "$1" "$2"
    host=$(printf '%s' "$origin_host" | tr '[:upper:]' '[:lower:]')
    case "$host" in
        localhost|127.*|\[::1\]) fail "$1 must not use a loopback host" ;;
    esac
}

canonical_https_origin() {
    parse_https_origin "origin" "$1"
    host=$(printf '%s' "$origin_host" | tr '[:upper:]' '[:lower:]')
    port=$origin_port
    while [ -n "$port" ] && [ "${port#0}" != "$port" ]; do port=${port#0}; done
    [ "$port" != 443 ] || port=
    printf '%s' "$host"
    [ -z "$port" ] || printf ':%s' "$port"
}

validate_https_origin CONTROLPLANE_FRONTEND_ORIGIN "$CONTROLPLANE_FRONTEND_ORIGIN"
validate_https_origin OPERATIONS_PUBLIC_ORIGIN "$OPERATIONS_PUBLIC_ORIGIN"
controlplane_origin=$(canonical_https_origin "$CONTROLPLANE_FRONTEND_ORIGIN")
operations_origin=$(canonical_https_origin "$OPERATIONS_PUBLIC_ORIGIN")
if [ "$controlplane_origin" = "$operations_origin" ]; then
    fail "CONTROLPLANE_FRONTEND_ORIGIN and OPERATIONS_PUBLIC_ORIGIN must be distinct"
fi

printf '%s\n' 'PASS: production runtime security configuration'
