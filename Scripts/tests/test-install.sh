#!/usr/bin/env bash
# Runs install.sh against stand-ins for curl, systemctl and Reef. Usage: bash Scripts/tests/test-install.sh
set -euo pipefail

HERE=$(cd "$(dirname "$0")" && pwd)
ROOT=$(mktemp -d)
trap 'rm -rf "$ROOT"' EXIT
mkdir -p "$ROOT/fake"

cat > "$ROOT/fake/id" <<'EOF'
#!/bin/sh
echo 0
EOF
cat > "$ROOT/fake/uname" <<'EOF'
#!/bin/sh
[ "$1" = "-m" ] && echo x86_64 || echo Linux
EOF
cat > "$ROOT/fake/curl" <<'EOF'
#!/bin/bash
OUT=""; for ((I=1; I<=$#; I++)); do [ "${!I}" = "-o" ] && { N=$((I+1)); OUT="${!N}"; }; done
case "$*" in
  */health*) [ "$(cat "$T/state")" = running ] ;;
  *api.github.com*) echo '"tag_name": "v2",' ;;
  *) [ ! -e "$T/offline" ] && cp "$T/release/$(basename "${!#}")" "$OUT" ;;
esac
EOF
cat > "$ROOT/fake/systemctl" <<'EOF'
#!/bin/bash
echo "$*" >> "$T/calls"
case "$*" in
  *WorkingDirectory*) [ ! -e "$T/service" ] || echo "$T/dir" ;;
  show*) case "$(cat "$T/state")" in
    running) echo "ActiveState=active SubState=running NRestarts=0" ;;
    crashed) echo "ActiveState=activating SubState=auto-restart NRestarts=1" ;; esac ;;
  reset-failed*) rm -f "$T/limit" ;;
  start*) if [ -e "$T/limit" ]; then exit 1; elif grep -q CRASHES "$T/dir/Reef"; then echo migrated > "$T/dir/Reef.db"; echo crashed > "$T/state"; touch "$T/limit"; else echo running > "$T/state"; fi ;;
  stop*) echo stopped > "$T/state" ;;
esac
EOF
chmod +x "$ROOT/fake/"*

program() {
  printf '#!/bin/sh\n# %s\n' "$1"
  if [ "$1" = NOICU ]; then echo 'echo "Could not find a valid ICU package" >&2; exit 134'; fi
}

# release NAME makes version v2, with an older service in place unless the folder is new
release() {
  T="$ROOT/$1"; export T
  mkdir -p "$T/bin" "$T/release" "$T/payload/wwwroot"
  program "$1" > "$T/payload/Reef"; chmod +x "$T/payload/Reef"
  echo v2 > "$T/payload/.version.txt"; echo new > "$T/payload/appsettings.json"; echo new > "$T/payload/wwwroot/new.js"
  tar -czf "$T/release/Reef-v2-linux-x64.tar.gz" -C "$T/payload" .
  ( cd "$T/release" && sha256sum Reef-v2-linux-x64.tar.gz > SHA256SUMS )
  echo stopped > "$T/state"; : > "$T/calls"
}
installed() {
  mkdir -p "$T/dir/wwwroot"; touch "$T/service"
  program OLD > "$T/dir/Reef"; chmod +x "$T/dir/Reef"
  echo "${1:-v1}" > "$T/dir/.version.txt"; echo mine > "$T/dir/appsettings.json"; echo old > "$T/dir/wwwroot/old.js"
  echo original > "$T/dir/Reef.db"; echo ENCRYPTION_KEY=mine > "$T/dir/.env"; echo running > "$T/state"
}
install() {
  RC=0
  PATH="$ROOT/fake:$PATH" REEF_DIR="$T/dir" REEF_BIN="$T/bin" REEF_WAIT=3 bash "$HERE/../install.sh" > "$T/out" 2>&1 < /dev/null || RC=$?
}
check() {
  if ! eval "$2"; then echo "FAIL $1: $2"; cat "$T/out"; exit 1; fi
}

release FRESH; install
check "a new install makes a private key" '[ $RC = 0 ] && grep -qE "^ENCRYPTION_KEY=.{64}$" "$T/dir/.env" && [ "$(stat -c %a "$T/dir/.env")" = 600 ] && [ -x "$T/bin/reef" ]'

release GOOD; installed; install
check "an update starts the new version" '[ $RC = 0 ] && grep -q GOOD "$T/dir/Reef" && [ "$(cat "$T/state")" = running ]'
check "an update keeps data and settings" 'grep -q original "$T/dir/Reef.db" && grep -q mine "$T/dir/.env" && grep -q mine "$T/dir/appsettings.json"'
check "an update makes a backup and removes old files" '[ -n "$(ls "$T/dir/backups")" ] && [ ! -e "$T/dir/wwwroot/old.js" ] && [ ! -e "$T/dir/.previous" ] && [ ! -e "$T/dir/.new" ]'

release CRASHES; installed; install
check "a crash puts back the program and database" '[ $RC = 1 ] && grep -q OLD "$T/dir/Reef" && grep -q original "$T/dir/Reef.db" && [ -e "$T/dir/wwwroot/old.js" ] && [ ! -e "$T/dir/wwwroot/new.js" ]'
check "a crash leaves the old version running" '[ "$(cat "$T/state")" = running ]'

release ELSEWHERE; installed; echo "DATABASE_PATH=\"$T/data.db\"" >> "$T/dir/.env"; mv "$T/dir/Reef.db" "$T/data.db"; install
check "the backup has a database outside the folder" '[ $RC = 0 ] && tar -tPzf "$T"/dir/backups/*.tar.gz | grep -Fx "$T/data.db" >/dev/null'

release SAME; installed v2; install
check "the same version changes nothing" '[ $RC = 0 ] && grep -q "already installed" "$T/out" && ! grep -q "^stop" "$T/calls"'

release OFFLINE; installed; touch "$T/offline"; install
check "a failed download never stops the service" '[ $RC = 1 ] && grep -q OLD "$T/dir/Reef" && ! grep -q "^stop" "$T/calls"'
release TAMPERED; installed; echo x >> "$T/release/Reef-v2-linux-x64.tar.gz"; install
check "a wrong checksum never stops the service" '[ $RC = 1 ] && grep -q "checksum" "$T/out" && ! grep -q "^stop" "$T/calls"'
release NOICU; installed; install
check "missing ICU names the package" '[ $RC = 1 ] && grep -q "apt install libicu-dev" "$T/out" && ! grep -q "^stop" "$T/calls"'

release FOREIGN; mkdir "$T/dir"; echo keep > "$T/dir/other.txt"; install
check "a folder with other files is refused" '[ $RC = 1 ] && [ "$(ls -A "$T/dir")" = other.txt ]'

echo "install.sh: all checks passed"
