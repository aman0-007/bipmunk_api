#!/usr/bin/env bash
set -euo pipefail

# Automated compressed PostgreSQL backup script for ScanAndGo Docker Compose deployments.
# Example cron entry (daily at 02:30 UTC, keep 14 days):
#   30 2 * * * /path/to/swiftscan_api/scripts/backup-postgres.sh /var/backups/scanandgo 14

BACKUP_DIR="${1:-./backups}"
RETENTION_DAYS="${2:-14}"
POSTGRES_USER="${POSTGRES_USER:-scango}"
POSTGRES_DB="${POSTGRES_DB:-scanandgo}"
TIMESTAMP="$(date -u +%Y%m%dT%H%M%SZ)"
BACKUP_FILE="${BACKUP_DIR}/${POSTGRES_DB}_${TIMESTAMP}.sql.gz"

mkdir -p "${BACKUP_DIR}"
chmod 700 "${BACKUP_DIR}"

echo "Creating backup: ${BACKUP_FILE}"
docker compose exec -T postgres pg_dump -U "${POSTGRES_USER}" -d "${POSTGRES_DB}" --clean --if-exists | gzip -9 > "${BACKUP_FILE}"
chmod 600 "${BACKUP_FILE}"

echo "Pruning backups older than ${RETENTION_DAYS} days..."
find "${BACKUP_DIR}" -type f -name "${POSTGRES_DB}_*.sql.gz" -mtime +"${RETENTION_DAYS}" -delete

echo "Backup completed successfully: ${BACKUP_FILE}"
