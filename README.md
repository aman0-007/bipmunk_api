# ScanAndGo API

Clean Architecture backend API (.NET 10, Dapper, PostgreSQL) for the Scan & Go retail checkout system.

## Architecture

- `src/ScanAndGo.Domain` — Pure entities and domain constants (`Roles`, `OrderStatuses`).
- `src/ScanAndGo.Application` — Services (`AuthService`, `ProductService`, `OrderService`, `PaymentService`), DTOs, validation, typed exceptions, and abstractions.
- `src/ScanAndGo.Infrastructure` — `NpgsqlDataSource` connection factory, atomic PostgreSQL repositories, versioned transactional migrations (`db001`, `db002`), seeder, BCrypt password hasher, `JsonWebTokenHandler` JWT service, HMAC-SHA256 webhook verifier, and `IMemoryCache` product cache.
- `src/ScanAndGo.API` — Thin REST controllers, RFC 7807 global exception handler, trusted-proxy forwarded headers, rate limiting, security headers, health checks, and DI wiring.
- `src/ScanAndGo.Migrator` — CLI for database migrations (`up` / `down`) and seeding (`seed`).
- `tests/ScanAndGo.Tests` — xUnit unit tests.

## Quick Start with Docker Compose

1. Ensure `.env` exists with strong values (`.env` is gitignored — never commit it):
   ```bash
   cp .env.example .env
   ```
2. Start PostgreSQL, run migrations (`db001`, `db002`), and launch the API:
   ```bash
   docker compose up -d --build
   ```
3. *(Optional)* Seed sample products and accounts:
   ```bash
   docker compose --profile seed run --rm seeder
   ```
4. Check readiness:
   ```bash
   curl http://127.0.0.1:5110/health/ready
   ```

## Payment Verification Flow

1. Authenticated shopper creates an order (`POST /api/orders`) — initial status is `Pending`.
2. Shopper creates/fetches a payment reference (`POST /api/orders/{orderId}/payment-intent`).
3. Payment provider calls `POST /api/payments/webhook` with headers:
   - `X-Payment-Timestamp`: Unix epoch seconds (must be within `Payment:WebhookToleranceSeconds`, default `300s`).
   - `X-Payment-Signature`: `sha256=<hex>` HMAC-SHA256 of `<timestamp>.<rawBody>` using `Payment:WebhookSecret`.
4. Events:
   - `payment.succeeded`: verifies amount/currency and atomically transitions order `Pending` → `Completed` with `PaidAt`.
   - `payment.failed` / `payment.cancelled`: atomically transitions `Pending` → `Cancelled` and restores product stock (with post-commit cache invalidation).

## Attaching the Frontend

The frontend lives in the separate repository [`aman0-007/swiftscan`](https://github.com/aman0-007/swiftscan).
1. Copy `docker/frontend.Dockerfile.example` into your local `swiftscan` checkout as `Dockerfile`.
2. Set `FRONTEND_BUILD_CONTEXT` in `.env` (default: `../swiftscan`).
3. Launch with:
   ```bash
   docker compose --profile frontend up -d --build
   ```
*(Note: the frontend's mock `server.ts` currently uses legacy routes like `/api/Orders/checkout`, `/api/Orders/my-orders`, and `token`; update its API client to use `POST /api/orders`, `GET /api/orders`, `accessToken`, and `PagedResult` responses when connecting to this backend.)*

### Optional Reverse Proxy

```bash
docker compose --profile proxy up -d
```

The proxy runs on the fixed `172.28.0.0/16` `edge` network (`172.28.0.10`), which the API trusts via `TRUSTED_PROXY_CIDR`.

## Local Development & Tests

```bash
dotnet test ScanAndGo.slnx
```

Required configuration via environment variables or `dotnet user-secrets`:
- `ConnectionStrings__DefaultConnection`
- `Jwt__Key` (min 32 UTF-8 bytes)
- `Payment__WebhookSecret` (min 32 UTF-8 bytes for webhook verification)
- `AllowedHosts`
- `Cors__AllowedOrigins__0`
- `ForwardedHeaders__KnownNetworks__0` / `ForwardedHeaders__KnownProxies__0` (when behind a proxy)
- `Seed__AdminPassword` / `Seed__ShopperPassword` (when running `seed`)
