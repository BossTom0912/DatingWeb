# DatingWeb — Aura of Intimacy (v1.0.1)

DatingWeb is a romantic companion application for couples. The product goal is to help two people nurture their relationship through a shared day counter, memories, date planning, food decisions, and common saving goals.

Status: **v1.0.1** (Release Gate v1.0.1 complete — `OPS-P2-01..04` & `FE-P2-01..03` verified on baseline `main @ c4f4f9d` following merged Hotfix v1.0.1 `fix/hotfix-v1.0.1-be-ops` @ `83ac564` and `fix/hotfix-v1.0.1-fe` @ `7efb043`) — Backend, Frontend (3 workspaces), 15 SQL scripts (V1 + 2 patches + Migrations 01–12), production migration CLI, hardened 5-service Docker Compose stack, 5-job CI pipeline (with blocking production/migrator CVE gate, FE Vitest unit tests, and Docker Compose smoke test), and **588 / 588** passing automated tests (**415** BE Unit + **125** BE SQL Integration + **31** FE Vitest + **17** Isolated Playwright E2E across 7 specs) are in the repository. See [docs/project-brief.md](docs/project-brief.md) for product positioning and the technical status summary.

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
| `DatingWeb.Application` | Interfaces (`IDatabaseReadinessProbe`, `IReportService`, `ISupportTicketService`, etc.), application constants (roles, policies, error codes), result types (`Microsoft.Extensions.DependencyInjection.Abstractions 8.0.2`, `0` `Microsoft.AspNetCore.*`) |
| `DatingWeb.Infrastructure` | EF Core + SQL Server (`app` schema, `44/44` tables / `74/74` indexes / `18/18` CHECKs / `76/76` FKs synced with `0` drifts), services, `MailKit 5.2.1` + `MimeKit.Core 5.2.1` SMTP (end-to-end PII/secret scrubbing, `SmtpTimeoutSeconds = 15` clamped `1..120`, STARTTLS `587` / SSL `465`), local file storage, SQL migration runner |
| `DatingWeb.Api` | ASP.NET Core host: **27 API controllers** (`AuthController` inherits `ApiControllerBase`), `IDatabaseReadinessProbe` abstraction (`0` direct `SqlClient`/`DbContext`), JWT auth + permission policies, SignalR hub, rate limiting, security headers, Serilog, Swagger (Development only) |
| `DatingWeb.Migrator` | Console CLI that applies the versioned SQL scripts safely (production / Docker / CI) |
| `tests/DatingWeb.UnitTests` | xUnit unit tests (**415** verified tests, `0W/0E` Release build; including `SmtpEmailSenderTests` & `ArchitectureAndSchemaSyncUnitTests`) |
| `tests/DatingWeb.IntegrationTests` | xUnit integration tests against a real SQL Server (**125** verified tests; isolated `DatingWeb_Test_<GUID>` databases) |

Key backend facts:

