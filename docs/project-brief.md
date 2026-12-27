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

### Operations & Governance Workspaces (v1.0)

Alongside the couple companion experience, v1.0 includes permission-gated operational consoles within the same SPA:

- **Manager Operations (`#/manager`)**: operations dashboard, content report moderation queue, support ticket inbox, and shared content templates (food categories and milestone templates).
- **Admin Governance (`#/admin`)**: system overview, user management (with self-action guards), couple-disconnection arbitration, RBAC role-permission matrix, system settings, and audit logs with CSV/JSON export.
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

- `DatingWeb.Domain`: entities, enums, core business rules.
- `DatingWeb.Application`: interfaces, application constants (roles, policies, error codes), result types.
- `DatingWeb.Infrastructure`: EF Core, SQL Server (`app` schema), domain services, SMTP email delivery, local file storage, and SQL migration services.
- `DatingWeb.Api`: 27 API controllers, JWT authentication + `SecurityStamp` validation, 19 permission policies, SignalR `CoupleSyncHub` (`/hubs/couple-sync`), rate limiting (`429` + `Retry-After`), `ForwardedHeaders` reverse-proxy boundary, HSTS/security headers, Serilog structured logging with `X-Correlation-Id`, health/readiness endpoints (`/api/health`, `/api/health/ready`), and Development-only Swagger.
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

React 19, TypeScript 5.8, Vite 6, and Tailwind CSS v4 (`@tailwindcss/vite`) with `@microsoft/signalr` for realtime sync, `motion`, and `lucide-react`.

- Three workspaces (`#/app`, `#/manager`, `#/admin`) routed by backend-issued permissions, sharing `OpsShell` and a cross-role `ChangePasswordModal`.
- Route/modal code-splitting via `React.lazy` + `Suspense` (13 lazy chunks), `ChunkErrorBoundary`, and Vite `manualChunks` (`vendor-react`, `vendor-motion`, `vendor-signalr`, `vendor-icons`) so regular `USER` sessions never load `AdminConsole`.
- Packaged for staging/production behind Nginx (`nginx.conf`) with SPA fallback and reverse proxies for `/api/` and `/hubs/`.

### Database

SQL Server (`app` schema) managed with **versioned, idempotent SQL migration scripts** under `src/BE/docs/DB` (14 scripts total: `DB_DATINGWEB_V1.sql`, two pre-patches, and Migrations `01`–`11` through `2026-12-07-11-password-reset-tokens.sql`), tracked in `app.SchemaVersions` and executed via `DatingWeb.Migrator` (EF Core Code First migrations are intentionally not used).

Original MVP tables (all implemented) plus v1.0 operational tables:

- Core couple MVP: `Users`, `UserProfiles`, `Couples`, `CoupleMembers`, `Memories`, `MemoryImages`, `MemoryTags`, `FoodCategories`, `FoodItems`, `FoodRouletteSpins`, `DatePlans`, `DatePlanLocations`, `DatePlanActivities`, `DatePlanChecklistItems`, `DatePlanDiaryNotes`, `PiggyBankGoals`, `PiggyBankTransactions`.
- Lifecycle, auth & operations: `PendingRegistrations`, `RefreshTokens`, `PasswordResetTokens`, `CoupleInvitations`, `CoupleDisconnectionRequests`, `CoupleHeroSyncRequests`, `CoupleSettings`, `MilestoneTemplates`, `CoupleMilestones`, `Files`, `IdempotencyRecords`, `Notifications`, `NotificationSettings`, `Reports`, `ReportNotes`, `SupportTickets`, `SupportTicketMessages`, `Roles`, `Permissions`, `UserRoles`, `RolePermissions`, `AppSettings`, `LookupTypes`, `LookupValues`, `AuditLogs`, `Plans`, `UserSubscriptions`, `SchemaVersions`.

## Delivery Progression (v1.0 Complete)

All initial MVP delivery milestones and v1.0 operational milestones are implemented:

1. Core UI design system and primary couple user flow (Modern Romantic theme).
2. SQL Server schema V1 and versioned migrations 01–11 (`DatingWeb.Migrator`).
3. .NET 8 Clean Architecture solution (`Domain`, `Contracts`, `Application`, `Infrastructure`, `Api`, `Migrator`).
4. Authentication (email OTP registration, JWT + refresh-token rotation, forgot/reset/change password with `SecurityStamp` revocation), user profile, and Aura ID.
5. Couple invitations, pairing, realtime SignalR sync, disconnection workflow, and read-only couple history.
6. Central dashboard, days-together counter, and upcoming milestones.
7. Memory Map and authenticated private file storage (`/api/files/{id}/content`).
8. Food Roulette and spin history (with `Idempotency-Key` support).
9. Date Planner (activities, checklists, budget, locations, diary notes).
10. Piggy Bank goals and manual ledger (optimistic concurrency via `RowVersion` + idempotency).
11. Phase 3 Manager & Admin consoles, moderation, support tickets, RBAC matrix, settings, and audit log exports.
12. Security hardening (rate limiting, `ForwardedHeaders`, HSTS/security headers, DataProtection persistence, readiness health checks), Serilog structured observability, FE code-splitting, Docker Compose stack, GitHub Actions CI, and Playwright E2E suite.

## Current Project State (v1.0)

- **`src/BE`**: .NET 8 Clean Architecture solution with 6 source projects (`Domain`, `Contracts`, `Application`, `Infrastructure`, `Api`, `Migrator`), 27 API controllers, SignalR hub `/hubs/couple-sync`, 14 SQL scripts (V1 through Migration 11), `DatingWeb.UnitTests` (294 unit tests), and `DatingWeb.IntegrationTests` (111 SQL Server integration tests).
- **`src/FE/aura-of-intimacy`**: React 19 + Vite 6 + Tailwind CSS v4 SPA with 3 role workspaces (`USER`, `MANAGER`, `ADMIN`), isolated Guest Demo mode, 13 lazy-loaded code-split modules, Nginx container configuration, and Playwright E2E test suite (`e2e/`).
- **DevOps & CI**: Root `docker-compose.yml` (`sqlserver`, `migrator`, `api`, `web`) with `.env.example`, plus `.github/workflows/ci.yml` covering BE build/unit tests, SQL Server integration tests, FE lint/build, and Docker image builds.
