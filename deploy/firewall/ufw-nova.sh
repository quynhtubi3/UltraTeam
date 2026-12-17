#!/usr/bin/env bash
# ThreeTView firewall baseline (ufw). Review before running.
# The relay range is read from /etc/turnserver.conf so firewall and coturn
# cannot drift apart. SSH must stay reachable: SSH_PORT defaults to 22 and is
# checked against the port of the current SSH session before ufw is enabled.
set -euo pipefail

if [ "$(id -u)" -ne 0 ]; then
    echo "Run as root (ufw changes the host firewall)." >&2
    exit 1
fi
if ! command -v ufw >/dev/null 2>&1; then
    echo "ufw is not installed; install it first (apt install ufw)." >&2
    exit 1
fi

ssh_port="${SSH_PORT:-22}"
if ! [[ "$ssh_port" =~ ^[0-9]+$ ]] || [ "$ssh_port" -lt 1 ] || [ "$ssh_port" -gt 65535 ]; then
    echo "SSH_PORT must be an integer in 1..65535 (got '$ssh_port')." >&2
    exit 1
fi
# Refuse to lock the operator out when the live session uses another port.
if [ -n "${SSH_CONNECTION:-}" ]; then
    active_ssh_port="${SSH_CONNECTION##* }"
    if [ "$active_ssh_port" != "$ssh_port" ]; then
        echo "Refusing to enable ufw: this SSH session uses port $active_ssh_port but SSH_PORT=$ssh_port." >&2
        echo "Re-run with SSH_PORT=$active_ssh_port after confirming the sshd configuration." >&2
        exit 1
    fi
fi

turn_conf="${NOVA_TURN_CONF:-/etc/turnserver.conf}"
min_port=49160
max_port=49259
if [ -r "$turn_conf" ]; then
    file_min="$(sed -n 's/^[[:space:]]*min-port=//p' "$turn_conf" | head -n1 | tr -d '\r')"
    file_max="$(sed -n 's/^[[:space:]]*max-port=//p' "$turn_conf" | head -n1 | tr -d '\r')"
    if [[ "$file_min" =~ ^[0-9]+$ ]] && [[ "$file_max" =~ ^[0-9]+$ ]]; then
        min_port="$file_min"
        max_port="$file_max"
    else
        echo "WARNING: cannot read min-port/max-port from $turn_conf; using $min_port-$max_port." >&2
    fi
else
    echo "WARNING: $turn_conf not found; using default relay range $min_port-$max_port." >&2
    echo "Re-run this script after coturn is configured so the range matches." >&2
fi
if [ "$min_port" -lt 1024 ] || [ "$max_port" -gt 65535 ] || [ "$max_port" -lt "$min_port" ]; then
    echo "Invalid TURN relay range: $min_port-$max_port." >&2
    exit 1
fi

ufw default deny incoming
ufw default allow outgoing
ufw allow "$ssh_port/tcp" comment 'SSH administration'
ufw allow 80/tcp comment 'ACME HTTP-01 and HTTPS redirect'
ufw allow 443/tcp comment 'ThreeTView signaling WSS'
ufw allow 3478/udp comment 'TURN UDP'
ufw allow "$min_port:$max_port/udp" comment 'TURN relay range (must match coturn)'
ufw --force enable
ufw status verbose

if [ -f /etc/default/ufw ] && ! grep -Eq '^[[:space:]]*IPV6=yes' /etc/default/ufw; then
    echo "WARNING: IPv6 is disabled in /etc/default/ufw; IPv6 HTTP/TURN traffic is not filtered." >&2
fi

# Do not open 3478/tcp or the relay range on TCP: this deployment is UDP-only.
