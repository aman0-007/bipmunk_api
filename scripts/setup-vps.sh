#!/usr/bin/env bash
# Puts the API on a server: writes .env with new secrets, starts everything and fills the store.
#
#   ./scripts/setup-vps.sh api.example.com you@example.com
#
# The name must already point at the server. The email becomes the admin of the store.
# Running it again keeps .env and the data, so it is also how to update after a "git pull".
set -euo pipefail
cd "$(dirname "$0")/.."

domain="${1:-}"
admin_email="${2:-}"
website="${WEBSITE_URL:-https://aman0-007.github.io/bipmunk}"

stop() { echo "$*" >&2; exit 1; }
for tool in docker openssl curl ss ip; do
  command -v "$tool" > /dev/null || stop "Install $tool first."
done
docker compose version > /dev/null 2>&1 || stop "Install the Docker Compose plugin first."
docker info > /dev/null 2>&1 || stop "Docker is not running, or this user may not use it. Try again with sudo."

in_use() { [ -n "$(ss -Hltn "sport = :$1")" ]; }
setting() { sed -n "s/^$1=//p" .env | tail -n 1; }
write() { sed -i "s|^$1=.*|$1=$2|" "$new_env"; }

if [ -f .env ]; then
  echo "Using the settings that are already in .env"
else
  [[ "$domain" == *.* && "$admin_email" == *@*.* ]] ||
    stop "Usage: ./scripts/setup-vps.sh api.example.com you@example.com"

  port=5110
  while in_use "$port"; do port=$((port + 1)); done
  network=28
  while ip route | grep -qE "(^| )172\.$network\."; do network=$((network + 1)); done
  [ "$network" -le 31 ] || stop "No free Docker network left between 172.28 and 172.31."

  umask 077
  new_env=.env.new
  cp .env.example "$new_env"
  write POSTGRES_PASSWORD "$(openssl rand -hex 24)"
  write JWT_KEY "$(openssl rand -hex 32)"
  write PAYMENT_WEBHOOK_SECRET "$(openssl rand -hex 32)"
  write EXIT_PASS_SECRET "$(openssl rand -hex 32)"
  write PAYMENT_ENABLE_DUMMY_SIMULATOR true
  write DOMAIN "$domain"
  write ALLOWED_HOSTS "$domain;localhost;127.0.0.1;api"
  write API_PORT "$port"
  write EDGE_NETWORK "172.$network.0"
  write WEBSITE_URL "$website"
  write FRONTEND_ORIGIN "$(sed -E 's|(https?://[^/]+).*|\1|' <<< "$website")"
  write SEED_ADMIN_EMAIL "$admin_email"
  write SEED_ADMIN_PASSWORD "$(openssl rand -hex 10)"
  write SEED_SHOPPER_EMAIL shopper@example.com
  write SEED_SHOPPER_PASSWORD "$(openssl rand -hex 10)"
  # With the ports free, the API brings its own HTTPS. Otherwise it goes behind what is already there.
  if ! in_use 80 && ! in_use 443; then
    printf '\n# HTTPS by Caddy, from this project\nCOMPOSE_PROFILES=tls\n' >> "$new_env"
  fi
  mv "$new_env" .env
  echo "Wrote .env with new secrets"
fi

domain=$(setting DOMAIN)
port=$(setting API_PORT)

echo "Building and starting. The first time takes a few minutes."
docker compose up -d --build

printf 'Waiting for the API'
for _ in $(seq 60); do
  curl -fs -o /dev/null "http://127.0.0.1:$port/health/ready" && ready=yes && break
  printf '.'
  sleep 2
done
echo
[ -n "${ready:-}" ] || stop "The API did not start. Look at: docker compose logs api"

# "up" does not build the seeder, and an old one would only know the old products.
docker compose --profile seed run --rm --build seeder 2>&1 | grep -oE "Added [0-9]+ products" ||
  stop "Filling the store failed. Look at: docker compose --profile seed run --rm --build seeder"

echo
echo "The API runs on this server. The accounts for the store are in .env: grep SEED_ .env"
if [ "$(setting COMPOSE_PROFILES)" = tls ]; then
  echo "Now open https://$domain/health"
elif curl -fs -o /dev/null --max-time 10 "https://$domain/health"; then
  echo "It answers at https://$domain/health, so everything is done."
else
  echo
  echo "Ports 80 and 443 belong to something else here, so one step is left: send $domain to the API."
  echo "What uses the ports:"
  ss -Hltnp 'sport = :443 or sport = :80' | grep -oE '\(\("[^"]+"' | tr -d '("' | sort -u | sed 's/^/  /'
  docker ps --filter publish=443 --filter publish=80 --format '  Docker container {{.Names}} ({{.Image}})'
  cat << END

nginx on the server: put this in /etc/nginx/sites-enabled/bipmunk-api

  server {
      server_name $domain;
      location / {
          proxy_pass http://127.0.0.1:$port;
          proxy_set_header Host \$host;
          proxy_set_header X-Forwarded-For \$remote_addr;
          proxy_set_header X-Forwarded-Proto \$scheme;
      }
  }

  then run: sudo nginx -t && sudo systemctl reload nginx && sudo certbot --nginx -d $domain

Caddy on the server: add this to /etc/caddy/Caddyfile

  $domain {
      reverse_proxy 127.0.0.1:$port
  }

  then run: sudo systemctl reload caddy

A proxy in Docker can not reach 127.0.0.1 of the server. Connect it to this project's network:

  docker network connect scanandgo_edge NAME_OF_ITS_CONTAINER

  and send $domain to http://bipmunk-api:8080
END
fi
