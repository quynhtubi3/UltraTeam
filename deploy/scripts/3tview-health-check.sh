#!/usr/bin/env bash
# Installed as /usr/local/lib/nova/health-check.sh and run by 3tview-signaling-health.timer.
# Restarts the signaling unit only after several consecutive failures so a single
# transient timeout does not drop live sessions.
set -euo pipefail

base="${NOVA_HEALTH_URL:-http://127.0.0.1:8081}"
state="${NOVA_HEALTH_STATE:-/run/3tview-signaling-health.failures}"
threshold="${NOVA_HEALTH_THRESHOLD:-3}"

if curl -fsS --max-time 5 "$base/health" >/dev/null 2>&1 &&
   curl -fsS --max-time 5 "$base/ready" >/dev/null 2>&1; then
    rm -f "$state"
    exit 0
fi

count=0
if [ -f "$state" ]; then
    count="$(cat "$state" 2>/dev/null || echo 0)"
    case "$count" in ''|*[!0-9]*) count=0 ;; esac
fi
count=$((count + 1))
printf '%s\n' "$count" > "$state"
logger -t 3tview-health "signaling health check failed (${count}/${threshold})"

if [ "$count" -ge "$threshold" ]; then
    logger -t 3tview-health "restarting 3tview-signaling after ${count} consecutive failures"
    systemctl restart 3tview-signaling.service
    rm -f "$state"
fi

exit 1
