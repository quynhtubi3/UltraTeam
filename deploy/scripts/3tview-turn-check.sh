#!/usr/bin/env bash
# Read-only verification of the coturn TURN relay used by ThreeTView.
# Run on the signaling VPS as root: it reads root-owned configuration and
# compares the shared secret without printing it.
#
# Checks: coturn active, REST auth only (no static users), UDP-only options,
# signaling/matching secret, STUN binding, and one authenticated UDP allocation
# with a per-session REST credential.
set -uo pipefail

turn_conf="${NOVA_TURN_CONF:-/etc/turnserver.conf}"
server_json="${NOVA_SERVER_JSON:-/etc/3tview-signaling/server.json}"
host="${NOVA_TURN_HOST:-127.0.0.1}"
port="${NOVA_TURN_PORT:-3478}"

fail=0
ok() { printf '[ok]   %s\n' "$1"; }
warn() { printf '[warn] %s\n' "$1"; }
bad() { printf '[fail] %s\n' "$1"; fail=1; }

if [ "$(id -u)" -ne 0 ]; then
    echo "Chay bang root: script doc cau hinh root-owned de so khop secret." >&2
    exit 2
fi
if [ ! -r "$turn_conf" ]; then bad "khong doc duoc $turn_conf"; exit 1; fi
if [ ! -r "$server_json" ]; then bad "khong doc duoc $server_json"; exit 1; fi
if ! command -v python3 >/dev/null 2>&1; then bad "thieu python3 de doc server.json"; exit 1; fi

if systemctl is-active --quiet coturn; then ok "coturn.service dang chay"; else bad "coturn.service khong chay"; fi

if grep -Eq '^[[:space:]]*use-auth-secret([[:space:]]|$)' "$turn_conf"; then
    ok "REST credential (use-auth-secret) da bat"
else
    bad "thieu use-auth-secret; signaling se khong the cap credential ngan han"
fi
if grep -Eq '^[[:space:]]*user=' "$turn_conf"; then
    bad "co user= co dinh; chi duoc dung REST secret"
else
    ok "khong co mat khau TURN co dinh"
fi

for opt in fingerprint no-tls no-dtls no-tcp no-tcp-relay; do
    if grep -Eq "^[[:space:]]*${opt}([[:space:]]|$)" "$turn_conf"; then
        ok "tuy chon ${opt}"
    else
        warn "thieu tuy chon ${opt} (kiem tra lai chu dich cua ban)"
    fi
done

secret_turn="$(sed -n 's/^[[:space:]]*static-auth-secret=//p' "$turn_conf" | head -n1 | tr -d '\r')"
secret_nova="$(python3 - "$server_json" <<'PY'
import json, sys
try:
    with open(sys.argv[1], encoding="utf-8") as handle:
        data = json.load(handle)
except Exception:
    print("")
else:
    print(str(data.get("ice", {}).get("turnSecret", "")))
PY
)"

if [ -z "$secret_turn" ] || [ "$secret_turn" = "__TURN_SECRET__" ]; then
    bad "static-auth-secret chua duoc cau hinh"
elif [ "$secret_turn" = "$secret_nova" ]; then
    ok "ice.turnSecret trong server.json khop static-auth-secret"
else
    bad "ice.turnSecret trong server.json KHONG khop static-auth-secret"
fi
if [ "${#secret_turn}" -ge 32 ]; then
    ok "do dai TURN secret >= 32 ky tu"
else
    warn "TURN secret ngan hon 32 ky tu"
fi

external_ip="$(sed -n 's/^[[:space:]]*external-ip=//p' "$turn_conf" | head -n1 | tr -d '\r')"
if [ -z "$external_ip" ] || [ "$external_ip" = "__PUBLIC_IP__" ]; then
    bad "external-ip chua duoc cau hinh"
else
    ok "external-ip da cau hinh"
fi
listening_ip="$(sed -n 's/^[[:space:]]*listening-ip=//p' "$turn_conf" | head -n1 | tr -d '\r')"
if [ -z "$listening_ip" ] || [ "$listening_ip" = "__PUBLIC_IP__" ]; then
    bad "listening-ip chua duoc cau hinh"
else
    ok "listening-ip da cau hinh ($listening_ip)"
fi

