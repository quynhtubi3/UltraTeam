#!/usr/bin/env bash
# Shared at-rest encryption helper for signaling backups. Sourced, not executed.
# A public-key recipient lets the VPS write backups it cannot decrypt, so a VPS
# compromise does not expose the TURN secret or device records of older backups.
# Configure exactly one of:
#   NOVA_BACKUP_CRYPTO=age  NOVA_BACKUP_RECIPIENT=age1...
#   NOVA_BACKUP_CRYPTO=gpg  NOVA_BACKUP_RECIPIENT=backup@example.com
# or /etc/3tview-signaling/backup-recipient (root:root, mode 600) with one line:
#   <age|gpg> <recipient>
# Without a recipient, 3tview-backup.sh writes a plaintext archive and warns.

nova_backup_validate_recipient() {
    local kind="$1" recipient="$2" pattern
    case "$kind" in
        age) pattern='^age1[0-9a-z]{20,120}$' ;;
        gpg)
            case "$recipient" in -*) return 1 ;; esac
            pattern='^[A-Za-z0-9@._+-]{1,128}$'
            ;;
        *) return 1 ;;
    esac
    [[ "$recipient" =~ $pattern ]]
}

# Prints "<kind> <recipient>", or nothing when encryption is not configured.
# Returns non-zero for a malformed configuration so callers fail closed instead
# of silently writing plaintext.
nova_backup_crypto_spec() {
    local file="${NOVA_BACKUP_RECIPIENT_FILE:-/etc/3tview-signaling/backup-recipient}"
    local kind="${NOVA_BACKUP_CRYPTO:-}" recipient="${NOVA_BACKUP_RECIPIENT:-}" rest=""
    if [ -z "$kind" ] && [ -z "$recipient" ] && [ -r "$file" ]; then
        # read returns non-zero on a final line without a newline; the content is
        # still valid, so ignore the status and validate the fields instead.
        read -r kind recipient rest <"$file" || true
        if [ -n "$rest" ]; then
            echo "Backup recipient file must contain exactly: <age|gpg> <recipient>" >&2
            return 1
        fi
    fi
    if [ -z "$kind" ] && [ -z "$recipient" ]; then
        return 0
    fi
    if [ -z "$kind" ] || [ -z "$recipient" ]; then
        echo "Set both NOVA_BACKUP_CRYPTO and NOVA_BACKUP_RECIPIENT, or neither." >&2
        return 1
    fi
    if ! nova_backup_validate_recipient "$kind" "$recipient"; then
        echo "Invalid backup encryption recipient for '$kind'." >&2
        return 1
    fi
    printf '%s %s\n' "$kind" "$recipient"
}

nova_backup_suffix() {
    case "${1:-}" in
        "age "*) printf '%s\n' '.age' ;;
        "gpg "*) printf '%s\n' '.gpg' ;;
        "") printf '\n' ;;
        *) echo "Unknown backup encryption specification." >&2; return 1 ;;
    esac
}

# nova_backup_encrypt "<kind> <recipient>" <output>; reads plaintext on stdin.
nova_backup_encrypt() {
    local spec="$1" output="$2" kind="" recipient=""
    read -r kind recipient <<<"$spec"
    case "$kind" in
        age)
            command -v age >/dev/null 2>&1 || { echo "Install 'age' to encrypt backups." >&2; return 1; }
            age --encrypt --recipient "$recipient" --output "$output" || return 1
            ;;
        gpg)
            command -v gpg >/dev/null 2>&1 || { echo "Install 'gpg' to encrypt backups." >&2; return 1; }
            gpg --batch --yes --trust-model always --recipient "$recipient" --output "$output" --encrypt || return 1
            ;;
        *)
            echo "No backup encryption recipient configured." >&2
            return 1
            ;;
    esac
    # The caller creates the output under umask 077; the mode is only a best
    # effort so non-POSIX test hosts (Git Bash on Windows) can still run this.
    chmod 600 "$output" 2>/dev/null || true
}

# nova_backup_decrypt <age|gpg> <input> <output>
# age needs NOVA_BACKUP_AGE_IDENTITY; gpg honours NOVA_BACKUP_GPG_HOME.
nova_backup_decrypt() {
    local kind="$1" input="$2" output="$3"
    case "$kind" in
        age)
            command -v age >/dev/null 2>&1 || { echo "Install 'age' to decrypt backups." >&2; return 1; }
            if [ -z "${NOVA_BACKUP_AGE_IDENTITY:-}" ] || [ ! -r "$NOVA_BACKUP_AGE_IDENTITY" ]; then
                echo "Set NOVA_BACKUP_AGE_IDENTITY to the readable age identity file." >&2
                return 1
            fi
            age --decrypt --identity "$NOVA_BACKUP_AGE_IDENTITY" --output "$output" "$input" || return 1
            ;;
        gpg)
            command -v gpg >/dev/null 2>&1 || { echo "Install 'gpg' to decrypt backups." >&2; return 1; }
            GNUPGHOME="${NOVA_BACKUP_GPG_HOME:-$HOME/.gnupg}" gpg --batch --yes --decrypt --output "$output" "$input" || return 1
            ;;
        *)
            echo "Unsupported backup encryption kind: $kind" >&2
            return 1
            ;;
    esac
    chmod 600 "$output" 2>/dev/null || true
}
