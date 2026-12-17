#!/bin/sh
set -e

if [ "$(id -u)" = "0" ]; then
    # Volumes from root era releases
    for dir in /app/data /app/.core /app/log /app/exports \
        "$(dirname "${REEF_DATABASE_PATH:-${DATABASE_PATH:-/app/data/Reef.db}}")" "${REEF_EXPORTS_PATH:-${EXPORTS_PATH:-/app/exports}}"; do
        mkdir -p "$dir"
        find "$dir" ! -user "$APP_UID" -exec chown "$APP_UID:$APP_UID" {} +
    done
    exec setpriv --reuid="$APP_UID" --regid="$APP_UID" --init-groups "$@"
fi

exec "$@"
