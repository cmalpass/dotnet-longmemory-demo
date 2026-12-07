#!/bin/sh
set -eu

script_dir="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
cd "$script_dir/.."

# Run in a dedicated Compose project so this probe does not touch other data.
COMPOSE_PROJECT_NAME="longmemory-restart-$(date +%s)-$$"
export COMPOSE_PROJECT_NAME
world="restart-$(date +%s)-$$"
cleanup() {
    docker compose down --volumes --rmi local >/dev/null 2>&1 || true
}
trap cleanup EXIT
trap 'exit 1' HUP INT TERM

docker compose up -d --build --wait memory
docker compose exec -T memory node --input-type=module - write "$world" < tests/restart-probe.mjs
docker compose up -d --force-recreate --wait memory
docker compose exec -T memory node --input-type=module - read "$world" < tests/restart-probe.mjs
