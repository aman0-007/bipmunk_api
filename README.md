<p align="center">
  <img src="docs/social-preview.png" alt="bipmunk api. The store behind the app. Bip the chipmunk holds a board with four requests and their answers." width="100%">
</p>

<p align="center">
  <strong>The store behind the app.</strong><br>
  Products, orders, payments, exit passes and the store admin for <a href="https://github.com/aman0-007/bipmunk">bipmunk</a>.
</p>

<p align="center">
  <a href="https://github.com/aman0-007/bipmunk_api/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/aman0-007/bipmunk_api/ci.yml?branch=main&style=flat-square&label=tests" alt="Test status"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/licence-MIT-c6e04f?style=flat-square" alt="MIT licence"></a>
  <a href="https://github.com/aman0-007/bipmunk_api/stargazers"><img src="https://img.shields.io/github/stars/aman0-007/bipmunk_api?style=flat-square&color=d96a33" alt="GitHub stars"></a>
  <a href="https://github.com/aman0-007/bipmunk_api/issues"><img src="https://img.shields.io/github/issues/aman0-007/bipmunk_api?style=flat-square&color=8a5636" alt="Open issues"></a>
  <a href="https://github.com/aman0-007/bipmunk_api/commits/main"><img src="https://img.shields.io/github/last-commit/aman0-007/bipmunk_api?style=flat-square&color=231a15" alt="Last commit"></a>
</p>

<p align="center">
  <a href="https://dotnet.microsoft.com"><img src="https://img.shields.io/badge/.NET-10-512bd4?style=flat-square&logo=dotnet&logoColor=white" alt=".NET 10"></a>
  <a href="https://www.postgresql.org"><img src="https://img.shields.io/badge/PostgreSQL-17-4169e1?style=flat-square&logo=postgresql&logoColor=white" alt="PostgreSQL 17"></a>
  <a href="https://redis.io"><img src="https://img.shields.io/badge/Redis-7%2C_optional-ff4438?style=flat-square&logo=redis&logoColor=white" alt="Redis 7, optional"></a>
  <a href="https://github.com/DapperLib/Dapper"><img src="https://img.shields.io/badge/Dapper-2.1-8a5636?style=flat-square" alt="Dapper 2.1"></a>
  <a href="docker-compose.yml"><img src="https://img.shields.io/badge/Docker-Compose-2496ed?style=flat-square&logo=docker&logoColor=white" alt="Docker Compose"></a>
  <a href="docs/openapi.json"><img src="https://img.shields.io/badge/OpenAPI-3.0-6ba539?style=flat-square&logo=openapiinitiative&logoColor=white" alt="OpenAPI 3.0"></a>
  <a href="https://github.com/aman0-007/bipmunk"><img src="https://img.shields.io/badge/app-Flutter-02569b?style=flat-square&logo=flutter&logoColor=white" alt="App: Flutter"></a>
</p>

<p align="center">
  <a href="https://aman0-007.github.io/bipmunk_api/"><strong>📖 API reference</strong></a>
  &nbsp;·&nbsp;
  <a href="#try-it"><strong>🛠️ Try it</strong></a>
  &nbsp;·&nbsp;
  <a href="#on-a-server"><strong>☁️ On a server</strong></a>
  &nbsp;·&nbsp;
  <a href="https://github.com/aman0-007/bipmunk"><strong>📱 The app</strong></a>
  &nbsp;·&nbsp;
  <a href="https://github.com/aman0-007/bipmunk_api/issues/new"><strong>🐞 Report a bug</strong></a>
</p>

## Contents

