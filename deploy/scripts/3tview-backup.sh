#!/usr/bin/env bash
# Back up ThreeTView signaling state and configuration. Run as root on the VPS.
# The archive contains the device directory (hashes/PBKDF2 records) and
# /etc/3tview-signaling/server.json, which includes the TURN shared secret.
# Configure a public-key recipient (see 3tview-backup-crypto.sh) so the archive is
# encrypted before it reaches disk; otherwise a plaintext archive is written and
# this script warns. Never copy backups into Git.
set -euo pipefail

if [ "$(id -u)" -ne 0 ]; then
    echo "Run as root (the state directory and server.json are not readable by normal users)." >&2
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

destination="${1:-/var/backups/3tview-signaling}"
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
umask 077
install -d -m 0700 "$destination"

spec="$(nova_backup_crypto_spec)" || exit 1
suffix="$(nova_backup_suffix "$spec")" || exit 1
archive="$destination/3tview-signaling-$stamp.tar.gz$suffix"
partial="$archive.partial"
trap 'rm -f -- "$partial"' EXIT

if [ -n "$spec" ]; then
    tar -C / -czf - etc/3tview-signaling var/lib/3tview-signaling | nova_backup_encrypt "$spec" "$partial"
    mv -- "$partial" "$archive"
else
    echo "WARNING: no backup encryption recipient configured; the archive contains the TURN secret in plaintext." >&2
    echo "         Create /etc/3tview-signaling/backup-recipient with 'age <public-key>' or 'gpg <key-id>'." >&2
    tar -C / -czf "$archive" etc/3tview-signaling var/lib/3tview-signaling
fi

sha256sum "$archive" >"$archive.sha256"

# Retain the 14 newest archives and remove their checksum files together.
while IFS= read -r old; do
    rm -f -- "$old" "$old.sha256"
done < <(find "$destination" -maxdepth 1 -type f \( -name '3tview-signaling-*.tar.gz' \
    -o -name '3tview-signaling-*.tar.gz.age' -o -name '3tview-signaling-*.tar.gz.gpg' \) -printf '%T@ %p\n' \
    | sort -nr | tail -n +15 | cut -d' ' -f2-)

echo "Wrote $archive"
echo "Checksum: $archive.sha256"
if [ -n "$spec" ]; then
    echo "Archive is encrypted ($(printf '%s' "$spec" | cut -d' ' -f1)); keep the private key offline."
else
    echo "Archive is NOT encrypted. Store it encrypted at rest/offsite; do not commit it."
fi
