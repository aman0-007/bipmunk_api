#!/usr/bin/env bash
set -euo pipefail

# Generates cryptographically strong mounted secret files for Docker/Kubernetes/Vault-style
# key-per-file loading (/run/secrets). Files are gitignored and mode 0600.

SECRETS_DIR="${1:-./secrets}"
mkdir -p "${SECRETS_DIR}"
chmod 700 "${SECRETS_DIR}"

write_secret() {
  local name="$1"
  local value="$2"
  local file="${SECRETS_DIR}/${name}"
  if [ -f "${file}" ]; then
    echo "Keeping existing secret: ${file}"
    return
  fi
  umask 077
  printf '%s' "${value}" > "${file}"
  chmod 600 "${file}"
  echo "Generated secret: ${file}"
}

write_secret "Jwt__Key" "$(openssl rand -base64 48)"
write_secret "Payment__WebhookSecret" "$(openssl rand -base64 48)"
write_secret "ExitPass__Secret" "$(openssl rand -base64 48)"
write_secret "postgres_password" "$(openssl rand -hex 24)"

echo "Done. Mount ${SECRETS_DIR} into /run/secrets or configure Docker/K8s/Vault secrets."
