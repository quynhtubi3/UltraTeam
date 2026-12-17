#!/usr/bin/env bash
# Read-only preflight for a ThreeTView deployment. Run as root on the VPS.
# Checks local services, loopback binding, public health/readiness, the signed
# endpoint document (signature, expiry, URL and live-certificate pin), TLS
# chain/expiry, the WSS upgrade, file permissions, installed operators' scripts
# and Nginx syntax. It never changes configuration.
set -uo pipefail

domain="${1:-}"
if [ -z "$domain" ]; then
    echo "Usage: 3tview-preflight.sh <signal.example.com>" >&2
    exit 2
fi

failures=0
pass() { printf 'PASS  %s\n' "$*"; }
fail() { printf 'FAIL  %s\n' "$*"; failures=$((failures + 1)); }
info() { printf 'INFO  %s\n' "$*"; }
warn() { printf 'WARN  %s\n' "$*"; }

if [ "$(id -u)" -ne 0 ]; then
    info "not running as root; root-owned configuration files may be unreadable"
fi

for command in curl openssl systemctl nginx getent python3 ss timeout; do
    command -v "$command" >/dev/null 2>&1 || fail "required command missing: $command"
done

for unit in 3tview-signaling.service nginx.service; do
    if systemctl is-active --quiet "$unit"; then pass "$unit active"; else fail "$unit is not active"; fi
done
if systemctl is-active --quiet coturn.service; then pass "coturn.service active"; else fail "coturn.service is not active"; fi

if curl -fsS --max-time 5 http://127.0.0.1:8081/health | grep -q '"status":"ok"'; then
    pass "local /health is ok"
else
    fail "local /health failed"
fi
if curl -fsS --max-time 5 http://127.0.0.1:8081/ready >/dev/null; then
    pass "local /ready is healthy"
else
    fail "local /ready is not healthy (persistence or shutdown state)"
fi

listeners="$(ss -ltnH 2>/dev/null | awk '{print $4}' | grep -E '(^|:)(8081)$' || true)"
if printf '%s\n' "$listeners" | grep -qE '^(0\.0\.0\.0|\[::\]|\[::ffff:0\.0\.0\.0\]):8081$'; then
    fail "signaling port 8081 is exposed beyond loopback ($(printf '%s' "$listeners" | tr '\n' ' '))"
elif printf '%s\n' "$listeners" | grep -qE '^(127\.0\.0\.1|\[::1\]):8081$'; then
    pass "signaling listens on loopback only"
else
    fail "no loopback listener on 127.0.0.1:8081"
fi

if curl -fsS --max-time 10 "https://$domain/health" | grep -q '"status":"ok"'; then
    pass "public /health is ok"
else
    fail "public /health failed"
fi
if curl -fsS --max-time 10 "https://$domain/ready" >/dev/null; then
    pass "public /ready is healthy"
else
    fail "public /ready failed"
fi

endpoint_file="$(mktemp)"
trap 'rm -f "$endpoint_file"' EXIT
if curl -fsS --max-time 10 "https://$domain/desktop/endpoint" -o "$endpoint_file" 2>/dev/null; then
    size="$(wc -c < "$endpoint_file")"
    if [ "$size" -ge 64 ] && [ "$size" -le 16384 ]; then
        pass "signed endpoint document returned (${size} bytes)"
    else
        fail "signed endpoint document has invalid size (${size} bytes)"
    fi
    payload_fields="$(python3 - "$endpoint_file" <<'PY' 2>/dev/null || true
import base64, json, sys
try:
    with open(sys.argv[1], encoding="utf-8") as handle:
        document = json.load(handle)
    payload = json.loads(base64.b64decode(document["payload"], validate=True).decode("utf-8"))
    pins = payload.get("pins") or []
    print(payload.get("url", ""))
    print(payload.get("environment", ""))
    print(payload.get("notAfter", ""))
    print(" ".join(str(pin) for pin in pins))
except Exception:
    raise SystemExit(1)
