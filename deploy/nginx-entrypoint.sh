#!/bin/sh
set -eu

token=${REGENT_TELEMETRY_INGEST_TOKEN:-}
if [ "${#token}" -gt 256 ]; then
    echo "REGENT_TELEMETRY_INGEST_TOKEN must be at most 256 characters." >&2
    exit 1
fi
if [ -n "$token" ]; then
    case "$token" in
        *[!A-Za-z0-9._~+/=-]*)
            echo "REGENT_TELEMETRY_INGEST_TOKEN contains unsupported characters." >&2
            exit 1
            ;;
    esac
fi
export REGENT_TELEMETRY_INGEST_TOKEN="$token"

exec /docker-entrypoint.sh "$@"