min_port="$(sed -n 's/^[[:space:]]*min-port=//p' "$turn_conf" | head -n1 | tr -d '\r')"
max_port="$(sed -n 's/^[[:space:]]*max-port=//p' "$turn_conf" | head -n1 | tr -d '\r')"
total_quota="$(sed -n 's/^[[:space:]]*total-quota=//p' "$turn_conf" | head -n1 | tr -d '\r')"
user_quota="$(sed -n 's/^[[:space:]]*user-quota=//p' "$turn_conf" | head -n1 | tr -d '\r')"
if [[ "$min_port" =~ ^[0-9]+$ ]] && [[ "$max_port" =~ ^[0-9]+$ ]] && [ "$max_port" -ge "$min_port" ]; then
    relay_ports=$((max_port - min_port + 1))
    printf '[info] dai relay UDP %s-%s (%s cong): mo dung dai nay tren firewall, khong mo TCP\n' "$min_port" "$max_port" "$relay_ports"
    if [[ "$total_quota" =~ ^[0-9]+$ ]] && [ "$total_quota" -gt "$relay_ports" ]; then
        bad "total-quota=$total_quota lon hon so cong relay ($relay_ports); allocation se that bai khi het cong"
    elif [[ "$total_quota" =~ ^[0-9]+$ ]]; then
        ok "total-quota=$total_quota nam trong so cong relay ($relay_ports)"
    else
        bad "thieu hoac sai total-quota"
    fi
    if [[ "$user_quota" =~ ^[0-9]+$ ]] && [ "$user_quota" -gt 0 ]; then
        ok "user-quota=$user_quota"
    else
        bad "thieu hoac sai user-quota"
    fi
else
    bad "min-port/max-port khong hop le"
fi

if command -v ufw >/dev/null 2>&1; then
    firewall="$(ufw status 2>/dev/null || true)"
    if printf '%s\n' "$firewall" | grep -q "3478/udp"; then
        ok "ufw mo 3478/udp"
    else
        bad "ufw chua mo 3478/udp"
    fi
    if printf '%s\n' "$firewall" | grep -qE "(${min_port}:${max_port})/udp|${min_port}:${max_port}[[:space:]].*udp"; then
        ok "ufw mo dai relay ${min_port}-${max_port}/udp"
    else
        bad "ufw chua mo dai relay ${min_port}-${max_port}/udp"
    fi
    if printf '%s\n' "$firewall" | grep -qE "(3478|${min_port}:${max_port})/tcp"; then
        bad "ufw mo TCP cho TURN; chi duoc dung UDP"
    else
        ok "ufw khong mo TCP cho TURN"
    fi
else
    warn "khong co ufw; tu kiem tra firewall cho 3478/udp va ${min_port}-${max_port}/udp"
fi

denied=0
for pattern in '10\.' '127\.' '169\.254\.' '172\.1[6-9]\.' '172\.2[0-9]\.' '172\.3[01]\.' '192\.168\.' 'fc00:' 'fe80:'; do
    if grep -Eq "^[[:space:]]*denied-peer-ip=.*${pattern}" "$turn_conf"; then denied=$((denied + 1)); fi
done
if [ "$denied" -ge 6 ]; then
    ok "denied-peer-ip chan cac dai noi bo ($denied nhom)"
else
    warn "denied-peer-ip thieu mot so dai noi bo; kiem tra lai"
fi

if command -v turnutils_stunclient >/dev/null 2>&1; then
    if timeout 10 turnutils_stunclient -p "$port" "$host" >/dev/null 2>&1; then
        ok "STUN binding UDP $host:$port"
    else
        bad "STUN binding UDP $host:$port that bai"
    fi
else
    warn "khong co turnutils_stunclient (goi coturn cung cap); bo qua STUN"
fi

if command -v turnutils_uclient >/dev/null 2>&1 && command -v openssl >/dev/null 2>&1 && [ -n "$secret_turn" ]; then
    user="$(( $(date +%s) + 120 )):novacheck"
    password="$(printf '%s' "$user" | openssl dgst -sha1 -hmac "$secret_turn" -binary | base64)"
    log="$(mktemp /tmp/3tview-turn-check.XXXXXX)"
    if timeout 20 turnutils_uclient -p "$port" -u "$user" -w "$password" -n 1 -m 1 "$host" >"$log" 2>&1; then
        ok "cap phep UDP allocation bang credential REST"
    else
        bad "UDP allocation voi credential REST that bai (xem log ben duoi)"
        tail -n 10 "$log"
    fi
    rm -f "$log"
else
    warn "thieu turnutils_uclient/openssl hoac secret; bo qua kiem tra allocation"
fi

if [ "$fail" -ne 0 ]; then
    printf '\nCo kiem tra that bai. Chi mo luu luong TURN sau khi sua cac muc [fail].\n'
fi
exit "$fail"
