# DatingWeb — Aura of Intimacy (v1.0)

DatingWeb is a romantic companion application for couples. The product goal is to help two people nurture their relationship through a shared day counter, memories, date planning, food decisions, and common saving goals.

Status: **v1.0** — Backend, Frontend (3 workspaces), SQL migrations 01–11, production migration CLI, Docker Compose stack, CI pipeline and a Playwright E2E suite are in the repository. See [docs/project-brief.md](docs/project-brief.md) for product positioning and the technical status summary.

## Contents

- [Architecture](#architecture)
- [Repository layout](#repository-layout)
- [Prerequisites](#prerequisites)
- [Local development](#local-development)
- [Docker Compose (staging / production-like)](#docker-compose-staging--production-like)
- [Testing guide](#testing-guide)
- [CI](#ci)
- [Engineering rules](#engineering-rules)

## Architecture

### Backend — `src/BE` (.NET 8, Clean Architecture)

`src/BE/DatingWeb.sln` contains 6 source projects and 2 test projects:

| Project | Role |
|---|---|
| `DatingWeb.Domain` | Entities, enums, core business rules |
| `DatingWeb.Contracts` | Request/response DTOs and the `ApiResponse<T>` envelope |
| `DatingWeb.Application` | Interfaces, application constants (roles, policies, error codes), result types |
| `DatingWeb.Infrastructure` | EF Core + SQL Server (`app` schema), services, SMTP, local file storage, SQL migration runner |
| `DatingWeb.Api` | ASP.NET Core host: **27 API controllers**, JWT auth + permission policies, SignalR hub, rate limiting, security headers, Serilog, Swagger (Development only) |
| `DatingWeb.Migrator` | Console CLI that applies the versioned SQL scripts safely (production / Docker / CI) |
| `tests/DatingWeb.UnitTests` | xUnit unit tests (294 tests) |
| `tests/DatingWeb.IntegrationTests` | xUnit integration tests against a real SQL Server (111 tests; isolated `DatingWeb_Test_<GUID>` databases) |

Key backend facts:

- **27 controllers** in `src/BE/src/DatingWeb.Api/Controllers`: `Auth`, `Me`, `Users`, `Files`, `Health`, `Couples`, `CoupleInvitations`, `Dashboard`, `Memories`, `FoodCategories`, `FoodItems`, `FoodRoulette`, `DatePlans`, `PiggyBank`, `Notifications`, `Reports`, `SupportTickets`, `ManagerDashboard`, `ManagerReports`, `ManagerSupportTickets`, `ManagerContentTemplates`, `AdminDashboard`, `AdminUsers`, `AdminCoupleDisconnectionRequests`, `AdminRoles`, `AdminSettings`, `AdminAuditLogs`.
- **SignalR** hub `CoupleSyncHub` at `/hubs/couple-sync` (`[Authorize]`; the browser client passes the JWT as `access_token`). Server → client method: `CoupleEvent`, carrying one of these event types: `CoupleStateChanged`, `InvitationChanged`, `DisconnectionChanged`, `NotificationChanged`, `HeroBackgroundChanged`, `DatePlanChanged`, `PiggyBankChanged`, `SessionRevoked`, `ReportUpdated`, `SupportTicketUpdated`, `ContentModerated`, `AdminQueueChanged`.
- **Database**: SQL Server, schema `app`, managed by **versioned SQL scripts** in `src/BE/docs/DB` (not EF Core migrations) — 14 scripts in total: `DB_DATINGWEB_V1.sql`, two pre-patches (`2026-07-13-add-pending-registrations.sql`, `2026-07-15-add-couple-disconnection-requests.sql`) and **Migrations 01–11** in `docs/DB/migrations/` (Migration 11 = `2026-12-07-11-password-reset-tokens.sql`). Applied scripts are tracked in `app.SchemaVersions`.
- **RBAC**: roles `USER`, `MANAGER`, `ADMIN`; 19 permission policies (for example `CanUseUserApp`, `CanManageReports`, `CanManageUsers`, `CanViewAuditLogs`) are enforced on the API and mirrored in the frontend.
- **Auth & password lifecycle**: register + email OTP verification, login, refresh-token rotation, logout / logout-all, forgot-password (OTP), reset-password and change-password. Password rules: 8–128 characters, not whitespace-only. Changing or resetting a password rotates the `SecurityStamp`, revokes refresh tokens and emits the `SessionRevoked` realtime event.
- **Hardening**: rate limiting (`auth-login`, `auth-otp`, `aura-lookup`, `file-upload` policies → `429` + `Retry-After`), `X-Forwarded-*` trust restricted to configured proxies/networks, HSTS and security headers, DataProtection keys persisted to disk, liveness `GET /api/health` and readiness `GET /api/health/ready`.
- **Observability**: Serilog structured logging (readable console in Development, compact JSON in Production) and an `X-Correlation-Id` header that is mirrored into logs and `app.AuditLogs`.
- **Concurrency & read-only rules**: Piggy Bank goal writes use `expectedRowVersion` (stale write → `409 PIGGY_GOAL_CONCURRENCY_CONFLICT`); data of a disconnected (historical) couple is read-only (writes → `409 COUPLE_DISCONNECTED_READONLY`); an ADMIN cannot lock, delete or strip the ADMIN role from themselves (`409 ADMIN_SELF_ACTION_BLOCKED`).

### Frontend — `src/FE/aura-of-intimacy` (React 19 + Vite 6 + Tailwind CSS v4)

- React 19, TypeScript 5.8, Vite 6, Tailwind CSS v4 (`@tailwindcss/vite`), `motion`, `lucide-react`, `@microsoft/signalr`.
- **Three workspaces in one SPA**, selected by permissions and the URL hash (`#/app`, `#/manager`, `#/admin`):
  - **USER** — Landing / pairing (Aura ID), Dashboard, Memory Map, Food Roulette, Date Planner, Piggy Bank, Support & Reports, Profile, Notifications.
  - **MANAGER** — `ManagerConsole`: Ops dashboard, report moderation queue, support tickets, content templates (food categories & milestone templates).
  - **ADMIN** — `AdminConsole`: system overview, user management, couple-disconnection arbitration, RBAC matrix, system settings, audit logs (with CSV/JSON export).
  - Manager and Admin consoles share `OpsShell` (including the shared Change Password modal).
- **Guest Demo mode** ("Vào thử Dashboard (Chế độ xem)"): fully client-side, uses isolated `localStorage` keys, never calls `/api/*` or `/hubs/*`.
- **Realtime**: the SignalR client keeps the couple state, date plans, piggy-bank summaries, notifications and session revocation in sync across devices without a page reload.
- **Code splitting**: 13 lazily loaded modules (Landing, Dashboard, the six tab screens, three modals, `ManagerConsole`, `AdminConsole`) with a `ChunkErrorBoundary`; `vite.config.ts` splits `vendor-react`, `vendor-motion`, `vendor-signalr` and `vendor-icons`. A regular USER session never downloads the Admin console chunk.
- API base URL comes from `VITE_API_BASE_URL` (default `http://localhost:5229`; an empty string makes the app use relative `/api` and `/hubs` URLs behind the Nginx container).

## Repository layout

```text
.github/workflows/ci.yml        GitHub Actions CI (4 jobs)
docker-compose.yml              sqlserver + migrator + api + web stack
.env.example                    Docker Compose environment template
docs/
  project-brief.md              Product positioning and technical status
src/
  BE/                           .NET 8 solution (see src/BE/README.md)
    Dockerfile                  multi-stage: build, runtime-api, runtime-migrator
    docs/DB/                    versioned SQL scripts (V1 + patches + migrations 01-11)
    src/DatingWeb.*/            Domain, Contracts, Application, Infrastructure, Api, Migrator
    tests/                      DatingWeb.UnitTests, DatingWeb.IntegrationTests
  FE/
    aura-of-intimacy/           React + Vite application (Dockerfile + nginx.conf included)
```

## Prerequisites

| Tool | Needed for | Version used by the project |
|---|---|---|
| .NET SDK | Backend build and tests | 8.0 (`src/BE/global.json`: `8.0.418`, `rollForward: latestFeature`) |
| SQL Server | Local backend and integration tests | SQL Server 2022 (the Docker image is `mcr.microsoft.com/mssql/server:2022-latest`); any reachable instance works for local development |
| Node.js + npm | Frontend | Node 22 (CI and the FE Docker image) |
| Docker Engine / Desktop with Compose v2 | Docker Compose stack | optional |
| SMTP account | Registration OTP and forgot-password emails | optional for read-only exploration; **required** to register or reset a password (without it those endpoints return `503 AUTH_EMAIL_SMTP_NOT_CONFIGURED`) |

## Local development

### 1. Configure the backend

Never commit real secrets. `appsettings.json` and `appsettings.Development.json` intentionally keep `ConnectionStrings:DefaultConnection` and the `Jwt` section empty.

```powershell
cd src/BE/src/DatingWeb.Api
Copy-Item appsettings.Local.example.json appsettings.Local.json
```

Edit `appsettings.Local.json` (it is git-ignored) and set at least:

- `ConnectionStrings:DefaultConnection` — your SQL Server and the `DatingWebDb` database.
- `Jwt:SigningKey` — at least 32 bytes (the API refuses to start otherwise), plus `Jwt:Issuer` / `Jwt:Audience`.
- `EmailVerification:Smtp*` and `SenderEmail` — needed for OTP emails (for Gmail use an app password, never the account password).

`appsettings.Local.json` is loaded only when `ASPNETCORE_ENVIRONMENT=Development` (environment variables override it in Development and apply across all environments).

### 2. Create / upgrade the database

Use the production migration CLI (`DatingWeb.Migrator`). Run from `src/BE`:

```powershell
cd src/BE
$env:ConnectionStrings__DefaultConnection = "Server=localhost;Database=DatingWebDb;Trusted_Connection=True;TrustServerCertificate=True;Encrypt=False"

# Show applied / pending scripts (does not create anything)
dotnet run --project src/DatingWeb.Migrator -- --mode check --scripts-path docs/DB

# Create the database if it does not exist and apply all 14 scripts
dotnet run --project src/DatingWeb.Migrator -- --mode apply --create-db-if-missing --scripts-path docs/DB
```

Migrator options: `--mode check|apply`, `--scripts-path`, `--connection-string` (the `ConnectionStrings__DefaultConnection` environment variable takes precedence), `--create-db-if-missing`, `--fail-on-pending`, `-h/--help`. Exit codes: `0` success, `1` invalid arguments or migration failure, `2` pending scripts found with `check --fail-on-pending`. Each script runs in its own transaction under a SQL Server application lock, so concurrent runs are safe and re-running is idempotent.

### 3. Run the backend

```powershell
cd src/BE
dotnet run --project src/DatingWeb.Api --launch-profile http
```

The API listens on `http://localhost:5229`; Swagger UI is at `http://localhost:5229/swagger` (Development only).

**First ADMIN account**: there are no seeded users. Enable the bootstrap once on a fresh database (for example in `appsettings.Local.json`) and turn it off again afterwards:

```json
"AdminBootstrap": { "Enabled": true, "Email": "<admin email>", "UserName": "<admin username>", "Password": "<strong password>", "DisplayName": "System Administrator" }
```

In Docker Compose use the `ADMIN_BOOTSTRAP_*` variables (see below). The bootstrap only creates an account when no active ADMIN exists. MANAGER and USER accounts are created through the normal registration flow; roles are then managed from the Admin console.

### 4. Run the frontend

```powershell
cd src/FE/aura-of-intimacy
npm install
npm run dev
```

The dev server runs on `http://localhost:3000` (`vite --port=3000 --host=0.0.0.0`). By default it calls the API at `http://localhost:5229`; to point elsewhere set `VITE_API_BASE_URL` in an untracked `.env.local` file. The backend allows the origins `http://localhost:3000`, `http://127.0.0.1:3000`, `http://localhost:3001` and `http://127.0.0.1:3001` in Development.

Other FE scripts: `npm run build` (production build into `dist/`), `npm run preview`, `npm run lint` (`tsc --noEmit` type-check).

## Docker Compose (staging / production-like)

The stack has four services on a fixed bridge network (`172.28.0.0/24`): `sqlserver` (SQL Server 2022) → `migrator` (applies the SQL scripts and exits) → `api` (ASP.NET Core, `Production`, port 8080 inside the network) → `web` (Nginx serving the SPA and reverse-proxying `/api/` and `/hubs/`). Uploads, DataProtection keys and SQL data live in named volumes (`app_uploads`, `dataprotection_keys`, `sql_data`).

1. Create the environment file and replace every placeholder (never commit `.env`):

   ```powershell
   Copy-Item .env.example .env
   ```

   Required: `SQL_SA_PASSWORD` (min 8 characters, 3 of 4 character classes, **no `;`**) and `JWT_SIGNING_KEY` (at least 32 bytes, for example `openssl rand -base64 48`). Compose aborts with an error when either is missing. Optional / recommended:

   | Variable | Purpose | Default in compose |
   |---|---|---|
   | `SQL_DB_NAME` | Application database name | `DatingWebDb` |
   | `JWT_ISSUER`, `JWT_AUDIENCE` | JWT claims | `DatingWeb`, `DatingWeb.Client` |
   | `SMTP_HOST`, `SMTP_PORT`, `SMTP_USE_SSL`, `SMTP_USERNAME`, `SMTP_PASSWORD`, `SMTP_SENDER_EMAIL`, `SMTP_SENDER_NAME` | Email OTP delivery (registration, forgot password) | empty / `587` / `true` |
   | `ADMIN_BOOTSTRAP_ENABLED`, `ADMIN_BOOTSTRAP_EMAIL`, `ADMIN_BOOTSTRAP_USERNAME`, `ADMIN_BOOTSTRAP_PASSWORD`, `ADMIN_BOOTSTRAP_DISPLAY_NAME` | Creates the first ADMIN when none exists; set `ADMIN_BOOTSTRAP_ENABLED` back to `false` afterwards | `false` |
   | `CORS_ALLOWED_ORIGINS` | Public URL users open (maps to `Cors__AllowedOrigins__0`) | `http://localhost:8080` |
   | `REVERSE_PROXY_KNOWN_NETWORK` | Network trusted for `X-Forwarded-*`; must match the compose subnet, never `0.0.0.0/0` | `172.28.0.0/24` |
   | `WEB_PORT` | Host port of the web container | `8080` |

2. Build and start everything with one command:

   ```powershell
   docker compose up -d --build
   ```

3. Open `http://localhost:8080` (or your `WEB_PORT`). Useful checks:

   ```powershell
   docker compose ps -a                    # migrator should be "Exited (0)"
   docker compose logs migrator            # shows the applied scripts
   curl.exe -i http://localhost:8080/api/health/ready
   ```

   `GET /api/health/ready` returns `200` when SQL Server and the upload directory are healthy and `503` otherwise. Swagger is disabled in `Production`.

4. Stop with `docker compose down` (add `-v` only when you also want to delete the database, upload and key volumes).

Production notes:

- The compose file serves plain HTTP on `WEB_PORT`. For a public deployment put a TLS-terminating proxy in front, forward `X-Forwarded-Proto: https`, and set `CORS_ALLOWED_ORIGINS` to the public `https://` URL.
- Do not use `--create-db-if-missing` for an externally provisioned production database unless you intend the migrator to create it; the compose migrator image does pass it by default for a clean first start.
- To gate a release run `DatingWeb.Migrator --mode check --fail-on-pending` (exit code `2` = pending scripts).
- The Compose stack and the Dockerfiles were validated statically and by the CI image-build job; a full local `docker compose up` run requires Docker on your machine.

## Testing guide

Commands below assume the repository root as the starting directory.

### Backend unit tests

No database needed.

```powershell
cd src/BE
dotnet build DatingWeb.sln
dotnet test tests/DatingWeb.UnitTests/DatingWeb.UnitTests.csproj
```

### Backend SQL integration tests

They run the real ASP.NET pipeline (`WebApplicationFactory`) against SQL Server and create/drop isolated databases named `DatingWeb_Test_<GUID>`; the runner refuses to touch `DatingWebDb`. Choose one of:

- **Existing SQL Server** — set `TEST_SQL_CONNECTION_STRING` to a connection string that points to the `master` database of a test instance:

  ```powershell
  cd src/BE
  $env:TEST_SQL_CONNECTION_STRING = "Server=localhost;Database=master;Trusted_Connection=True;TrustServerCertificate=True;"
  dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj
  ```

- **Docker** — leave `TEST_SQL_CONNECTION_STRING` unset; the fixture starts a `mcr.microsoft.com/mssql/server:2022-latest` Testcontainers instance (Docker must be running). The tests fail with an explicit message if neither option is available — there is no silent fallback to `localhost` or `DefaultConnection`.

### Frontend lint and build

```powershell
cd src/FE/aura-of-intimacy
npm ci            # or npm install
npm run lint      # tsc --noEmit
npm run build     # vite production build
```

### Playwright end-to-end tests

The Playwright E2E suite lives in `src/FE/aura-of-intimacy/e2e` and uses `@playwright/test` (Chromium). Failure traces (`retain-on-failure`) and screenshots (`only-on-failure`) are written to `test-results/`, and the HTML report is written to `playwright-report/` (both git-ignored; video capture is disabled).

Specs included in `src/FE/aura-of-intimacy/e2e/`:

- `01-guest-demo-isolation.spec.ts` — Guest Demo mode isolation (0 `/api/*` or `/hubs/*` requests).
- `02-auth-password-lifecycle.spec.ts` — Login, change-password session revocation, and forgot/reset password OTP flow.
- `03-couple-realtime-sync.spec.ts` — Two-context Aura ID pairing and couple data synchronization (SignalR live sync + SPA views without F5 reload).
- `04-conflict-and-readonly-guards.spec.ts` — Piggy Bank `409` concurrency conflict handling and read-only past Couple History guards.
- `05-ops-rbac-and-governance.spec.ts` — RBAC route blocking (`#/manager`, `#/admin`), Manager report/ticket handling, Admin overview, OpsShell password change, self-lock prevention, and Audit Logs CSV export.
- `06-bundle-and-responsive.spec.ts` — Mobile (`390x844`) & Desktop (`1440x900`) zero horizontal overflow and `AdminConsole` chunk isolation for regular `USER` sessions.

Install the Chromium browser binary once if needed:

```powershell
cd src/FE/aura-of-intimacy
npx playwright install chromium
```

#### Option A — Isolated full-stack E2E (recommended locally)

Runs completely self-contained without touching `DatingWebDb`: creates and migrates a temporary `DatingWeb_Test_E2E_*` SQL Server database via `DatingWeb.Migrator`, starts an in-memory localhost SMTP sink to capture real OTP emails, launches `DatingWeb.Api` (`ASPNETCORE_ENVIRONMENT=E2E`) and Vite FE on free ports, runs the Playwright suite, and drops the temporary database on exit.

```powershell
cd src/FE/aura-of-intimacy
npm run test:e2e:isolated
```

*(Prerequisites: local SQL Server reachable via `sqlcmd` and `.NET 8` SDK. Override the master SQL connection string with `E2E_MASTER_SQL_CONNECTION_STRING` or `TEST_SQL_CONNECTION_STRING` if your instance is not `Server=localhost;Trusted_Connection=True`.)*

#### Option B — Run against an existing local dev or Docker Compose stack

```powershell
cd src/FE/aura-of-intimacy

# Default target: E2E_BASE_URL=http://localhost:3000 (auto-starts `npm run dev` when unset)
npm run test:e2e

# Example: run against Docker Compose on port 8080
$env:E2E_BASE_URL = "http://localhost:8080"
npm run test:e2e
```

Other npm scripts in `src/FE/aura-of-intimacy/package.json`:

- `npm run test:e2e:headed` — run with a visible browser window.
- `npm run test:e2e:ui` — open Playwright's interactive UI runner.
- `npm run test:e2e:report` — open the last HTML test report (`playwright-report/`).

#### Playwright environment variables

| Variable | Purpose | Default / Fallback |
|---|---|---|
| `E2E_BASE_URL` | Frontend URL under test (e.g. `http://localhost:3000` or `http://localhost:8080`) | `http://localhost:3000` (auto-starts Vite dev server when unset) |
| `E2E_API_URL` | Backend API base URL used by test helpers | Auto-inferred: `http://localhost:5229` for local Vite ports (`3000`, `3001`, `4173`, `5173`), otherwise same-origin as `E2E_BASE_URL` |
| `E2E_MASTER_SQL_CONNECTION_STRING` | Master SQL connection string used by `test:e2e:isolated` to create/drop the temporary `DatingWeb_Test_E2E_*` DB | Falls back to `TEST_SQL_CONNECTION_STRING`, then local Windows Integrated Security (`Server=localhost;Database=master;...`) |
| `E2E_SQL_CONNECTION_STRING` | Isolated/test DB connection string for disposable test user seeding (refuses `DatingWebDb` unless `E2E_ALLOW_DEV_DB=true`) | Set automatically by `test:e2e:isolated` |
| `E2E_SMTP_INBOX_URL` | Local SMTP capture HTTP endpoint for reading registration/reset OTP codes | Set automatically by `test:e2e:isolated` |
| `E2E_USER_LOGIN`, `E2E_USER_PASSWORD` | Regular `USER` credentials (when not using disposable seeding) | Falls back to `E2E_USER_A_*` |
| `E2E_USER_A_LOGIN`, `E2E_USER_A_PASSWORD` | Partner A credentials for multi-context couple tests | Fallback: `DATINGWEB_E2E_USER_ONE_LOGIN` / `DATINGWEB_E2E_USER_ONE_PASSWORD` |
| `E2E_USER_B_LOGIN`, `E2E_USER_B_PASSWORD` | Partner B credentials for multi-context couple tests | Fallback: `DATINGWEB_E2E_USER_TWO_LOGIN` / `DATINGWEB_E2E_USER_TWO_PASSWORD` |
| `E2E_MANAGER_LOGIN`, `E2E_MANAGER_PASSWORD` | `MANAGER` workspace test account | Optional when isolated seeding is active |
| `E2E_ADMIN_LOGIN`, `E2E_ADMIN_PASSWORD` | `ADMIN` workspace test account | Optional when isolated seeding is active |
| `PLAYWRIGHT_OUTPUT_DIR`, `PLAYWRIGHT_HTML_REPORT` | Optional artifact and HTML report directory overrides | `./test-results`, `playwright-report` |

*(Avoid running `npm run test:e2e:isolated` concurrently in two terminals against the same working tree because `dotnet run` builds the shared backend project output.)*

## CI

`.github/workflows/ci.yml` runs on every push / pull request to `main` with four jobs:

1. **Backend Build & Unit Tests** — .NET `8.0.x`, Release build of `DatingWeb.sln`, then `DatingWeb.UnitTests`.
2. **Backend SQL Integration Tests** — SQL Server 2022 service container, `TEST_SQL_CONNECTION_STRING` pointing to `master`, then `DatingWeb.IntegrationTests`.
3. **Frontend Lint & Build** — Node 22, `npm ci`, `npm run lint`, `npm run build`.
4. **Docker Image Build Check** — builds the `runtime-api`, `runtime-migrator` and web images.

## Engineering rules

- Avoid hardcoded business values: use enums, constants, `IOptions<T>`, seed data or lookup tables depending on whether a value is domain-stable or runtime-configurable.
- Do not hardcode roles, permissions, policies, statuses, limits, provider settings or reusable messages directly in controllers/services.
- Keep Domain entities clean; EF mapping and persistence details belong in Infrastructure. `DatingWeb.Contracts` contains DTOs only.
- Use `USER` as the only default end-user role code.
- Never commit secrets: `.env`, `appsettings.Local.json` and `.env.*` (except the `*.example` templates) are git-ignored.
- More backend documentation (scope, use cases, API contract, business rules, DB scripts) lives under `src/BE/docs`; see `src/BE/README.md` for the reading order.