[What it does](#what-it-does) · [How a visit goes](#how-a-visit-goes) · [Try it](#try-it) · [On a server](#on-a-server) · [Settings](#settings) · [Requests](#requests) · [Safety](#safety) · [Development](#development) · [Project layout](#project-layout) · [Good to know](#good-to-know) · [Licence](#licence)

## What it does

- **Products** with barcodes, prices and stock, for one store or several
- **Orders** that take their products from stock, and give them back if nobody pays
- **Payments** with signed reports from the payment provider, and refunds. A pretend provider is built in
- **Exit passes** that work once, as a QR code or sent by sound with [noctule](https://github.com/aman0-007/noctule)
- **Product pictures** drawn from the name and category, so no image files are needed
- **Accounts** for shoppers, staff and admins, with password reset by email
- **Admin:** orders, refunds, roles and a list of who did what

## How a visit goes

```mermaid
sequenceDiagram
  participant S as Shopper's phone
  participant A as bipmunk API
  participant P as Payment provider
  participant D as Door phone
  S->>A: Scan a barcode
  A-->>S: Name and price
  S->>A: Place the order
  Note over A: Takes the products from stock
  S->>P: Pay
  P->>A: Paid (signed)
  S->>A: Get an exit pass
  S->>D: Show the QR code, or sing it
  D->>A: May this one leave?
  A-->>D: Yes, but only once
```

An order that is not paid within 15 minutes is cancelled, and its products go back in stock.

## Try it

You need [Docker](https://docs.docker.com/get-started/get-docker/).

```sh
git clone https://github.com/aman0-007/bipmunk_api.git
cd bipmunk_api
./scripts/new-env.sh                                     # writes .env with new secrets
docker compose up -d --build                             # the database, its tables and the API
docker compose --profile seed run --rm --build seeder    # fills the store
```

It runs on `http://localhost:5110`. Open <http://localhost:5110/health/ready>: it says `Healthy`.

The store now has an admin, a shopper and 311 products of an Indian grocery store. See the accounts with
`grep SEED_ .env`. Packaged goods have the barcode of the real pack, so scan what is in your kitchen, or
[this page of barcodes](https://aman0-007.github.io/bipmunk_api/test-barcodes.html).

Next, [run the app](https://github.com/aman0-007/bipmunk#get-started).

<details>
<summary><strong>Use it without the app</strong></summary>
<br>

```sh
# Sign in, and copy the accessToken from the answer
curl -X POST http://localhost:5110/api/v1/auth/login \
  -H 'Content-Type: application/json' \
  -d '{"email":"shopper@scanandgo.com","password":"SEED_SHOPPER_PASSWORD from .env"}'

# Look up a product
curl http://localhost:5110/api/v1/products/8901719134845 -H 'Authorization: Bearer ACCESS_TOKEN'
```

More requests are in [`ScanAndGo.API.http`](src/ScanAndGo.API/ScanAndGo.API.http).

</details>

## On a server

You need a server with Docker, and a name such as `api.example.com` that points at it.

```sh
git clone https://github.com/aman0-007/bipmunk_api.git
cd bipmunk_api
sudo ./scripts/setup-vps.sh api.example.com you@example.com
```

The script writes `.env` with new secrets, starts everything and fills the store. If ports 80 and 443 are
free, HTTPS comes with it. If another web server uses them, the script says what to add there. The email
becomes the admin.

| To | Do this |
| --- | --- |
| See the admin's password | `sudo grep SEED_ADMIN .env` |
| Update | `git pull`, then `sudo ./scripts/setup-vps.sh`. Your settings and data stay |
| Back up | `sudo ./scripts/backup-postgres.sh`. Keep a copy of `.env` too |
| Change a setting | Edit `.env`, then `sudo docker compose up -d` |
| See what went wrong | `sudo docker compose logs api` |

## Settings

They are in `.env`, and [`.env.example`](.env.example) explains each one. These matter most:

| Setting | Meaning |
| --- | --- |
| `EMAIL_*` | The account that sends password reset emails. Without it, nobody can reset a password |
| `WEBSITE_URL` | Address of the website, for the link in those emails |
| `FRONTEND_ORIGIN` | The website that may call the API from a browser, without a path |
| `ALLOWED_HOSTS` | Names under which the API answers |
| `PAYMENT_ENABLE_DUMMY_SIMULATOR` | `true` lets people pay with a pretend card. Set it to `false` before you sell real things |
| `PRICING_TAX_RATE` | For example `0.18` for 18%. Use the same in the app |
| `ORDER_EXPIRY_MINUTES` | How long an order waits to be paid |
| `REDIS_CONNECTION_STRING` | Only for more than one copy of the API. See below |

<details>
<summary><strong>Optional parts of Docker Compose</strong></summary>
<br>

Start one with `docker compose --profile NAME up -d`.

| Profile | What it adds |
| --- | --- |
| `tls` | HTTPS by Caddy. Set `DOMAIN`, and add the name to `ALLOWED_HOSTS` |
| `proxy` | nginx in front of the API, without HTTPS |
| `redis` | Redis. Set `REDIS_CONNECTION_STRING=redis:6379` |
| `frontend` | The website, from a copy of the [app's repository](https://github.com/aman0-007/bipmunk) next to this one |

**Use Redis if you run more than one copy of the API.** Without it, each copy counts requests by itself, and
someone who was signed out can go on for up to 30 seconds on another copy.

Secrets can also be files in `/run/secrets`, for Kubernetes and the like. `scripts/generate-secrets.sh` makes them.

</details>

## Requests

All of them start with `/api/v1`. The [API reference](https://aman0-007.github.io/bipmunk_api/) has every field and
answer.

| Request | What it does | Who |
| --- | --- | --- |
| `POST /auth/register`, `/login`, `/refresh`, `/logout` | Accounts and sessions | Anyone |
| `POST /auth/forgot-password`, `/reset-password` | A new password by email | Anyone |
| `POST /auth/change-password`, `/logout-all` | Change the password, sign out everywhere | Signed in |
| `DELETE /users/me` | Delete your account. Orders stay, without your name | Signed in |
| `GET /products`, `/products/{barcode}` | Search products, or look one up | Signed in |
| `POST /products`, `PUT` and `DELETE /products/{id}`, `PATCH /products/{id}/stock` | Add, change, remove, count | Admin |
| `GET /product-pictures?name=…&category=…` | A drawing of a product | Anyone |
| `POST /orders` | Place an order | Shopper |
| `GET /orders`, `/orders/{id}` | Your orders | Signed in |
| `POST /orders/{id}/payment-intent` | Start paying | Signed in |
| `POST /payments/webhook` | The provider reports a payment | Payment provider |
| `POST /payments/dummy/simulate` | Pay with the pretend card | Signed in |
| `POST /orders/{id}/exit-pass` | Get the exit pass | Signed in |
| `POST /orders/verify-exit`, `/verify-exit/sound` | Check a pass at the door | Staff, admin |
| `GET /orders/sound-door-keys` | What the door phone needs to hear passes | Staff, admin |
| `GET /admin/orders`, `POST /admin/orders/{id}/cancel`, `/refund` | All orders | Admin |
| `PUT /admin/users/role` | Make someone staff, or a shopper again | Admin |
| `GET /admin/audit-logs` | Who did what | Admin |

`GET /health` says that the API runs, and `GET /health/ready` that it reaches the database too. Both are without
`/api/v1`.

## Safety

- **Nobody pays or leaves twice.** Orders with the same `Idempotency-Key` count once, and so do payment reports and exit
  passes
- **The last one in stock is sold once,** also when two people buy it at the same moment
- **Passwords** are stored with BCrypt. Five wrong ones lock the account for 15 minutes
- **Sessions** end everywhere when the password or the role changes. A refresh token works once
- **Limits** on how often someone can sign in, order or ask for a new password
- **The API container** runs without root and cannot change its own files. The database cannot be reached from outside
- **Old data** goes: expired sessions after 7 days, payment reports after 90. Orders and the list of who did what stay

Logs are JSON with a number for each request (`X-Correlation-ID`). Set `OTEL_EXPORTER_OTLP_ENDPOINT` to send traces and
numbers to OpenTelemetry.

## Development

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```sh
dotnet build ScanAndGo.slnx -c Release -warnaserror
dotnet test ScanAndGo.slnx -c Release
```

Tests that need a database do their work only when `TEST_POSTGRES_CONNECTION` is set, for example to
`Host=127.0.0.1;Database=scanandgo_test;Username=scango;Password=...`. GitHub runs all of them on every push, checks the
packages for known security problems and builds the containers.

<details>
<summary><strong>Update the API reference</strong></summary>
<br>

The reference is made from [`docs/openapi.json`](docs/openapi.json). After changing a request or its fields:

```sh
./scripts/update-docs.sh
```

It appears [online](https://aman0-007.github.io/bipmunk_api/) when it reaches `main`. The API itself shows it only in
development, at `/swagger`.

</details>

## Project layout

| Folder | What it holds |
| --- | --- |
| `src/ScanAndGo.API` | The requests, sign-in checks, limits and health |
| `src/ScanAndGo.Application` | The rules of the store, and the product drawings |
| `src/ScanAndGo.Domain` | Products, orders, people and their roles |
| `src/ScanAndGo.Infrastructure` | Database, payments, email, cache and background work |
| `src/ScanAndGo.Migrator` | Makes the tables and fills the store |
| `tests` | The tests |
| `scripts` | `.env`, server setup, backups and the reference |
| `docker` | Caddy and nginx |
| `docs` | The API reference and the test barcodes |

ScanAndGo was the first name of bipmunk. It lives on in the code.

## Good to know

- **No real money moves yet.** The Razorpay and Stripe providers are pretend ones. To take money, connect a real one where
  `DummyPaymentGatewayClient` is now.
- **Prices are rough guesses,** in rupees. Change them in the admin pages. Filling the store again leaves products that are
  already there alone.
- **Staff and admins cannot shop.** An admin makes someone staff after they create an account.

Bug reports, ideas and fixes are welcome. [How to help](https://github.com/aman0-007/bipmunk/blob/main/CONTRIBUTING.md).

## Licence

The code is under the [MIT licence](LICENSE), also for products that you sell. **The name, the logo and the chipmunks are
not part of it.** [What you may do with them](https://github.com/aman0-007/bipmunk/blob/main/NOTICE.md).

Barcodes and names of packaged goods in [`products.csv`](src/ScanAndGo.Infrastructure/Data/Seed/products.csv) come from
[Open Food Facts](https://world.openfoodfacts.org), Open Beauty Facts and Open Products Facts, and that file is under the
[Open Database Licence](https://opendatacommons.org/licenses/odbl/1-0/). The letters on the drawings come from the font
Onest, under the [SIL Open Font License](src/ScanAndGo.Application/Pictures/Onest-OFL.txt). Brand names belong to their
owners.

<br>

<p align="center">
  <a href="https://github.com/aman0-007/bipmunk">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset="docs/logo-dark.svg">
      <img src="docs/logo.svg" alt="bipmunk" height="56">
    </picture>
  </a>
</p>
<p align="center"><sub>The store behind the app.</sub></p>
