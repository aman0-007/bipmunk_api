#!/usr/bin/env bash
# Writes .env for trying the API on your own computer: new secrets, and the pretend card switched on.
# For a server, use setup-vps.sh.
set -euo pipefail
cd "$(dirname "$0")/.."

[ ! -e .env ] || { echo ".env is already there. Delete it first if you want a new one." >&2; exit 1; }
command -v openssl > /dev/null || { echo "Install openssl first." >&2; exit 1; }

umask 077
new_env=.env.new
trap 'rm -f "$new_env"' EXIT
while IFS= read -r line; do
  case "$line" in
    [A-Z]*=replace-with-*) line="${line%%=*}=$(openssl rand -hex 24)" ;;
    PAYMENT_ENABLE_DUMMY_SIMULATOR=*) line=PAYMENT_ENABLE_DUMMY_SIMULATOR=true ;;
  esac
  printf '%s\n' "$line"
done < .env.example > "$new_env"
mv "$new_env" .env
echo "Wrote .env. The accounts for the store: grep SEED_ .env"
