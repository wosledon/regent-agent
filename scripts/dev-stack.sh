#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

services=(controlplane gateway runner operations tenant-dashboard ops-console)
backend_projects=(
  controlplane:RegentAgent.ControlPlane
  gateway:RegentAgent.Gateway
  runner:RegentAgent.Runner
  operations:RegentAgent.Operations
)
compose_files=(-f compose.yaml)
if [[ -f compose.override.yaml ]]; then compose_files+=(-f compose.override.yaml); fi
compose_files+=(-f compose.dev.yaml)

build() {
  for entry in "${backend_projects[@]}"; do
    local name=${entry%%:*} project=${entry#*:}
    echo "==> publish $project -> artifacts/$name"
    dotnet publish "src/$project/$project.csproj" -c Release -o "artifacts/$name" --nologo
    # Named volumes mount below the read-only /app bind mount.
    mkdir -p "artifacts/$name/data"
  done
  echo "==> build tenant dashboard"
  corepack pnpm --filter @regent/tenant-dashboard build
  echo "==> build ops console"
  corepack pnpm --filter @regent/ops-console build
}

up() {
  # Recreates only when the merged compose config changed; otherwise it is a no-op.
  docker compose "${compose_files[@]}" up -d --no-deps "${services[@]}"
}

restart() {
  # Reuses the existing containers and picks up the bind-mounted artifacts.
  docker compose "${compose_files[@]}" restart "${services[@]}"
}

case "${1:-all}" in
  build) build ;;
  up|all) build; up; restart ;;
  restart) restart ;;
  logs) docker compose "${compose_files[@]}" logs -f --tail=100 "${services[@]}" ;;
  *)
    echo "usage: $0 [all|build|up|restart|logs]" >&2
    exit 2
    ;;
esac