- **27 controllers** in `src/BE/src/DatingWeb.Api/Controllers`: `Auth`, `Me`, `Users`, `Files`, `Health`, `Couples`, `CoupleInvitations`, `Dashboard`, `Memories`, `FoodCategories`, `FoodItems`, `FoodRoulette`, `DatePlans`, `PiggyBank`, `Notifications`, `Reports`, `SupportTickets`, `ManagerDashboard`, `ManagerReports`, `ManagerSupportTickets`, `ManagerContentTemplates`, `AdminDashboard`, `AdminUsers`, `AdminCoupleDisconnectionRequests`, `AdminRoles`, `AdminSettings`, `AdminAuditLogs`.
- **SignalR** hub `CoupleSyncHub` at `/hubs/couple-sync` (`[Authorize]`; the browser client passes the JWT as `access_token`). Server → client method: `CoupleEvent`, carrying one of these event types: `CoupleStateChanged`, `InvitationChanged`, `DisconnectionChanged`, `NotificationChanged`, `HeroBackgroundChanged`, `DatePlanChanged`, `PiggyBankChanged`, `SessionRevoked`, `ReportUpdated`, `SupportTicketUpdated`, `ContentModerated`, `AdminQueueChanged`.
- **Database**: SQL Server, schema `app`, managed by **versioned SQL scripts** in `src/BE/docs/DB` (not EF Core migrations) — **15 scripts in total**: `DB_DATINGWEB_V1.sql`, two pre-patches (`2026-07-13-add-pending-registrations.sql`, `2026-07-15-add-couple-disconnection-requests.sql`) and **Migrations 01–12** in `docs/DB/migrations/` (Migration 11 = `2026-12-07-11-password-reset-tokens.sql`; Migration 12 = `2027-01-01-12-refresh-token-hash-index-and-report-guard.sql` adding `UX_RefreshTokens_TokenHash` and `UX_Reports_OpenTargetPerReporter`). Applied scripts are tracked in `app.SchemaVersions`.
- **RBAC**: roles `USER`, `MANAGER`, `ADMIN`; 19 permission policies (for example `CanUseUserApp` on `DashboardController`, `CanManageReports`, `CanManageUsers`, `CanViewAuditLogs`) are enforced on the API and mirrored in the frontend. `POST /api/files` enforces purpose-level RBAC (`Avatar`, `MemoryImage`, `DatePlanCover`, `CoupleHeroBackground`, `SupportAttachment` → `403 AUTH_PERMISSION_REQUIRED`). `POST /api/reports` (`TargetType = User`) enforces a BOLA guard (`404 REPORT_TARGET_NOT_FOUND` for non-partner / non-invitation users).
- **Auth & password lifecycle**: register + email OTP verification, login, refresh-token rotation, logout / logout-all, forgot-password (OTP), reset-password and change-password. Password rules: `8–128` characters (`PasswordMaxLength = 128` enforced before hashing to prevent PBKDF2 DoS), not whitespace-only. Changing/resetting a password or triggering refresh-token reuse detection rotates the `SecurityStamp`, revokes refresh tokens and emits the `SessionRevoked` realtime event.
- **Hardening**: rate limiting (`auth-login`, `auth-otp`, `aura-lookup`, `file-upload`, and `couple-invitations` `10 req / 3600s` policies → `429 COMMON_RATE_LIMITED` + `Retry-After`), Kestrel default `2 MiB` body limit with dynamic `/api/files` cap aligned to `File.MaxUploadSizeMb` (up to `50 MB` + multipart overhead), `X-Forwarded-*` trust restricted to configured proxies/networks, HSTS and security headers, DataProtection keys persisted to disk, liveness `GET /api/health` and readiness `GET /api/health/ready`.
- **Observability**: Serilog structured logging (readable console in Development, compact JSON in Production), `MailKit 5.2.1` + `MimeKit.Core 5.2.1` SMTP (`SmtpTimeoutSeconds = 15`, clamped `1..120`, `.ValidateOnStart()`) with end-to-end PII/secret scrubbing across `SmtpEmailSender` (including disconnect & sanitized rethrown exceptions) and `AuthService` logs (`u***@domain.com`), and an `X-Correlation-Id` header mirrored into logs and `app.AuditLogs`.
- **Concurrency & read-only rules**: optimistic concurrency returns aggregate-specific `409` codes (`PIGGY_GOAL_CONCURRENCY_CONFLICT`, `COUPLE_CONCURRENCY_CONFLICT`, `DATE_PLAN_CONCURRENCY_CONFLICT`, `FOOD_ITEM_CONCURRENCY_CONFLICT`, `MEMORY_CONCURRENCY_CONFLICT`, `FILE_CONCURRENCY_CONFLICT`, `REPORT_CONCURRENCY_CONFLICT`, `SUPPORT_TICKET_CONCURRENCY_CONFLICT`, `INVITATION_ACCEPT_CONCURRENCY_CONFLICT`); data of a disconnected (historical) couple is read-only (writes → `409 COUPLE_DISCONNECTED_READONLY`); an ADMIN cannot lock, delete or strip the ADMIN role from themselves (`409 ADMIN_SELF_ACTION_BLOCKED`).

### Frontend — `src/FE/aura-of-intimacy` (React 19 + Vite 6 + Tailwind CSS v4)

