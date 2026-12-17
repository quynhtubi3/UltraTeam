#!/usr/bin/env bash
# certbot deploy hook: install as
# /etc/letsencrypt/renewal-hooks/deploy/reload-nginx.sh (root:root 0755).
# `certonly --webroot` does not reload nginx by itself; without this hook a
# renewed certificate stays unused until the next manual reload.
set -euo pipefail

if ! nginx -t >/dev/null 2>&1; then
    echo "nginx -t failed; not reloading after certificate renewal." >&2
    exit 1
fi
systemctl reload nginx
