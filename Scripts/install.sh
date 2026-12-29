#!/usr/bin/env bash
set -euo pipefail

# One function, so a download that is cut short runs nothing
main() {

REPO="${REEF_REPO:-melosso/reef}"
if [ "$(id -u)" = "0" ]; then
  DIR="${REEF_DIR:-/opt/reef}"
  BIN="${REEF_BIN:-/usr/local/bin}"
else
  DIR="${REEF_DIR:-$HOME/.reef}"
  BIN="${REEF_BIN:-$HOME/.local/bin}"
fi
API="https://api.github.com/repos/$REPO/releases"
INSTALLER="https://raw.githubusercontent.com/$REPO/main/Scripts/install.sh"

fail() { echo "$*" >&2; exit 1; }

[ "$(uname -s)" = "Linux" ] || fail "This installer is for Linux. See https://melosso.github.io/reef/guide/install/"
case "$(uname -m)" in
  x86_64|amd64) ARCH=x64 ;;
  aarch64|arm64) ARCH=arm64 ;;
  *) fail "There is no Reef build for $(uname -m). Releases have linux-x64 and linux-arm64." ;;
esac
for CMD in curl tar sha256sum base64; do
  command -v "$CMD" >/dev/null 2>&1 || fail "This installer needs $CMD. Install it and try again."
done
case "$DIR$BIN" in *[\"\$\`\\]*) fail "REEF_DIR and REEF_BIN cannot contain quotes, dollar signs or backslashes." ;; esac
case "$DIR" in /?*) ;; *) fail "REEF_DIR must be a full path." ;; esac
case "$BIN" in /?*) ;; *) fail "REEF_BIN must be a full path." ;; esac

writable() {
  local P="$1"
  while [ ! -e "$P" ]; do P=$(dirname "$P"); done
  [ -w "$P" ]
}
for P in "$DIR" "$BIN"; do
  writable "$P" || fail "You cannot write to $P. Install as root: curl -fsSL $INSTALLER | sudo bash"
done

if [ -e "$DIR/Reef" ] && { dpkg -S "$DIR/Reef" || rpm -qf "$DIR/Reef"; } >/dev/null 2>&1; then
  fail "Reef in $DIR comes from a .deb or .rpm package. Update it with the newer package from https://github.com/$REPO/releases"
fi
if [ -e "$DIR" ] && [ ! -e "$DIR/Reef" ] && [ ! -e "$DIR/.env" ] && [ -n "$(ls -A "$DIR")" ]; then
  fail "$DIR has other files in it. Pick an empty folder with REEF_DIR."
fi

SERVICE=no
if command -v systemctl >/dev/null 2>&1 && [ "$(systemctl show reef.service -p WorkingDirectory --value 2>/dev/null || true)" = "$DIR" ]; then
  SERVICE=yes
  [ "$(id -u)" = "0" ] || fail "reef.service runs from $DIR. Update it as root: sudo reef update"
fi

TAG="${REEF_VERSION:-}"
for QUERY in "$API/latest" "$API?per_page=1"; do
  [ -z "$TAG" ] || break
  TAG=$(curl -fsSL "$QUERY" 2>/dev/null | sed -n 's/.*"tag_name"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' | sed -n 1p || true)
done
[ -n "$TAG" ] || fail "Could not find the latest release of $REPO. Set REEF_VERSION, for example REEF_VERSION=v0.9.0."

if [ -z "${REEF_VERSION:-}" ] && [ -x "$DIR/Reef" ] && [ "$(sed -n 1p "$DIR/.version.txt" 2>/dev/null)" = "$TAG" ]; then
  echo "Reef $TAG is already installed in $DIR. Nothing was changed."
  echo "To install it again, set REEF_VERSION=$TAG."
  exit 0
fi

ASSET="Reef-$TAG-linux-$ARCH.tar.gz"
BASE="https://github.com/$REPO/releases/download/$TAG"
NEW="$DIR/.new"
CLI="$BIN/reef.new"
TMP=$(mktemp -d)
STOPPED=no
SWAPPED=no
cleanup() {
  if [ "$SWAPPED" = "yes" ]; then "$CLI" rollback --yes >&2 || true; fi
  rm -rf "$TMP" "$NEW" "$CLI"
  if [ "$STOPPED" = "yes" ] && [ "$SERVICE" = "yes" ]; then
    echo "The update did not finish. Starting the installed version." >&2
    # A crash loop uses up the start limit of systemd
    systemctl reset-failed reef 2>/dev/null || true
    systemctl start reef || true
  elif [ "$STOPPED" = "yes" ]; then
    echo "The update did not finish and Reef is stopped. Start it again: reef" >&2
  fi
}
trap cleanup EXIT
trap 'exit 130' INT TERM HUP

