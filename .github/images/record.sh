#!/usr/bin/env bash
# Records reef.gif and the screenshots from fresh demo data in a copy of the repository
# Usage: .github/images/record.sh, needs the .NET SDK, Node, curl and free ports 8085 and 8086
set -euo pipefail

ROOT=$(cd "$(dirname "$0")/../.." && pwd)
OUT=$ROOT/.github/images
CACHE=${REEF_RECORD_DIR:-$HOME/.cache/reef-record}
export WORK=$CACHE/work BASE_URL=http://127.0.0.1:8085

curl -s -o /dev/null "$BASE_URL" && { echo "port 8085 is in use, stop the demo server first" >&2; exit 1; }

rm -rf "$WORK"; mkdir -p "$WORK/frames" "$WORK/reef"
(cd "$ROOT" && git ls-files -z | tar --null -T - -cf -) | tar -xf - -C "$WORK/reef"
npm install --prefix "$CACHE" --no-audit --no-fund --silent playwright@1.66.1 ffmpeg-static@5.2.0 &
ENCRYPTION_KEY=$(openssl rand -base64 48 | tr -d '\n')
export ENCRYPTION_KEY
cd "$WORK/reef"
dotnet run .contrib/SeedWorkflows.cs > "$WORK/seed.log" 2>&1 || { tail -20 "$WORK/seed.log" >&2; exit 1; }
wait $!
"$CACHE/node_modules/.bin/playwright" install chromium
# the demo imports one bad row on purpose
sed -i 's/RCK-MNT-01,0,/RCK-MNT-01,2,/' data/demo/inbound/orders.csv

dotnet run .contrib/SeedWorkflows.cs -- --serve > "$WORK/reef.log" 2>&1 &
trap 'pkill -P $server || true; kill $server 2>/dev/null || true' EXIT
server=$!
for _ in $(seq 1 60); do curl -sf -o /dev/null "$BASE_URL/health" && break; sleep 0.5; done

cp "$OUT/record.mjs" "$CACHE/record.mjs"
node "$CACHE/record.mjs"

FFMPEG=$CACHE/node_modules/ffmpeg-static/ffmpeg
"$FFMPEG" -y -v error -framerate 25 -i "$WORK/frames/%04d.png" \
  -vf "split[a][b];[a]palettegen=stats_mode=full[p];[b][p]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle" "$OUT/reef.gif"
for still in "$WORK"/*.png; do
  "$FFMPEG" -y -v error -i "$still" -quality 92 "$OUT/$(basename "$still" .png).webp"
done
du -h "$OUT"/reef.gif "$OUT"/*.webp
