# DatingWeb Project Brief

## Core Goal

Build a romantic companion application that helps couples nurture their relationship by counting days together, saving memories, and planning their future together.

## Main Features

### Aura Connection

Users connect as a couple through a unique account ID (`AURA-XXXXXX`). Before connection, the app shows a warm invitation flow. After connection, it shows both names and a real-time days-together counter.

### Central Dashboard

The dashboard is the heart of the product. It shows:

- Number of days together.
- Upcoming relationship milestones.
- Quick summaries for shared plans and finances.
- Shortcuts into memories, dates, food decisions, and savings.

### Memory Map

Save places the couple has visited and future dream destinations. Each memory can include a name, location, date, images, type, visibility, and short note.

### Food Roulette

Help answer "What should we eat today?" by randomly selecting from both partners' favorite foods, with spin history and category filtering.

### Date Planner

Create detailed date plans with time, places, activities, checklist items, budget, preparation notes, and post-date diary notes.

### Piggy Bank

Track progress toward shared saving goals such as travel, shopping, or special dates using an append-only manual ledger (contributions, withdrawals, and adjustments) with optimistic concurrency protection.

### Operations & Governance Workspaces (v1.0 / v1.0.1)

Alongside the couple companion experience, v1.0.1 includes permission-gated operational consoles within the same SPA:

- **Manager Operations (`#/manager`)**: operations dashboard, content report moderation queue, support ticket inbox, and shared content templates (food categories and milestone templates).
- **Admin Governance (`#/admin`)**: system overview, user management (with self-action guards and dynamic role filter via `adminApi.getRolesMatrix()`), couple-disconnection arbitration, RBAC role-permission matrix, system settings, and audit logs with CSV/JSON export.
- **Guest Demo Mode**: client-side preview mode isolated from authenticated sessions and making zero backend API calls.

## Design Direction

- Language: Modern Romantic.
- Color: cream base with pastel pink and warm peach accents.
- Feeling: soft, intimate, warm, elegant.
- UI: rounded surfaces, gentle cards, romantic imagery, clear emotional hierarchy.
- Typography direction: Playfair Display or a similar elegant display font for key headings.

## Technical Decisions

### Backend

C# / ASP.NET Core / .NET 8 with Clean Architecture (mirroring the separation used in CinemaSystem), plus a dedicated SQL migration CLI:

- `DatingWeb.Domain`: entities (`44`), enums (`23`), core business rules.
- `DatingWeb.Application`: interfaces (`IDatabaseReadinessProbe`, `IReportService`, `ISupportTicketService`, etc.), application constants (roles, policies, error codes), result types (`Microsoft.Extensions.DependencyInjection.Abstractions 8.0.2`, `0` `Microsoft.AspNetCore.*`).
- `DatingWeb.Infrastructure`: EF Core (`44/44` tables, `74/74` indexes, `18/18` CHECK constraints, `76/76` FKs synced with `0` schema drifts), SQL Server (`app` schema), domain services, `MailKit 5.2.1` + `MimeKit.Core 5.2.1` SMTP email delivery (`SmtpTimeoutSeconds = 15` clamped `1..120`, `.ValidateOnStart()`, end-to-end PII/secret scrubbing across `SmtpEmailSender` & `AuthService`), local file storage, and SQL migration services.
- `DatingWeb.Api`: 27 API controllers (`AuthController : ApiControllerBase`, `0` direct `SqlClient`/`DbContext` via `IDatabaseReadinessProbe`), JWT authentication + `SecurityStamp` validation + `PasswordMaxLength = 128`, 19 permission policies + purpose-level RBAC on `POST /api/files` + BOLA guard on `POST /api/reports` (`User`), SignalR `CoupleSyncHub` (`/hubs/couple-sync`), 5 rate-limiting policies (`auth-login`, `auth-otp`, `aura-lookup`, `file-upload`, `couple-invitations` `10/3600s` → `429` + `Retry-After`), Kestrel `2 MiB` default + dynamic `/api/files` cap, `ForwardedHeaders` reverse-proxy boundary, HSTS/security headers, Serilog structured logging with `X-Correlation-Id`, health/readiness endpoints (`/api/health`, `/api/health/ready`), and Development-only Swagger.
- `DatingWeb.Contracts`: request and response DTOs and `ApiResponse<T>` envelopes shared at API boundaries.
- `DatingWeb.Migrator`: standalone CLI (`--mode check|apply`) for safe, idempotent, lock-serialized SQL migrations in local, CI, and Docker/Production environments.

### Engineering Rules

The project avoids hardcoded business values so the system can be extended safely.

Do not hardcode:

- Role names, role IDs, policy names, and permission codes directly in controllers or services.
- Business statuses such as invitation status, couple status, date plan status, payment/subscription status, and notification status as raw strings.
- Limits such as invitation expiry days, maximum memories, maximum uploaded files, token expiry, and file size.
- User-facing response messages that may need reuse or localization.
- External settings such as JWT, SQL Server connection strings, file storage, email, AI provider, or payment provider.

Preferred approach:

- Use `enum` for stable domain states.
- Use constants for internal policy/claim/role codes (`USER` is the default end-user role alongside `MANAGER` and `ADMIN`).
- Use `IOptions<T>` (with `ValidateOnStart`) for configurable runtime values.
- Use seed data or lookup tables for values that admins may manage later.
- Keep controller code free from raw business strings and magic numbers.
- Keep EF/database mapping in Infrastructure, while Domain entities hold the core business model.

### Frontend

React 19, TypeScript 5.8 (`"strict": true`), Vite 6 (`vite@6.4.6`), and Tailwind CSS v4 (`@tailwindcss/vite` & `@vitejs/plugin-react` in `devDependencies`, `0` npm vulnerabilities) with dynamically loaded `@microsoft/signalr` for realtime sync, `motion`, `lucide-react`, Vitest v5.1.2 (`jsdom`), and Playwright.

- **28** `.tsx` components across three workspaces (`#/app`, `#/manager`, `#/admin`) routed by backend-issued permissions, sharing `OpsShell` and a cross-role `ChangePasswordModal`, using **3 local SVGs** in `public/images/` (`0` external Google CDN URLs).
- Route/modal code-splitting via **13** `createRetryableLazy` modules + `Suspense`, `ChunkErrorBoundary`, and Vite `manualChunks` (`vendor-react` max `193.81 kB`, `vendor-motion` `128.88 kB`, lazy `vendor-signalr` `63.82 kB` NOT preloaded in `dist/index.html`, `vendor-icons` `37.86 kB`) — `0` chunks > `500 kB`, initial Landing JS **`383.36 kB`**, and regular `USER` sessions never load `AdminConsole` (`58.59 kB`) or `ManagerConsole` (`58.37 kB`).
- Packaged for staging/production behind non-root Nginx (`nginxinc/nginx-unprivileged:1.27-alpine`, container port `8080`, `nginx.conf`) with SPA fallback, CSP & 5 HTTP security headers, `location = /swagger` + `location ^~ /swagger/` proxied to `api` (`404` in Production), `2m` / `52m` (`/api/files`) body limits, and reverse proxies for `/api/` and `/hubs/`.

### Database

SQL Server (`app` schema) managed with **versioned, idempotent SQL migration scripts** under `src/BE/docs/DB` (**15 scripts total**: `DB_DATINGWEB_V1.sql`, two pre-patches, and Migrations `01`–`12` through `2027-01-01-12-refresh-token-hash-index-and-report-guard.sql` adding `UX_RefreshTokens_TokenHash` and `UX_Reports_OpenTargetPerReporter`), tracked in `app.SchemaVersions` and executed via `DatingWeb.Migrator` (EF Core Code First migrations are intentionally not used). EF Core metadata is synced 100% with the SQL scripts (`44/44` tables, `74/74` indexes, `18/18` CHECK constraints, `76/76` FKs, `0` drifts).

Original MVP tables (all implemented) plus v1.0 / v1.0.1 operational tables:

- Core couple MVP: `Users`, `UserProfiles`, `Couples`, `CoupleMembers`, `Memories`, `MemoryImages`, `MemoryTags`, `FoodCategories`, `FoodItems`, `FoodRouletteSpins`, `DatePlans`, `DatePlanLocations`, `DatePlanActivities`, `DatePlanChecklistItems`, `DatePlanDiaryNotes`, `PiggyBankGoals`, `PiggyBankTransactions`.
- Lifecycle, auth & operations: `PendingRegistrations`, `RefreshTokens`, `PasswordResetTokens`, `CoupleInvitations`, `CoupleDisconnectionRequests`, `CoupleHeroSyncRequests`, `CoupleSettings`, `MilestoneTemplates`, `CoupleMilestones`, `Files`, `IdempotencyRecords`, `Notifications`, `NotificationSettings`, `Reports`, `ReportNotes`, `SupportTickets`, `SupportTicketMessages`, `Roles`, `Permissions`, `UserRoles`, `RolePermissions`, `AppSettings`, `LookupTypes`, `LookupValues`, `AuditLogs`, `Plans`, `UserSubscriptions`, `SchemaVersions`.

## Delivery Progression (Release Gate v1.0.1 Complete)