echo "Installing Reef $TAG in $DIR"
curl -fL --progress-bar -o "$TMP/$ASSET" "$BASE/$ASSET" || fail "Could not download $ASSET from release $TAG."
curl -fsSL -o "$TMP/SHA256SUMS" "$BASE/SHA256SUMS" || fail "Could not download the checksums of release $TAG."
( cd "$TMP" && grep -F "  $ASSET" SHA256SUMS | sha256sum -c - ) >/dev/null 2>&1 || fail "The checksum of $ASSET is wrong. Nothing was changed."

# Unpacked next to the install, so the swap below only renames
rm -rf "$NEW"
mkdir -p "$NEW" "$BIN"
tar -xzf "$TMP/$ASSET" --no-same-owner -C "$NEW"
rm -rf "${NEW:?}"/{exports,log,backups,.core,.env,Reef.db}

RC=0
OUT=$("$NEW/Reef" migrate --help 2>&1) || RC=$?
if [ "$RC" != "0" ]; then
  case "$OUT" in
    *ICU*) fail "Reef needs the ICU library. Nothing was changed. Install it and try again:
  Debian or Ubuntu:  apt install libicu-dev
  Fedora or RHEL:    dnf install libicu" ;;
  esac
  echo "$OUT" >&2
  fail "Reef $TAG does not run on this machine. Nothing was changed."
fi

{
  printf '#!/usr/bin/env bash\n# reef command\nDIR="%s"\nBIN="%s"\nREPO="%s"\nINSTALLER="%s"\n' "$DIR" "$BIN" "$REPO" "$INSTALLER"
  cat <<'COMMAND'
set -euo pipefail

fail() { echo "$*" >&2; exit 1; }

usage() {
  cat <<'HELP'
  reef                      start in this terminal
  reef status               show if Reef runs, and where
  reef logs                 follow the logs
  reef login                show the first sign-in credentials
  reef accounts             manage accounts
  reef backup               save the database, keys and settings
  reef restore FILE         put a backup back
  reef update               install the latest release
  reef rollback             go back to the version before the last update
  reef uninstall [--purge]  remove Reef, --purge also deletes the data
  sudo reef service         run Reef as a systemd service
  sudo reef start|stop|restart
HELP
}

case "${1:-}" in help|-h|--help) usage; exit 0 ;; esac
[ -d "$DIR" ] || fail "There is no Reef in $DIR. Install it again: curl -fsSL $INSTALLER | bash"
if [ "$(id -u)" != "0" ] && [ ! -O "$DIR" ]; then exec sudo -- "$0" "$@"; fi
OWNER=$(stat -c %U "$DIR")

# Files made by root would lock out the service account
as_owner() {
  if [ "$(id -u)" = "0" ] && [ "$OWNER" != "root" ]; then runuser -u "$OWNER" -- "$@"; else "$@"; fi
}

# setting NAME JsonName default
setting() {
  local V NAME
  for NAME in "REEF_$1" "$1"; do
    V=$(sed -n "s/^[[:space:]]*\(export \)\{0,1\}$NAME[[:space:]]*=[[:space:]]*//p" "$DIR/.env" 2>/dev/null | tail -1 | sed "s/[[:space:]]#.*//; s/[[:space:]]*\$//; s/^[\"']//; s/[\"']\$//")
    if [ -n "$V" ]; then echo "$V"; return; fi
  done
  V=$(sed -n "s/^[[:space:]]*\"$2\"[[:space:]]*:[[:space:]]*\"\{0,1\}\([^\",]*\).*/\1/p" "$DIR/appsettings.json" 2>/dev/null | sed -n 1p)
  echo "${V:-$3}"
}

