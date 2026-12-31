<p align="center">
  <img src="docs/social-preview.png" alt="bipmunk api. The store behind the app. Bip the chipmunk holds a board with four requests and their answers." width="100%">
</p>

# bipmunk API

The API behind [bipmunk](https://github.com/aman0-007/bipmunk). [Read the API reference](https://aman0-007.github.io/bipmunk_api/).

Clean Architecture backend API (.NET 10, Dapper, PostgreSQL, Redis) for the Scan & Go retail checkout system.

## Key Features
- **Auth & Sessions**: JWT (short-lived, `TokenVersion`-revoked), opaque rotating **refresh tokens** with family reuse detection, `logout` / `logout-all`, **forgot/reset password**, **change password**, and per-account **lockout** (`423 Locked`).
- **Checkout & Payments**: Atomic `FOR UPDATE` checkout, `UNNEST` batching, configurable tax, `Idempotency-Key`, **Stripe/Razorpay-style dummy gateway** (`DummyPaymentGatewayClient`), HMAC-SHA256 webhooks with `EventId` deduplication, gated simulator (`/api/v1/payments/dummy/simulate`), and Admin **refunds** with optional stock restoration.
- **Password Reset Emails**: Sent over SMTP in the background, with a link to the website and a code for the app. Set the `EMAIL_*` values and `WEBSITE_URL` in `.env`.
- **Product pictures**: `GET /api/v1/product-pictures?name=…&category=…` draws an SVG from the words, without sign-in, so every product has a picture and none are stored. The letters come from the font Onest ([SIL Open Font License](src/ScanAndGo.Application/Pictures/Onest-OFL.txt)).
- **Roles**: `Shopper` (the only role that can place orders), `Staff` (may verify exit passes) and `Admin`. An admin promotes a registered user with `PUT /api/v1/admin/users/role`.
- **Data Retention**: `DataRetentionService` deletes long-expired tokens and old webhook event IDs hourly (`DataRetention` settings). Orders and audit logs are kept.
- **Abandoned-Order Expiry**: Background worker (`ExpiredOrderCleanupService`) using `FOR UPDATE SKIP LOCKED` to cancel unpaid `Pending` orders and restore stock safely across replicas.
- **Scan & Go Ops**: Single-use signed exit passes, shown as a QR code or sent by sound with [Noctule](https://github.com/aman0-007/noctule) (daily keys derived from `EXIT_PASS_SECRET`), product search/category/store filtering, soft delete, multi-store `Stores` schema with per-store barcodes, immutable `AuditLogs`, GDPR account anonymization (`DELETE /api/v1/users/me`).
- **Scale & Observability**: **Redis-backed atomic Lua rate limiting**, distributed caching & session revocation (graceful in-memory fallback), `X-Correlation-ID`, JSON structured logging, OpenTelemetry tracing/metrics (OTLP), Swagger/OpenAPI `10.3.1` (Development only), and GitHub Actions CI.
- **TLS & Secret Manager**: Optional Caddy automatic HTTPS (`--profile tls`), `/run/secrets` key-per-file secret loading (Docker/Kubernetes/Vault CSI compatible), and `scripts/generate-secrets.sh`.

## Quick Start with Docker Compose

```bash
cp .env.example .env                # fill in secrets (or run ./scripts/generate-secrets.sh for /run/secrets)
docker compose up -d --build        # Postgres + migrations (db001–db007) + API
docker compose --profile seed run --rm seeder
```

**Running more than one API instance:** enable Redis. Without it each instance counts rate limits separately, and a session revoked on one instance can stay usable on another for up to 30 seconds.

The seeder adds an admin, a shopper and 229 products of an Indian grocery store
([`products.csv`](src/ScanAndGo.Infrastructure/Data/Seed/products.csv)). Packaged goods have the barcode of the real
pack, so you can scan what is in your kitchen, or [this page of barcodes](https://aman0-007.github.io/bipmunk_api/test-barcodes.html).
Prices are rough guesses. Products that already exist are left alone.

Optional profiles:
- `--profile redis` — Redis 7 for distributed cache, session revocation & atomic rate limiting (set `REDIS_CONNECTION_STRING=redis:6379`).
- `--profile tls` — Caddy 2 automatic HTTPS/Let's Encrypt terminator (set `DOMAIN`, update `ALLOWED_HOSTS` to include `${DOMAIN}`, and set `FRONTEND_ORIGIN`).
- `--profile proxy` — Unprivileged Nginx reverse proxy (on the `EDGE_NETWORK`, which the API trusts).
- `--profile frontend` — Attaches sibling [`aman0-007/bipmunk`](https://github.com/aman0-007/bipmunk) repo (`FRONTEND_BUILD_CONTEXT=../bipmunk/website`).

## On a Server

You need a server with Docker, and a name such as `api.example.com` that points at it.

```bash
git clone https://github.com/aman0-007/bipmunk_api.git && cd bipmunk_api
sudo ./scripts/setup-vps.sh api.example.com you@example.com
```

The script writes `.env` with new secrets, starts everything and fills the store. If ports 80 and 443 are free, HTTPS
comes with it. If another web server uses them, the script says what to add there. The email becomes the admin, with the
password in `.env`.

- **Payments** use a pretend card (`PAYMENT_ENABLE_DUMMY_SIMULATOR=true`), so nobody is charged. All amounts are in rupees.
- **Update:** `git pull`, then run the script again without a name or email. It keeps your settings and data.
- **Backup:** `scripts/backup-postgres.sh`. Keep a copy of `.env` too.
- **Password reset** needs the `EMAIL_*` settings in `.env`. Run `docker compose up -d` after a change.

## Local Development & CI Tests

```bash
dotnet build ScanAndGo.slnx -c Release -warnaserror
dotnet test ScanAndGo.slnx -c Release
```

Set `TEST_POSTGRES_CONNECTION` (done automatically in `.github/workflows/ci.yml` with `postgres:17-alpine`) to run `PostgresIntegrationTests` against a live database.

## API Documentation (Swagger UI / GitHub Pages)

Static OpenAPI `3.0.4` documentation is checked into [`docs/`](docs/) and served via GitHub Pages at <https://aman0-007.github.io/bipmunk_api/> (Swagger remains disabled in production containers).

To regenerate `docs/openapi.json` after changing endpoints or DTOs:

```bash
dotnet build src/ScanAndGo.API/ScanAndGo.API.csproj -c Release -warnaserror
(
  ASPNETCORE_ENVIRONMENT=Development \
  ASPNETCORE_URLS=http://127.0.0.1:5099 \
  HttpsRedirection__Enabled=false \
  OrderExpiry__Enabled=false \
  ConnectionStrings__DefaultConnection="Host=127.0.0.1;Database=docs_export_only;Username=none;Password=none" \
  Jwt__Key="docs_export_dummy_key_not_a_real_secret_0123456789" \
  Jwt__Issuer="ScanAndGoApi" \
  Jwt__Audience="ScanAndGoApp" \
  dotnet src/ScanAndGo.API/bin/Release/net10.0/ScanAndGo.API.dll &
  PID=$!
  trap 'kill $PID 2>/dev/null || true; wait $PID 2>/dev/null || true' EXIT
  for i in $(seq 1 30); do
    curl -sf http://127.0.0.1:5099/swagger/v1/swagger.json -o docs/openapi.json && break
    sleep 0.5
  done
)
```


## Licence

[MIT](LICENSE). Free to use, also in products that you sell. The name bipmunk, the logo and the chipmunk are
[not part of it](https://github.com/aman0-007/bipmunk/blob/main/NOTICE.md).

Barcodes and names of packaged goods in `products.csv` come from [Open Food Facts](https://world.openfoodfacts.org), Open
Beauty Facts and Open Products Facts, and that file is under the
[Open Database Licence](https://opendatacommons.org/licenses/odbl/1-0/). Brand names belong to their owners.