- React 19, TypeScript 5.8 (`"strict": true`), Vite 6 (`vite@6.4.6`), Tailwind CSS v4 (`@tailwindcss/vite` & `@vitejs/plugin-react` in `devDependencies`), `motion`, `lucide-react`, `@microsoft/signalr`, Vitest v5.1.2 (`jsdom`), Playwright — **`0` npm vulnerabilities** (`npm audit` & `npm audit --omit=dev`).
- **Three workspaces in one SPA** (**28** `.tsx` files in `src/components/`), selected by permissions and the URL hash (`#/app`, `#/manager`, `#/admin`):
  - **USER** — Landing / pairing (Aura ID, `maxLength={128}` on Register/Login/Reset/Change Password), Dashboard (`dateTime.ts` `formatDateOnlyDisplay` hardened), Memory Map, Food Roulette, Date Planner (active timeline helper tested), Piggy Bank, Support & Reports, Profile, Notifications. Uses **3 local SVGs** in `public/images/` (`0` external Google CDN URLs).
  - **MANAGER** — `ManagerConsole`: Ops dashboard, report moderation queue (`J`/`K` shortcuts ignore modifier keys), support tickets (draft/loading race guard fixed), content templates (food categories & milestone templates).
  - **ADMIN** — `AdminConsole`: system overview, user management (dynamic role filter via `adminApi.getRolesMatrix()`), couple-disconnection arbitration, RBAC matrix, system settings, audit logs (CSV/JSON export with safe blob revoke delay).
  - Manager and Admin consoles share `OpsShell` (including the shared `ChangePasswordModal`). All 8 `*_CONCURRENCY_CONFLICT` codes plus `AUTH_PERMISSION_REQUIRED` and `REPORT_TARGET_NOT_FOUND` are mapped to Vietnamese messages in `adapters.ts`.
- **Guest Demo mode** ("Vào thử Dashboard (Chế độ xem)"): fully client-side, uses isolated `localStorage` keys, never calls `/api/*` or `/hubs/*`.
- **Realtime & multi-tab resilience**: `realtimeClient.ts` dynamically imports `@microsoft/signalr` only after authentication (with epoch-safe retry on transient loader failure, `0` unhandled rejections) and keeps couple state, date plans, piggy-bank summaries, notifications, Ops queues and session revocation in sync across devices (re-triggering reconnect listeners after `onclose` recovery), while `sessionManager` uses `authEpoch` and `navigator.locks` for multi-tab single-flight refresh.
- **Code splitting & bundle budget**: **13** `createRetryableLazy` modules (Landing, Dashboard, the six tab screens, three modals, `ManagerConsole`, `AdminConsole`) with a `ChunkErrorBoundary`; `vite.config.ts` splits `vendor-react` (`193.81 kB` max chunk), `vendor-motion` (`128.88 kB`), lazy `vendor-signalr` (`63.82 kB`, NOT preloaded in `dist/index.html`) and `vendor-icons` (`37.86 kB`). `0` chunks exceed `500 kB`; initial Landing JS sum is **`383.36 kB`** (down from `439.68 kB`; preloaded shell JS `322.62 kB`), and a regular USER session never downloads `AdminConsole` (`58.59 kB`) or `ManagerConsole` (`58.37 kB`).
- API base URL comes from `VITE_API_BASE_URL` (default `http://localhost:5229`; an empty string makes the app use relative `/api` and `/hubs` URLs behind the Nginx container).

## Repository layout

```text
.github/workflows/ci.yml        GitHub Actions CI (5 jobs)
docker-compose.yml              sqlserver + migrator + db-init + api + web stack
.env.example                    Docker Compose environment template
docs/
  project-brief.md              Product positioning and technical status
src/
  BE/                           .NET 8 solution (see src/BE/README.md)
    Dockerfile                  multi-stage: build, runtime-api, runtime-migrator
    docs/DB/                    versioned SQL scripts (V1 + patches + migrations 01-12)
    src/DatingWeb.*/            Domain, Contracts, Application, Infrastructure, Api, Migrator
    tests/                      DatingWeb.UnitTests, DatingWeb.IntegrationTests
  FE/
    aura-of-intimacy/           React + Vite application (Dockerfile + nginx.conf included)
```

