#!/usr/bin/env bash
# Safe deploy for the single home server.
#
#   1. pull the branch (fast-forward only, so local edits on the server are never merged over)
#   2. build an image tagged with the commit
#   3. start it, then wait for Docker's health check (database, disk, backups) to pass
#   4. if it doesn't pass in time, start the previous image again and exit non-zero
#
# The app takes a verified SQLite backup before it applies any database migration, so a failed
# release can also be undone at the data level: see "Restore" in README.md.
# There is one SQLite writer, so expect a few seconds of downtime while the container swaps.
set -euo pipefail

cd "$(dirname "$0")/.."
SERVICE=finance
CONTAINER=finance-os
WAIT_SECONDS=${WAIT_SECONDS:-120}

if [[ -n "$(git status --porcelain --untracked-files=no)" ]]; then
  echo "Refusing to deploy: this clone has uncommitted changes. Commit or stash them first." >&2
  git status --short --untracked-files=no >&2
  exit 1
fi

git pull --ff-only
SHA=$(git rev-parse --short HEAD)
NEW="finance-os:${SHA}"
PREV=$(docker inspect --format '{{.Config.Image}}' "$CONTAINER" 2>/dev/null || true)

echo "Building ${NEW}"
docker build --pull -t "$NEW" .

# Compose v2 ships as `docker compose`; older hosts only have the standalone `docker-compose`.
if docker compose version >/dev/null 2>&1; then COMPOSE=(docker compose)
elif command -v docker-compose >/dev/null 2>&1; then COMPOSE=(docker-compose);
else echo "Neither 'docker compose' nor 'docker-compose' is installed." >&2; exit 1; fi

start() { FINANCE_IMAGE="$1" "${COMPOSE[@]}" up -d --no-build "$SERVICE"; }

healthy() {
  local deadline=$((SECONDS + WAIT_SECONDS)) status
  while (( SECONDS < deadline )); do
    status=$(docker inspect --format '{{if .State.Health}}{{.State.Health.Status}}{{else}}none{{end}}' "$CONTAINER" 2>/dev/null || echo missing)
    case "$status" in
      healthy) return 0 ;;
      unhealthy|missing) return 1 ;;
    esac
    sleep 3
  done
  return 1
}

echo "Starting ${NEW} (previous: ${PREV:-none})"
start "$NEW"

if healthy; then
  docker tag "$NEW" finance-os:latest
  echo "Deployed ${NEW}"
  # Keep the three newest builds for rollback; remove older ones.
  docker images finance-os --format '{{.Tag}} {{.CreatedAt}}' \
    | grep -Ev '^(latest|<none>) ' | sort -k2 -r | awk 'NR>3 {print $1}' \
    | xargs -r -I{} docker rmi "finance-os:{}" >/dev/null 2>&1 || true
  exit 0
fi

echo "New release did not become healthy. Last health output:" >&2
docker inspect --format '{{range .State.Health.Log}}{{.Output}}{{end}}' "$CONTAINER" 2>/dev/null | tail -n 20 >&2 || true
docker logs --tail 50 "$CONTAINER" >&2 || true

if [[ -n "$PREV" && "$PREV" != "$NEW" ]]; then
  echo "Rolling back to ${PREV}" >&2
  start "$PREV"
  healthy && echo "Rolled back to ${PREV}" >&2 || echo "Rollback is not healthy either. Check the logs." >&2
fi
exit 1