PY
)"
    payload_url="$(printf '%s\n' "$payload_fields" | sed -n '1p')"
    payload_env="$(printf '%s\n' "$payload_fields" | sed -n '2p')"
    payload_not_after="$(printf '%s\n' "$payload_fields" | sed -n '3p')"
    payload_pins="$(printf '%s\n' "$payload_fields" | sed -n '4p')"
    if [ "$payload_url" = "wss://$domain/ws" ]; then
        pass "endpoint URL matches wss://$domain/ws"
    else
        fail "endpoint URL '$payload_url' does not match wss://$domain/ws"
    fi
    if [ "$payload_env" = "production" ] || [ "$payload_env" = "staging" ]; then
        info "endpoint environment: $payload_env"
    else
        fail "endpoint environment is missing or invalid"
    fi
    now="$(date -u +%s)"
    if [ -n "$payload_not_after" ] && not_after="$(date -u -d "$payload_not_after" +%s 2>/dev/null)"; then
        if [ "$not_after" -le "$now" ]; then
            fail "signed endpoint document expired at $payload_not_after"
        elif [ "$not_after" -le "$((now + 14 * 86400))" ]; then
            fail "signed endpoint expires in less than 14 days ($payload_not_after)"
        elif [ "$not_after" -le "$((now + 30 * 86400))" ]; then
            warn "signed endpoint expires within 30 days ($payload_not_after)"
        else
            pass "signed endpoint validity ends $payload_not_after"
        fi
    else
        fail "cannot read the endpoint notAfter value"
    fi
    if [ -n "${NOVA_ENDPOINT_PUBLIC_KEY:-}" ]; then
        if [ ! -r "$NOVA_ENDPOINT_PUBLIC_KEY" ]; then
            fail "NOVA_ENDPOINT_PUBLIC_KEY is not readable: $NOVA_ENDPOINT_PUBLIC_KEY"
        elif [ ! -x /opt/3tview-signaling/ThreeTView.Signaling ]; then
            fail "signaling executable missing for endpoint signature verification"
        elif /opt/3tview-signaling/ThreeTView.Signaling --verify-endpoint "$endpoint_file" "$NOVA_ENDPOINT_PUBLIC_KEY" >/dev/null 2>&1; then
            pass "endpoint signature verifies with the operator public key"
        else
            fail "endpoint signature does not verify with the operator public key"
        fi
    else
        warn "set NOVA_ENDPOINT_PUBLIC_KEY=/path/to/endpoint-key.pem.pub to verify the signature"
    fi
else
    fail "could not download the signed endpoint document"
    payload_pins=""
fi

if openssl s_client -connect "$domain:443" -servername "$domain" -verify_return_error </dev/null 2>/dev/null | grep -q 'Verify return code: 0 (ok)'; then
    pass "TLS chain verifies for $domain"
else
    fail "TLS verification failed for $domain"
fi
fingerprint="$(openssl s_client -connect "$domain:443" -servername "$domain" </dev/null 2>/dev/null \
    | openssl x509 -noout -fingerprint -sha256 2>/dev/null | cut -d= -f2 | tr -d ':' | tr 'A-F' 'a-f')"
if [ "${#fingerprint}" -eq 64 ]; then
    info "current certificate SHA256 pin: $fingerprint"
    if [ -n "${payload_pins:-}" ]; then
        pin_match=0
        for pin in $payload_pins; do
            [ "$pin" = "$fingerprint" ] && pin_match=1
        done
        if [ "$pin_match" -eq 1 ]; then
            pass "current certificate pin is present in the signed endpoint"
        else
            fail "current certificate pin is NOT in the signed endpoint; clients cannot connect"
        fi
    fi
else
    fail "could not read the public certificate fingerprint"
fi
end_date="$(openssl s_client -connect "$domain:443" -servername "$domain" </dev/null 2>/dev/null \
    | openssl x509 -noout -enddate 2>/dev/null | cut -d= -f2)"
if [ -n "$end_date" ] && cert_end="$(date -u -d "$end_date" +%s 2>/dev/null)"; then
    cert_days=$(( (cert_end - $(date -u +%s)) / 86400 ))
    if [ "$cert_days" -lt 7 ]; then
        fail "public certificate expires in $cert_days day(s)"
    elif [ "$cert_days" -lt 21 ]; then
        warn "public certificate expires in $cert_days day(s); verify renewal and pin rotation"
    else
        pass "public certificate valid for $cert_days more day(s)"
    fi
