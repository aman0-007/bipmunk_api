# ScanAndGo API

Clean Architecture backend API (.NET 10, Dapper, PostgreSQL, Redis) for the Scan & Go retail checkout system.

## Key Features
- **Auth & Sessions**: JWT (short-lived, `TokenVersion`-revoked), opaque rotating **refresh tokens** with family reuse detection, `logout` / `logout-all`, **forgot/reset password**, **change password**, and per-account **lockout** (`423 Locked`).
- **Checkout & Payments**: Atomic `FOR UPDATE` checkout, `UNNEST` batching, configurable tax, `Idempotency-Key`, **Stripe/Razorpay-style dummy gateway** (`DummyPaymentGatewayClient`), HMAC-SHA256 webhooks with `EventId` deduplication, gated simulator (`/api/v1/payments/dummy/simulate`), and Admin **refunds** with optional stock restoration.
- **Abandoned-Order Expiry**: Background worker (`ExpiredOrderCleanupService`) using `FOR UPDATE SKIP LOCKED` to cancel unpaid `Pending` orders and restore stock safely across replicas.
- **Scan & Go Ops**: Single-use signed Exit QR passes, product search/category/store filtering, soft delete, multi-store `Stores` schema, immutable `AuditLogs`, GDPR account anonymization (`DELETE /api/v1/users/me`).
- **Scale & Observability**: **Redis-backed atomic Lua rate limiting**, distributed caching & session revocation (graceful in-memory fallback), `X-Correlation-ID`, JSON structured logging, OpenTelemetry tracing/metrics (OTLP), Swagger/OpenAPI `10.3.1` (Development only), and GitHub Actions CI.
- **TLS & Secret Manager**: Optional Caddy automatic HTTPS (`--profile tls`), `/run/secrets` key-per-file secret loading (Docker/Kubernetes/Vault CSI compatible), and `scripts/generate-secrets.sh`.

## Quick Start with Docker Compose

```bash
cp .env.example .env                # fill in secrets (or run ./scripts/generate-secrets.sh for /run/secrets)
docker compose up -d --build        # Postgres + migrations (db001–db004) + API
docker compose --profile seed run --rm seeder
```

Optional profiles:
- `--profile redis` — Redis 7 for distributed cache, session revocation & atomic rate limiting (set `REDIS_CONNECTION_STRING=redis:6379`).
- `--profile tls` — Caddy 2 automatic HTTPS/Let's Encrypt terminator (set `DOMAIN`).
- `--profile proxy` — Unprivileged Nginx reverse proxy (`172.28.0.10`, trusted via `TRUSTED_PROXY_CIDR`).
- `--profile frontend` — Attaches sibling [`aman0-007/swiftscan`](https://github.com/aman0-007/swiftscan) repo (`FRONTEND_BUILD_CONTEXT=../swiftscan`).

## Local Development & CI Tests

```bash
dotnet build ScanAndGo.slnx -c Release -warnaserror
dotnet test ScanAndGo.slnx -c Release
```

Set `TEST_POSTGRES_CONNECTION` (done automatically in `.github/workflows/ci.yml` with `postgres:17-alpine`) to run `PostgresIntegrationTests` against a live database.
