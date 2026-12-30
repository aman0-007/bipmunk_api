#!/usr/bin/env bash
set -euo pipefail

# Automated compressed PostgreSQL backup script for ScanAndGo Docker Compose deployments.
# Example cron entry (daily at 02:30 UTC, keep 14 days):
#   30 2 * * * /path/to/swiftscan_api/scripts/backup-postgres.sh /var/backups/scanandgo 14

BACKUP_DIR="${1:-./backups}"
RETENTION_DAYS="${2:-14}"

if ! [[ "${RETENTION_DAYS}" =~ ^[0-9]+$ ]]; then
  echo "Error: RETENTION_DAYS must be a non-negative integer." >&2
  exit 1
fi

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_DIR="$(cd "${SCRIPT_DIR}/.." && pwd)"

read_env_var() {
  local key="$1"
  local env_file="${REPO_DIR}/.env"
  if [ -f "${env_file}" ]; then
    grep -E "^${key}=" "${env_file}" | tail -n 1 | cut -d= -f2- || true
  fi
}

POSTGRES_USER="${POSTGRES_USER:-$(read_env_var POSTGRES_USER)}"
POSTGRES_DB="${POSTGRES_DB:-$(read_env_var POSTGRES_DB)}"
POSTGRES_USER="${POSTGRES_USER:-scango}"
POSTGRES_DB="${POSTGRES_DB:-scanandgo}"

TIMESTAMP="$(date -u +%Y%m%dT%H%M%SZ)"
BACKUP_FILE="${BACKUP_DIR}/${POSTGRES_DB}_${TIMESTAMP}.sql.gz"
TMP_FILE="${BACKUP_FILE}.tmp"

umask 077
mkdir -p "${BACKUP_DIR}"
chmod 700 "${BACKUP_DIR}"

cleanup() {
  rm -f "${TMP_FILE}"
}
trap cleanup EXIT

echo "Creating backup: ${BACKUP_FILE}"
docker compose --project-directory "${REPO_DIR}" exec -T postgres pg_dump -U "${POSTGRES_USER}" -d "${POSTGRES_DB}" --clean --if-exists | gzip -9 > "${TMP_FILE}"
mv "${TMP_FILE}" "${BACKUP_FILE}"
chmod 600 "${BACKUP_FILE}"

echo "Pruning backups older than ${RETENTION_DAYS} days..."
find "${BACKUP_DIR}" -type f -name "${POSTGRES_DB}_*.sql.gz" -mtime +"${RETENTION_DAYS}" -delete

echo "Backup completed successfully: ${BACKUP_FILE}"