## Prerequisites

| Tool | Needed for | Version used by the project |
|---|---|---|
| .NET SDK | Backend build and tests | 8.0 (`src/BE/global.json`: `8.0.418`, `rollForward: latestFeature`) |
| SQL Server | Local backend and integration tests | SQL Server 2022 (`docker-compose.yml` pins `mcr.microsoft.com/mssql/server:2022-CU23-ubuntu-22.04`); any reachable instance works for local development |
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

# Create the database if it does not exist and apply all 15 scripts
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

The dev server runs on `http://localhost:3000` (`vite --port=3000 --host=0.0.0.0`). By default it calls the API at `http://localhost:5229`; to point elsewhere copy `.env.example` to an untracked `.env.local` (or `.env`) file and set `VITE_API_BASE_URL`. The backend allows the origins `http://localhost:3000`, `http://127.0.0.1:3000`, `http://localhost:3001` and `http://127.0.0.1:3001` in Development.

Other FE scripts: `npm run lint` (`tsc --noEmit` strict type-check), `npm run test:unit` (`vitest run` — 31 unit tests across 6 files), `npm run build` (production build into `dist/`), `npm run preview`, `npm run test:e2e:isolated` (isolated full-stack Playwright E2E — 17 tests across 7 specs).

## Docker Compose (staging / production-like)

The stack has five services on a fixed bridge network (`172.28.0.0/24`): `sqlserver` (SQL Server 2022 CU23) → `migrator` (applies the 15 SQL scripts as `sa` and exits) → `db-init` (creates/updates the least-privilege `datingweb_app` SQL login with `SELECT, INSERT, UPDATE, DELETE` on schema `app` only) → `api` (ASP.NET Core, `Production`, non-root, port `8080` inside the network, `2 MiB` default body cap + dynamic `/api/files`) → `web` (non-root `nginxinc/nginx-unprivileged:1.27-alpine` on container port `8080`, `2m` default / `52m` on `/api/files`, `location = /swagger` & `location ^~ /swagger/` proxied to `api` so `/swagger/index.html` returns `404` in Production, `Content-Security-Policy` & HTTP Security Headers, reverse-proxying `/api/` and `/hubs/`). Uploads, DataProtection keys and SQL data live in named volumes (`app_uploads`, `dataprotection_keys`, `sql_data`).

1. Create the environment file and replace every placeholder (never commit `.env`):

   ```powershell
   Copy-Item .env.example .env
   ```

   Required: `SQL_SA_PASSWORD` (`sa` used only by `sqlserver`, `migrator`, `db-init`), `SQL_APP_PASSWORD` (for `SQL_APP_USER=datingweb_app`, min 8 characters, 3 of 4 character classes, **no `;`**) and `JWT_SIGNING_KEY` (at least 32 bytes, for example `openssl rand -base64 48`). Compose aborts with an error when any required secret is missing. Optional / recommended:

   | Variable | Purpose | Default in compose |
   |---|---|---|
   | `SQL_DB_NAME` | Application database name | `DatingWebDb` |
   | `SQL_APP_USER` | Least-privilege runtime SQL login for `api` (DML on `app` schema only, non-`sa`) | `datingweb_app` |
   | `JWT_ISSUER`, `JWT_AUDIENCE` | JWT claims | `DatingWeb`, `DatingWeb.Client` |
   | `SMTP_HOST`, `SMTP_PORT`, `SMTP_USE_SSL`, `SMTP_TIMEOUT_SECONDS`, `SMTP_USERNAME`, `SMTP_PASSWORD`, `SMTP_SENDER_EMAIL`, `SMTP_SENDER_NAME` | Email OTP delivery (registration, forgot password; timeout clamped `1..120s`, validated on startup) | `empty` (`SMTP_HOST` / credentials / sender; `.env.example` uses placeholder `smtp.example.com`) / `587` / `true` / `15` / `Aura of Intimacy` |
   | `ADMIN_BOOTSTRAP_ENABLED`, `ADMIN_BOOTSTRAP_EMAIL`, `ADMIN_BOOTSTRAP_USERNAME`, `ADMIN_BOOTSTRAP_PASSWORD`, `ADMIN_BOOTSTRAP_DISPLAY_NAME` | Creates the first ADMIN when none exists; set `ADMIN_BOOTSTRAP_ENABLED` back to `false` afterwards | `false` |
   | `CORS_ALLOWED_ORIGIN` | Public URL users open (maps to `Cors__AllowedOrigins__0`; legacy `CORS_ALLOWED_ORIGINS` supported as fallback) | `http://localhost:8080` |
   | `REVERSE_PROXY_FORWARD_LIMIT` | Trusted proxy hops (`1` for bundled Nginx; `2` behind an external TLS proxy) | `1` |
   | `REVERSE_PROXY_KNOWN_NETWORK` | Network trusted for `X-Forwarded-*`; must match the compose subnet, never `0.0.0.0/0` | `172.28.0.0/24` |
   | `WEB_PORT` | Host port mapped to the non-root `web` container port `8080` | `8080` |