else
    fail "could not read the public certificate expiry"
fi

ws_status="$({ printf 'GET /ws HTTP/1.1\r\nHost: %s\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n\r\n' "$domain"; sleep 2; } \
    | timeout 12 openssl s_client -quiet -connect "$domain:443" -servername "$domain" 2>/dev/null \
    | head -n 1 | tr -d '\r')"
if [ "$ws_status" = "HTTP/1.1 101 Switching Protocols" ]; then
    pass "WSS upgrade on /ws returns 101"
else
    fail "WSS upgrade on /ws failed (first response: '${ws_status:-none}')"
fi

for file in /etc/3tview-signaling/server.json /etc/3tview-signaling/3tview-signaling.env; do
    if [ -f "$file" ]; then
        mode="$(stat -c '%a' "$file")"
        case "$file:$mode" in
            /etc/3tview-signaling/server.json:640) pass "server.json mode 640" ;;
            /etc/3tview-signaling/3tview-signaling.env:600) pass "env file mode 600" ;;
            *) fail "$file has mode $mode (expected 640 for server.json, 600 for env)" ;;
        esac
    else
        fail "missing $file"
    fi
done

if [ -d /var/lib/3tview-signaling ] && [ "$(stat -c '%U:%G' /var/lib/3tview-signaling)" = "3tview-signaling:3tview-signaling" ]; then
    pass "state directory owned by 3tview-signaling"
else
    fail "state directory missing or owned incorrectly"
fi
state_mode="$(stat -c '%a' /var/lib/3tview-signaling 2>/dev/null || true)"
if [ "$state_mode" = "700" ]; then pass "state directory mode 700"; else fail "state directory mode is '$state_mode' (expected 700)"; fi

if [ -f /etc/3tview-signaling/signed-endpoint.json ]; then
    mode="$(stat -c '%a' /etc/3tview-signaling/signed-endpoint.json)"
    if [ "$mode" = "640" ]; then pass "signed endpoint file mode 640"; else fail "signed endpoint file has mode $mode (expected 640)"; fi
else
    fail "missing /etc/3tview-signaling/signed-endpoint.json"
fi

for script in health-check.sh backup.sh restore.sh 3tview-backup-crypto.sh preflight.sh turn-check.sh; do
    if [ -x "/usr/local/lib/nova/$script" ]; then pass "operator script $script installed"; else fail "missing executable /usr/local/lib/nova/$script"; fi
done

if [ -f /etc/3tview-signaling/backup-recipient ]; then
    recipient_mode="$(stat -c '%a' /etc/3tview-signaling/backup-recipient)"
    if [ "$recipient_mode" = "600" ]; then pass "backup encryption recipient mode 600"; else fail "backup-recipient has mode $recipient_mode (expected 600)"; fi
    if [ -r /etc/3tview-signaling/backup-recipient ]; then
        info "backup archives will be encrypted for: $(cut -d' ' -f1 /etc/3tview-signaling/backup-recipient 2>/dev/null || echo unknown)"
    fi
else
    warn "no /etc/3tview-signaling/backup-recipient: backup.sh writes plaintext archives containing the TURN secret"
fi

if [ -f /etc/nginx/conf.d/3tview-limits.conf ]; then
    pass "nginx edge limit zones installed"
else
    warn "no /etc/nginx/conf.d/3tview-limits.conf: no limit_req/limit_conn in front of signaling"
fi

if systemctl is-active --quiet 3tview-signaling-health.timer; then
    pass "health timer active"
else
    warn "health timer not active; install deploy/systemd/3tview-signaling-health.{service,timer} for local auto-recovery"
fi

if nginx -t >/dev/null 2>&1; then pass "nginx configuration valid"; else fail "nginx -t failed"; fi

if getent ahosts "$domain" >/dev/null 2>&1; then pass "DNS resolves $domain"; else fail "DNS does not resolve $domain"; fi

echo
if [ "$failures" -eq 0 ]; then
    echo "Preflight passed. This is not a substitute for a real two-network session test."
    exit 0
fi
echo "Preflight failed with $failures issue(s)."
exit 1