DB=$(setting DATABASE_PATH DatabasePath Reef.db)
case "$DB" in /*) ;; *) DB="$DIR/$DB" ;; esac
HOST=$(setting LISTEN_HOST ListenHost '*')
case "$HOST" in '*'|+|0.0.0.0|::|'[::]') HOST=localhost ;; esac
URL="http://$HOST:$(setting LISTEN_PORT ListenPort 8085)"

unit_dir() { systemctl show reef.service -p WorkingDirectory --value 2>/dev/null || true; }
is_service() { [ "$(unit_dir)" = "$DIR" ]; }

pids() {
  local PROC PROGRAM
  PROGRAM=$(readlink -f "$DIR/Reef")
  for PROC in /proc/[0-9]*; do
    if [ "$(readlink "$PROC/exe" 2>/dev/null || true)" = "$PROGRAM" ]; then echo "${PROC#/proc/}"; fi
  done
}

halt() {
  local PID
  if is_service; then systemctl stop reef; fi
  for PID in $(pids); do
    kill "$PID" 2>/dev/null || true
    for _ in $(seq 40); do [ -e "/proc/$PID/exe" ] || break; sleep 1; done
    [ ! -e "/proc/$PID/exe" ] || fail "Reef (process $PID) did not stop in 40 seconds."
  done
}

backup() {
  local FILE ITEM ITEMS=()
  if [ ! -e "$DB" ]; then echo "There is no database at $DB yet, so there is no backup."; return; fi
  for ITEM in "$DB" "$DB-wal" "$DB-shm" "$DB.bootstrap" "$DIR/.core" "$DIR/.env" "$DIR/appsettings.json"; do
    if [ -e "$ITEM" ]; then ITEMS+=("$ITEM"); fi
  done
  FILE="$DIR/backups/reef-$(date +%Y%m%d-%H%M%S).tar.gz"
  ( umask 077; mkdir -p "$DIR/backups"; tar -cPzf "$FILE" "${ITEMS[@]}" ) || { rm -f "$FILE"; fail "The backup failed."; }
  echo "Backup created: $FILE"
}

restore() {
  tar -tPzf "$1" >/dev/null 2>&1 || fail "$1 is not a backup that can be read. Nothing was changed."
  tar -tPzf "$1" | grep -Fx -- "$DB" >/dev/null || fail "$1 has no copy of $DB. Nothing was changed."
  rm -f "$DB" "$DB-wal" "$DB-shm"
  tar -xPzf "$1"
}

ask() {
  local ANSWER=""
  read -r -p "$1 Type yes to continue: " ANSWER < /dev/tty || true
  [ "$ANSWER" = "yes" ] || fail "Nothing was changed."
}

case "${1:-}" in
  start|restart)
    is_service || fail "There is no service. Start Reef here with: reef. Or make a service: sudo reef service"
    systemctl reset-failed reef 2>/dev/null || true
    systemctl "$1" reef
    echo "Reef: $URL" ;;
  stop)
    halt
    echo "Reef is stopped." ;;
  status)
    if is_service; then echo "Service: $(systemctl is-active reef || true)"; elif [ -n "$(pids)" ]; then echo "Running without a service"; else echo "Not running"; fi
    echo "Version: $(sed -n 1p "$DIR/.version.txt" 2>/dev/null)"
    echo "Folder:  $DIR"
    if curl -fsS --max-time 5 -o /dev/null "$URL/health" 2>/dev/null; then echo "Address: $URL"; else echo "No answer on $URL"; exit 1; fi ;;
  logs)
    if is_service; then exec journalctl -u reef -n 50 -f; fi
    LOG=$(find "$DIR/log" -name 'reef-*.log' 2>/dev/null | sort | tail -1)
    [ -n "$LOG" ] || fail "There are no logs yet."
    exec tail -n 50 -F "$LOG" ;;
  login)
    [ -e "$DB.bootstrap" ] || fail "There are no first sign-in credentials. Reef makes them on its first start and removes them when you change the password. To set a new password: reef accounts password USER PASSWORD"
    cat "$DB.bootstrap" ;;
  url) echo "$URL" ;;
  service)
    [ "$(id -u)" = "0" ] || fail "Run this as root: sudo reef service"
    command -v systemctl >/dev/null 2>&1 || fail "This machine has no systemd."
    case "$DIR" in /root|/root/*|/home/*) fail "A service cannot read $DIR. Install as root first: curl -fsSL $INSTALLER | sudo bash" ;; esac
    case "$DIR" in *[[:space:]%]*) fail "A service cannot run from a folder with spaces or percent signs." ;; esac
    UNIT=$(unit_dir)
    if [ -n "$UNIT" ] && [ "$UNIT" != "$DIR" ]; then fail "reef.service already runs from $UNIT."; fi
    halt
    id reef >/dev/null 2>&1 || useradd --system --home-dir "$DIR" --shell "$(command -v nologin || echo /bin/false)" reef
    chown -R reef:reef "$DIR"
    cat > /etc/systemd/system/reef.service <<UNITFILE
[Unit]
Description=Reef integration platform
After=network-online.target
Wants=network-online.target

[Service]
User=reef
WorkingDirectory=$DIR
ExecStart=$DIR/Reef
Restart=on-failure

[Install]
WantedBy=multi-user.target
UNITFILE
    systemctl daemon-reload
    systemctl enable --now reef
    echo "Reef runs as a service on $URL. First sign-in: sudo reef login" ;;
  backup)
    ACTIVE=no
    if is_service && systemctl is-active --quiet reef; then
      ACTIVE=yes
      trap 'systemctl start reef' EXIT
      systemctl stop reef
    fi
    [ -z "$(pids)" ] || fail "Stop Reef first: reef stop"
    backup
    if [ "$ACTIVE" = "yes" ]; then echo "Starting Reef again."; fi ;;
  restore)
    [ -f "${2:-}" ] || fail "Name a backup file: reef restore $DIR/backups/FILE"
    [ -z "$(pids)" ] || fail "Stop Reef first: reef stop"
    [ "${3:-}" = "--yes" ] || ask "This replaces the database, keys and settings."
    restore "$2"
    echo "The backup is restored. Start Reef again." ;;
  rollback)
    [ -d "$DIR/.previous/files" ] || fail "There is no earlier version to go back to."
    [ -z "$(pids)" ] || fail "Stop Reef first: reef stop"
    ARCHIVE=$(cat "$DIR/.previous/backup" 2>/dev/null || true)
    if [ -n "$ARCHIVE" ] && [ "${2:-}" != "--yes" ] && [ -t 0 ]; then ask "This also puts back the database from before the update. Changes since then are lost."; fi
    if [ -n "$ARCHIVE" ]; then restore "$ARCHIVE"; fi
    shopt -s dotglob nullglob
    for ITEM in "$DIR/.previous/files/"*; do
      rm -rf "${DIR:?}/$(basename "$ITEM")"
      mv "$ITEM" "$DIR/"
    done
    rm -rf "$DIR/.previous"
    echo "Reef $(sed -n 1p "$DIR/.version.txt" 2>/dev/null) is back." ;;
  update)
    TMP=$(mktemp)
    trap 'rm -f "$TMP"' EXIT
    curl -fsSL "$INSTALLER" -o "$TMP" && [ -s "$TMP" ] || fail "Could not download the installer from $INSTALLER."
    REEF_REPO="$REPO" REEF_DIR="$DIR" REEF_BIN="$BIN" bash "$TMP" ;;
  uninstall)
    if [ "${2:-}" = "--purge" ]; then ask "This deletes the database, keys, backups and exports in $DIR."; fi
    halt
    if is_service; then
      systemctl disable reef
      rm -f /etc/systemd/system/reef.service
      systemctl daemon-reload
    fi
    while IFS= read -r ITEM; do
      if [ -n "$ITEM" ]; then rm -rf "${DIR:?}/$ITEM"; fi
    done < <(cat "$DIR/.installed" 2>/dev/null)
    rm -rf "$DIR/.previous" "$DIR/.installed"
    if [ "${2:-}" = "--purge" ]; then
      rm -rf "$DIR"/{Reef.db,Reef.db-wal,Reef.db-shm,Reef.db.bootstrap,.core,.env,appsettings.json,exports,log,backups}
      rmdir "$DIR" 2>/dev/null || echo "Other files are still in $DIR."
      if [ -e "$DB" ]; then echo "The database at $DB was not deleted."; fi
      echo "Reef and its data are removed."
    else
      echo "Reef is removed. Your data is still in $DIR."
    fi
    rm -f "$BIN/reef"
    exit 0 ;;
  *)
    [ -x "$DIR/Reef" ] || fail "There is no Reef in $DIR. Install it again: curl -fsSL $INSTALLER | bash"
    if [ $# = 0 ] && [ -n "$(pids)" ]; then fail "Reef is already running on $URL."; fi
    as_owner test -r . || cd "$DIR"
    as_owner "$DIR/Reef" "$@" ;;
esac
COMMAND
} > "$CLI"
chmod 755 "$CLI"

UPDATE=no
if [ -e "$DIR/Reef" ]; then
  UPDATE=yes
  if [ "$SERVICE" = "yes" ] || [ -n "$("$CLI" status 2>/dev/null | grep "^Running" || true)" ]; then STOPPED=yes; fi
  "$CLI" stop >/dev/null || fail "Reef did not stop. Nothing was changed."
fi
OUT=$("$CLI" backup) || fail "No backup, no update. Nothing was changed."
if [ "$UPDATE" = "yes" ]; then echo "$OUT"; fi

if [ -f "$DIR/appsettings.json" ]; then rm -f "$NEW/appsettings.json"; else mv "$NEW/appsettings.json" "$DIR/"; fi
if [ "$UPDATE" = "yes" ]; then
  rm -rf "$DIR/.previous"
  mkdir -p "$DIR/.previous/files"
  printf '%s\n' "$OUT" | sed -n 's/^Backup created: //p' > "$DIR/.previous/backup"
  SWAPPED=yes
fi
shopt -s dotglob
for ITEM in "$NEW"/*; do
  NAME=$(basename "$ITEM")
  if [ -e "$DIR/$NAME" ]; then
    if [ "$UPDATE" = "yes" ]; then mv "$DIR/$NAME" "$DIR/.previous/files/"; else rm -rf "${DIR:?}/$NAME"; fi
  fi
  mv "$ITEM" "$DIR/"
  echo "$NAME"
done > "$TMP/installed"
shopt -u dotglob
cp "$TMP/installed" "$DIR/.installed"

if [ ! -e "$DIR/.env" ]; then
  if [ -e "$DIR/Reef.db" ]; then
    echo "Warning: $DIR has a database but no .env. Set ENCRYPTION_KEY to the key you used before." >&2
  else
    ( umask 077; printf 'ENCRYPTION_KEY=%s\n' "$(head -c 48 /dev/urandom | base64 | tr -d '\n')" > "$DIR/.env" )
    NEWKEY=yes
  fi
fi
if [ "$(id -u)" = "0" ]; then chown -R --reference="$DIR" "$DIR"; fi

if [ "$SERVICE" = "yes" ]; then
  URL=$("$CLI" url)
  echo "Starting Reef $TAG on $URL"
  systemctl start reef || true
  HEALTH=waiting
  for _ in $(seq "${REEF_WAIT:-120}"); do
    sleep 1
    case "$(systemctl show reef -p ActiveState -p SubState -p NRestarts 2>/dev/null)" in
      *ActiveState=failed*|*ActiveState=inactive*|*SubState=auto-restart*|*NRestarts=[1-9]*) HEALTH=failed; break ;;
    esac
    if curl -fsS --max-time 5 -o /dev/null "$URL/health" 2>/dev/null; then HEALTH=ok; break; fi
  done
  if [ "$HEALTH" = "failed" ]; then
    systemctl stop reef || true
    fail "Reef $TAG did not start. Going back to the installed version. The reason is in: journalctl -u reef -n 50"
  fi
  if [ "$HEALTH" = "ok" ]; then rm -rf "$DIR/.previous"; fi
fi
WAS=$STOPPED
STOPPED=no
SWAPPED=no
mv -f "$CLI" "$BIN/reef"

echo
if [ "${HEALTH:-}" = "waiting" ]; then
  echo "Reef $TAG runs but does not answer on $URL yet. A large database can take longer."
  echo "Check it: sudo reef status. To go back: sudo reef stop, then sudo reef rollback, then sudo reef start"
elif [ "$UPDATE" = "yes" ]; then
  echo "Reef is updated to $TAG."
  if [ "$SERVICE" = "no" ] && [ "$WAS" = "yes" ]; then echo "Reef is stopped. Start it again: reef"; fi
else
  echo "Reef $TAG is installed in $DIR."
fi
echo "Settings: $DIR/.env"
if [ "${NEWKEY:-}" = "yes" ]; then echo "Back up this file. It holds the encryption key, and stored secrets cannot be read without it."; fi
echo
"$BIN/reef" help

case ":$PATH:" in
  *":$BIN:"*) ;;
  *) echo; echo "$BIN is not on your PATH. Add it: echo 'export PATH=\"$BIN:\$PATH\"' >> ~/.bashrc" ;;
esac
}

main "$@"