All MVP, operational, security hardening, Hotfix v1.0.1 (`83ac564` / `7efb043`, baseline `main @ c4f4f9d`), and Release Gate v1.0.1 (`OPS-P2-01..04` & `FE-P2-01..03`) milestones are implemented and verified:

1. Core UI design system and primary couple user flow (Modern Romantic theme).
2. SQL Server schema V1 and versioned migrations `01`–`12` (**15** SQL scripts via `DatingWeb.Migrator`).
3. .NET 8 Clean Architecture solution (`Domain`, `Contracts`, `Application`, `Infrastructure`, `Api`, `Migrator`) with `0` `Microsoft.AspNetCore.*` in `Application` and `IDatabaseReadinessProbe` decoupling in `Api`.
4. Authentication (email OTP registration via `MailKit 5.2.1` + PII scrubbing, JWT + refresh-token rotation + `UX_RefreshTokens_TokenHash`, forgot/reset/change password with `PasswordMaxLength = 128` and `SecurityStamp` revocation), user profile, and Aura ID.
5. Couple invitations (rate-limited `10/3600s`), pairing, realtime SignalR sync (lazy-loaded on FE), disconnection workflow, and read-only couple history.
6. Central dashboard (`CanUseUserApp`), days-together counter, and upcoming milestones.
7. Memory Map and authenticated private file storage (`POST /api/files` purpose-level RBAC, `GET /api/files/{id}/content`).
8. Food Roulette and spin history (with `Idempotency-Key` support).
9. Date Planner (activities, checklists, budget, locations, diary notes).
10. Piggy Bank goals and manual ledger (optimistic concurrency via `RowVersion` + aggregate-specific `*_CONCURRENCY_CONFLICT` codes + idempotency).
11. Phase 3 Manager & Admin consoles, moderation, support tickets, RBAC matrix, settings, and audit log exports.
12. Phase 5 & Release Gate v1.0.1 hardening: 5 rate-limiting policies, `ForwardedHeaders`, HSTS/security headers/CSP, Kestrel `2 MiB` + dynamic `/api/files` cap, DataProtection persistence, readiness health checks, Serilog structured JSON observability, least-privilege SQL runtime login (`datingweb_app`), FE code-splitting + lazy SignalR + Vitest + expanded Playwright E2E, 5-service Docker Compose stack, and 5-job GitHub Actions CI with blocking CVE gate & Compose live smoke test.

## Current Project State (Release Gate v1.0.1 — 588 / 588 Tests PASS)

- **`src/BE`**: .NET 8 Clean Architecture solution with 6 source projects (`Domain`, `Contracts`, `Application`, `Infrastructure`, `Api`, `Migrator`), 27 API controllers (`125` endpoints), SignalR hub `/hubs/couple-sync`, **15** SQL scripts (V1 through Migration 12, `0` EF/SQL drifts), `MailKit 5.2.1`, **`0` Critical/High NuGet CVEs** across all 6 production/migrator projects (blocking CI gate), `DatingWeb.UnitTests` (**415 / 415** unit tests, `0W/0E` Release build), and `DatingWeb.IntegrationTests` (**125 / 125** SQL Server integration tests).
- **`src/FE/aura-of-intimacy`**: React 19 + TypeScript 5.8 (`"strict": true`) + Vite 6 (`vite@6.4.6`) + Tailwind CSS v4 SPA with **`0` npm vulnerabilities**, 3 role workspaces (`USER`, `MANAGER`, `ADMIN`, **28** components), isolated Guest Demo mode, **13** `createRetryableLazy` modules + lazy `vendor-signalr` (`383.36 kB` initial Landing JS, max chunk `193.81 kB`), non-root Nginx container (`port 8080`), **31 / 31** Vitest unit tests (`6` files), and **17 / 17** Isolated Playwright E2E tests (`7` specs, `0` skipped, `0` orphan DBs).
- **DevOps & CI**: Root 5-service `docker-compose.yml` (`sqlserver`, `migrator`, `db-init`, `api`, `web`) with `.env.example` (including `SMTP_TIMEOUT_SECONDS=15`), plus 5-job `.github/workflows/ci.yml` (`backend-unit-and-build` with blocking prod/migrator CVE gate, `backend-sql-integration` on SQL Server `2022-CU23-ubuntu-22.04`, `frontend-verify` with `npm run test:unit`, `docker-build-check`, and `docker-compose-smoke`). Only local Docker CLI smoke & Staging SMTP live credentials remain environment-blocked locally (covered by CI `docker-compose-smoke` and the Staging SMTP Smoke Runbook). Next milestone: **Phase 4 / v2.0** (Monetization, Horizontal Scale, UI/UX v2).