2. Build and start everything with one command:

   ```powershell
   docker compose up -d --build
   ```

3. Open `http://localhost:8080` (or your `WEB_PORT`). Useful checks:

   ```powershell
   docker compose ps -a                    # migrator and db-init should both be "Exited (0)"
   docker compose logs migrator            # shows the applied scripts
   curl.exe -i http://localhost:8080/api/health/ready
   ```

   `GET /api/health/ready` returns `200` when SQL Server and the upload directory are healthy and `503` otherwise. Swagger is disabled in `Production`.

4. Stop with `docker compose down` (add `-v` only when you also want to delete the database, upload and key volumes).

Production notes:

- The compose file serves plain HTTP on `WEB_PORT`. For a public deployment put a TLS-terminating proxy in front, forward `X-Forwarded-Proto: https`, and set `CORS_ALLOWED_ORIGIN` to the public `https://` URL.
- Do not use `--create-db-if-missing` for an externally provisioned production database unless you intend the migrator to create it; the compose migrator image does pass it by default for a clean first start.
- To gate a release run `DatingWeb.Migrator --mode check --fail-on-pending` (exit code `2` = pending scripts).
- The Compose stack and Dockerfiles are validated statically, built in CI `docker-build-check`, and live-smoke-tested on `ubuntu-latest` by CI job `docker-compose-smoke` (`docker compose up -d --build --wait --wait-timeout 300 web`); running a local `docker compose up` requires Docker Engine/Desktop on your machine.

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

### Frontend lint, unit tests, and build

```powershell
cd src/FE/aura-of-intimacy
npm ci            # or npm install
npm run lint      # tsc --noEmit ("strict": true)
npm run test:unit # Vitest v5.1.2 + jsdom (31 tests across 6 files)
npm run build     # vite v6.4.6 production build (0 chunks > 500 kB)
```

Vitest unit test files (**31 / 31** passing): `permissions.test.ts` (8), `DatePlannerScreen.test.ts` (6), `dateTime.test.ts` (5), `sessionManager.test.ts` (5), `adapters.test.ts` (5), and `realtimeClient.test.ts` (2). `npm audit` and `npm audit --omit=dev` both report `0 vulnerabilities`.

### Playwright end-to-end tests

The Playwright E2E suite lives in `src/FE/aura-of-intimacy/e2e` and uses `@playwright/test` (Chromium, **17 / 17** tests across **7** specs, `0` skipped, `0` orphan DBs). Failure traces (`retain-on-failure`) and screenshots (`only-on-failure`) are written to `test-results/`, and the HTML report is written to `playwright-report/` (both git-ignored; video capture is disabled).

Specs included in `src/FE/aura-of-intimacy/e2e/`:

- `01-guest-demo-isolation.spec.ts` (1 test) — Guest Demo mode isolation (0 `/api/*` or `/hubs/*` requests).
- `02-auth-password-lifecycle.spec.ts` (2 tests) — Login, change-password session revocation, and forgot/reset password OTP flow.
- `03-couple-realtime-sync.spec.ts` (1 test) — Two-context Aura ID pairing and couple data synchronization (SignalR live sync + SPA views without F5 reload).
- `04-conflict-and-readonly-guards.spec.ts` (2 tests) — Piggy Bank `409` concurrency conflict handling and read-only past Couple History guards.
- `05-ops-rbac-and-governance.spec.ts` (5 tests) — RBAC route blocking & cold-load deep-link guards (`#/manager/reports`, `#/admin/users`), Manager report/ticket handling, Admin overview & invalid sub-tab hash normalization, OpsShell password change, self-lock prevention, and Audit Logs CSV export.
- `06-bundle-and-responsive.spec.ts` (4 tests) — Mobile (`390x844`), Tablet (`768x1024`, bottom-nav non-obscuring interactive controls across Guest Demo & authenticated tabs), & Desktop (`1440x900`) zero horizontal overflow, plus `AdminConsole`/`ManagerConsole` chunk isolation and lazy `vendor-signalr` verification.
- `07-rate-limit-and-resilience.spec.ts` (2 tests) — HTTP `429` (`COMMON_RATE_LIMITED` + `Retry-After`) friendly Vietnamese wait-seconds UX and `ChunkErrorBoundary` offline lazy-chunk failure recovery.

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

`.github/workflows/ci.yml` runs on every push / pull request to `main` with **5 jobs**:

1. **Backend Build & Unit Tests** (`backend-unit-and-build`) — .NET `8.0.x`, Release build of `DatingWeb.sln` (`0W/0E`), `DatingWeb.UnitTests` (**415** tests), full-solution NuGet vulnerability scan (`dotnet list src/BE/DatingWeb.sln package --vulnerable --include-transitive`), plus a **blocking Python `--format json` Critical/High CVE gate** across all 6 production & migrator `.csproj` files (**0 Critical/High CVEs**; pre-existing transitive High advisories remain confined to test projects).
2. **Backend SQL Integration Tests** (`backend-sql-integration`) — SQL Server `mcr.microsoft.com/mssql/server:2022-CU23-ubuntu-22.04` service container, `TEST_SQL_CONNECTION_STRING` pointing to `master`, then `DatingWeb.IntegrationTests` (**125** tests).
3. **Frontend Lint, Unit Tests & Build** (`frontend-verify`) — Node 22, `npm ci`, `npm run lint` (`"strict": true`), `npm run test:unit` (**31** Vitest tests across 6 files), `npm run build` (`vite v6.4.6`, `0` chunks > `500 kB`).
4. **Docker Image Build Check** (`docker-build-check`) — builds the `runtime-api`, `runtime-migrator` and non-root `web` images.
5. **Docker Compose Live Smoke** (`docker-compose-smoke`) — runs `docker compose config -q` and `docker compose up -d --build --wait --wait-timeout 300 web` on `ubuntu-latest` with a quoted ephemeral CI-only `.env` (including `SMTP_TIMEOUT_SECONDS=15`), verifying `migrator`/`db-init` exit-0, non-root UIDs, `web` port `8080`, 5 security headers + CSP, `/api/health` + `/api/health/ready` + `X-Correlation-Id`, `/swagger/index.html` `404` (via Nginx `location = /swagger` + `location ^~ /swagger/`), `>2 MB` login `413` vs `/api/files` 3 MB PNG upload `201`, `datingweb_app` DML-only permissions (`CREATE TABLE` rejected), `docker compose restart api` volume persistence, and `if: always()` `docker compose down -v`. *(Local Docker Compose live smoke is `BLOCKED` where Docker CLI is unavailable locally and runs in GitHub Actions CI.)*

## Engineering rules

- Avoid hardcoded business values: use enums, constants, `IOptions<T>`, seed data or lookup tables depending on whether a value is domain-stable or runtime-configurable.
- Do not hardcode roles, permissions, policies, statuses, limits, provider settings or reusable messages directly in controllers/services.
- Keep Domain entities clean; EF mapping and persistence details belong in Infrastructure. `DatingWeb.Contracts` contains DTOs only.
- Use `USER` as the only default end-user role code.
- Never commit secrets: `.env`, `appsettings.Local.json` and `.env.*` (except the `*.example` templates) are git-ignored.
- More backend documentation (scope, use cases, API contract, business rules, DB scripts) lives under `src/BE/docs`; see `src/BE/README.md` for the reading order.
