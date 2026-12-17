#!/usr/bin/env bash
# Restore a ThreeTView signaling backup created by 3tview-backup.sh.
# This stops the service, replaces configuration and state, then starts it again.
# Run as root only after taking a fresh backup.
set -euo pipefail

if [ "$(id -u)" -ne 0 ]; then
    echo "Run as root." >&2
    exit 1
fi
if [ $# -lt 1 ]; then
    echo "Usage: 3tview-restore.sh <3tview-signaling-YYYYmmddTHHMMSSZ.tar.gz[.age|.gpg]> [--yes]" >&2
    exit 2
fi

archive="$1"
assume_yes="${2:-}"
if [ ! -f "$archive" ]; then
    echo "Archive not found: $archive" >&2
    exit 1
fi

crypto="$(dirname "$0")/3tview-backup-crypto.sh"
if [ ! -r "$crypto" ]; then
    crypto=/usr/local/lib/nova/3tview-backup-crypto.sh
fi
if [ ! -r "$crypto" ]; then
    echo "Cannot find 3tview-backup-crypto.sh next to this script or in /usr/local/lib/nova." >&2
    exit 1
fi
# shellcheck source=3tview-backup-crypto.sh
. "$crypto"

case "$archive" in
    *.tar.gz) encryption="" ;;
    *.tar.gz.age) encryption="age" ;;
    *.tar.gz.gpg) encryption="gpg" ;;
    *)
        echo "Unsupported archive extension; expected .tar.gz, .tar.gz.age or .tar.gz.gpg." >&2
        exit 1
        ;;
esac

if [ -f "$archive.sha256" ]; then
    sha256sum -c "$archive.sha256"
else
    echo "WARNING: $archive.sha256 is missing; archive integrity is not verified." >&2
fi

# Decrypt to a private temporary file; the checks below still inspect the
# plaintext tar, and nothing decrypted is left behind on exit.
plaintext="$archive"
work=""
cleanup() { if [ -n "$work" ]; then rm -rf -- "$work"; fi; }
trap cleanup EXIT
if [ -n "$encryption" ]; then
    work="$(mktemp -d /var/tmp/3tview-restore.XXXXXX)"
    chmod 700 "$work"
    plaintext="$work/backup.tar.gz"
    if ! nova_backup_decrypt "$encryption" "$archive" "$plaintext"; then
        echo "Decryption failed. For age set NOVA_BACKUP_AGE_IDENTITY; for gpg use the keyring that owns the recipient." >&2
        exit 1
    fi
fi

if tar -tzf "$plaintext" | grep -Eq '(^/|(^|/)\.\.(/|$))'; then
    echo "Refusing archive with absolute or parent-traversal paths." >&2
    exit 1
fi
listing="$(tar -tzf "$plaintext" | awk -F/ 'NF>=2 {print $1"/"$2}' | sort -u)"
unexpected="$(printf '%s\n' "$listing" | grep -vE '^(etc/3tview-signaling|var/lib/3tview-signaling|etc|var)$' || true)"
if [ -n "$unexpected" ]; then
    echo "Refusing archive with unexpected paths:" >&2
    printf '%s\n' "$unexpected" >&2
    exit 1
fi

if [ "$assume_yes" != "--yes" ]; then
    echo "This replaces /etc/3tview-signaling and /var/lib/3tview-signaling and stops the service."
    read -r -p "Type RESTORE to continue: " answer
    if [ "$answer" != "RESTORE" ]; then
        echo "Aborted."
        exit 1
    fi
fi

backup_script="$(dirname "$0")/backup.sh"
if [ ! -x "$backup_script" ]; then
    backup_script=/usr/local/lib/nova/backup.sh
fi
if [ ! -x "$backup_script" ]; then
    echo "Cannot find backup.sh next to this script or in /usr/local/lib/nova." >&2
    exit 1
fi
"$backup_script" /var/backups/3tview-signaling-pre-restore
systemctl stop 3tview-signaling.service || true
tar -C / -xzf "$plaintext"
chown -R root:3tview-signaling /etc/3tview-signaling
chmod 640 /etc/3tview-signaling/server.json
chmod 640 /etc/3tview-signaling/signed-endpoint.json 2>/dev/null || true
chmod 600 /etc/3tview-signaling/3tview-signaling.env 2>/dev/null || true
chown -R 3tview-signaling:3tview-signaling /var/lib/3tview-signaling
chmod 700 /var/lib/3tview-signaling
systemctl start 3tview-signaling.service
sleep 2
if curl -fsS --max-time 5 http://127.0.0.1:8081/ready >/dev/null; then
    echo "Restore completed and /ready is healthy."
else
    echo "Restore completed but /ready is not healthy. Inspect journalctl -u 3tview-signaling." >&2
    exit 1
fi
