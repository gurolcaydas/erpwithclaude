#!/bin/sh
# Runs the ERP on this computer:  sh start.sh | sh start.sh stop | sh start.sh reset | sh start.sh empty
set -eu
cd "$(dirname "$0")"

say() { printf '%s\n' "$*"; }
fail() { printf '\n%s\n' "$*" >&2; exit 1; }

case "${1:-start}" in
  start|stop|reset|empty) ;;
  *) fail "Use: sh start.sh, sh start.sh stop, sh start.sh reset or sh start.sh empty" ;;
esac

# Docker Desktop keeps its commands inside the app. A Terminal opened before the installation does not know them yet.
if ! command -v docker >/dev/null 2>&1; then
  for app in "${DOCKER_APP:-/Applications/Docker.app}" "$HOME/Applications/Docker.app"; do
    if [ -x "$app/Contents/Resources/bin/docker" ]; then PATH="$PATH:$app/Contents/Resources/bin"; break; fi
  done
fi
command -v docker >/dev/null 2>&1 || fail "Docker is not installed. The ERP needs it to run.
Install it from https://docs.docker.com/get-started/get-docker/ , open it once, then run this command again."

if ! docker info >/dev/null 2>&1; then
  if [ "$(uname)" = Darwin ] && open -a Docker 2>/dev/null; then
    say "Opening Docker. If it shows its terms, accept them. Waiting up to 3 minutes..."
    tries=0
    until docker info >/dev/null 2>&1; do
      tries=$((tries + 1))
      [ "$tries" -lt 60 ] || fail "Docker did not start. Open Docker from Applications, wait until it says it is running, then run this command again."
      sleep 3
    done
  else
    fail "Docker is installed but not running, or you may not use it. Start Docker, then run this command again.
Docker says: $(docker info 2>&1 | tail -n 1)"
  fi
fi
docker compose version >/dev/null 2>&1 || fail "This Docker has no 'docker compose'. Update Docker, then run this command again."

[ -f .env ] || cp .env.example .env

delete_all() {
  printf 'This deletes everything entered in the ERP on this computer. Type yes to go on: '
  read -r answer || answer=
  [ "$answer" = yes ] || fail "Nothing was deleted."
  docker compose down -v
  { grep -v '^START_WITH=' .env || true; echo "START_WITH=$1"; } > .env.new
  mv .env.new .env
}

case "${1:-start}" in
  stop)
    docker compose stop
    say "Stopped. Your data is kept. Start again with: sh start.sh"
    exit ;;
  reset)
    delete_all sample
    say "Deleted. The next start loads fresh sample data."
    exit ;;
  empty)
    delete_all empty
    say "Deleted. Starting without sample data." ;;
esac

setting() { sed -n "s/^$1=//p" .env | tail -n 1 | tr -d '\r'; }
port="${ERP_PORT:-$(setting ERP_PORT)}"
url="http://localhost:${port:-8080}"

say "Starting. The first time downloads and builds everything and can take several minutes."
docker compose up --build --detach || fail "The ERP did not start. The lines above say why; docs/install.md explains the common reasons."

tries=0
until curl -fs -o /dev/null "$url"; do
  tries=$((tries + 1))
  if [ "$tries" -ge 60 ]; then
    docker compose logs --tail 30 erp >&2
    fail "The ERP does not answer at $url. The lines above say why; docs/install.md explains the common reasons."
  fi
  sleep 2
done

say ""
say "The ERP is running at $url"
say "User:      admin@demo.local"
say "Password:  the DEMO_PASSWORD line in the file .env (unless you change it: erp-test-2026)"
say "Stop it:   sh start.sh stop"
if [ "$(uname)" = Darwin ]; then open "$url" || true; fi
