#!/usr/bin/env bash
# Offline self-test for deploy/scripts/3tview-backup-crypto.sh.
# Generates a throwaway gpg key in a temporary keyring and proves the backup
# helper encrypts, decrypts and fails closed on tampering and bad recipients.
# It does not touch /etc, the service, or any real backup archive.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
lib="$root/deploy/scripts/3tview-backup-crypto.sh"
[ -r "$lib" ] || { echo "Missing $lib" >&2; exit 1; }
# shellcheck source=../deploy/scripts/3tview-backup-crypto.sh
. "$lib"

work="$(mktemp -d)"
cleanup() { rm -rf -- "$work"; }
trap cleanup EXIT

fail() { echo "FAIL: $*" >&2; exit 1; }
pass() { echo "PASS: $*"; }

unset NOVA_BACKUP_CRYPTO NOVA_BACKUP_RECIPIENT NOVA_BACKUP_AGE_IDENTITY NOVA_BACKUP_GPG_HOME || true
export NOVA_BACKUP_RECIPIENT_FILE="$work/no-recipient"

# 1. Unconfigured -> empty spec and no suffix (plaintext, caller warns).
[ -z "$(nova_backup_crypto_spec)" ] || fail "unconfigured spec must be empty"
[ -z "$(nova_backup_suffix '')" ] || fail "unconfigured suffix must be empty"
pass "unconfigured backup stays plaintext with an empty spec"

# 2. Malformed or option-like recipients fail closed.
for bad in "gpg" "text gpg key extra line" "ssh age1abc"; do
    printf '%s\n' "$bad" >"$work/recipient-bad"
    if NOVA_BACKUP_RECIPIENT_FILE="$work/recipient-bad" nova_backup_crypto_spec >/dev/null 2>&1; then
        fail "malformed recipient accepted: $bad"
    fi
done
if NOVA_BACKUP_CRYPTO=gpg NOVA_BACKUP_RECIPIENT='-oops' nova_backup_crypto_spec >/dev/null 2>&1; then
    fail "option-like gpg recipient accepted"
fi
if NOVA_BACKUP_CRYPTO=age NOVA_BACKUP_RECIPIENT='gpg-key-id' nova_backup_crypto_spec >/dev/null 2>&1; then
    fail "invalid age recipient accepted"
fi
pass "malformed recipients are rejected"

command -v gpg >/dev/null 2>&1 || { echo "SKIP: gpg not installed; round trip not tested" >&2; exit 0; }

export GNUPGHOME="$work/gnupg"
umask 077
mkdir -p "$GNUPGHOME"
chmod 700 "$GNUPGHOME" 2>/dev/null || true
gpg --batch --passphrase '' --quick-generate-key \
    'ThreeTView Backup Test <backup-test@example.invalid>' rsa2048 encr 1d >/dev/null 2>&1
fingerprint="$(gpg --batch --with-colons --list-keys | awk -F: '/^fpr:/{print $10; exit}')"
[ -n "$fingerprint" ] || fail "could not create a test key"

mkdir -p "$work/etc/3tview-signaling"
printf 'turn-secret-fixture\n' >"$work/etc/3tview-signaling/server.json"
tar -czf "$work/plain.tar.gz" -C "$work" etc

export NOVA_BACKUP_CRYPTO=gpg
export NOVA_BACKUP_RECIPIENT="$fingerprint"
[ "$(nova_backup_crypto_spec)" = "gpg $fingerprint" ] || fail "env recipient spec mismatch"
[ "$(nova_backup_suffix "gpg $fingerprint")" = ".gpg" ] || fail "gpg suffix mismatch"

# 3. Encrypt: ciphertext must not contain the plaintext secret.
nova_backup_encrypt "gpg $fingerprint" "$work/archive.tar.gz.gpg" <"$work/plain.tar.gz"
[ -s "$work/archive.tar.gz.gpg" ] || fail "encrypted archive is empty"
if grep -a -q 'turn-secret-fixture' "$work/archive.tar.gz.gpg"; then
    fail "ciphertext leaked plaintext"
fi
pass "gpg encryption produces ciphertext without plaintext"

# 4. Decrypt round trip with the private key in the temporary keyring.
export NOVA_BACKUP_GPG_HOME="$GNUPGHOME"
nova_backup_decrypt gpg "$work/archive.tar.gz.gpg" "$work/decrypted.tar.gz"
cmp -s "$work/plain.tar.gz" "$work/decrypted.tar.gz" || fail "round trip mismatch"
pass "gpg round trip restores identical bytes"

# 5. Corrupted ciphertext must fail authenticated decryption. gpg tolerates
# trailing garbage and some truncation, so overwrite bytes inside the stream.
size="$(wc -c <"$work/archive.tar.gz.gpg")"
offset=$((size * 6 / 10))
head -c "$offset" "$work/archive.tar.gz.gpg" >"$work/tampered.tar.gz.gpg"
printf '\377%.0s' {1..16} >>"$work/tampered.tar.gz.gpg"
tail -c +$((offset + 17)) "$work/archive.tar.gz.gpg" >>"$work/tampered.tar.gz.gpg"
if nova_backup_decrypt gpg "$work/tampered.tar.gz.gpg" "$work/tampered-out.tar.gz" >/dev/null 2>&1; then
    fail "tampered ciphertext decrypted"
fi
pass "tampered ciphertext is rejected"

# 6. Recipient file is honoured and trailing fields are rejected.
printf 'gpg %s\n' "$fingerprint" >"$work/recipient"
unset NOVA_BACKUP_CRYPTO NOVA_BACKUP_RECIPIENT
[ "$(NOVA_BACKUP_RECIPIENT_FILE="$work/recipient" nova_backup_crypto_spec)" = "gpg $fingerprint" ] \
    || fail "recipient file not honoured"
printf 'gpg %s extra\n' "$fingerprint" >"$work/recipient-extra"
if NOVA_BACKUP_RECIPIENT_FILE="$work/recipient-extra" nova_backup_crypto_spec >/dev/null 2>&1; then
    fail "recipient file with extra fields accepted"
fi
pass "recipient file parsing is strict"

echo "Backup encryption self-test passed (gpg only; age not exercised)."
