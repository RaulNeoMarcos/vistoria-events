#!/usr/bin/env bash
set -euo pipefail
base=http://127.0.0.1:5080/inspections
id=$(cat /proc/sys/kernel/random/uuid)
status() { curl -s -o /dev/null -w '%{http_code}' "$@"; }
for i in {1..60}; do
  if [[ $(status "$base/$id") == 404 ]]; then break; fi
  sleep 1
done
[[ $(status "$base/$id") == 404 ]]
[[ $(status -X POST "$base/00000000-0000-0000-0000-000000000000/complete") == 400 ]]
for i in 1 2; do
  [[ $(status -X POST "$base/$id/complete") == 202 ]]
done
for i in {1..30}; do
  logs=$(docker compose logs worker)
  if grep -q "$id duplicate" <<< "$logs"; then break; fi
  sleep 1
done
[[ $(grep -c "$id created" <<< "$logs") == 1 ]]
[[ $(grep -c "$id duplicate" <<< "$logs") == 1 ]]
curl -fsS "$base/$id" | grep "$id"
echo "OK: 404, 400, 202, redelivery and projection"
