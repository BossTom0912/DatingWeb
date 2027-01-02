# DatingWeb Backend (v1.0.1)

Backend for DatingWeb / Aura of Intimacy using .NET 8, Clean Architecture, and versioned SQL Server migrations (baseline `main @ c4f4f9d` following merged Hotfix v1.0.1 `83ac564` / `7efb043` and Release Gate v1.0.1 `OPS-P2-01..04` & `FE-P2-01..03` — **588 / 588** full-repo automated tests PASS).

## Structure

```text
DatingWeb.Api             API host, 27 controllers (AuthController : ApiControllerBase), IDatabaseReadinessProbe (0 direct SqlClient/DbContext), SignalR hub, security/observability middleware
DatingWeb.Application     use cases, interfaces (0 Microsoft.AspNetCore.*; uses Microsoft.Extensions.DependencyInjection.Abstractions 8.0.2), application constants
DatingWeb.Domain          entities (44), enums (23), core business rules
DatingWeb.Infrastructure  EF Core + SQL Server (`app`), services, MailKit 5.2.1 + MimeKit.Core 5.2.1 SMTP, local file storage, SQL migration runner (44/44 tables, 74/74 indexes, 18/18 CHECKs, 76/76 FKs, 0 drifts)
DatingWeb.Contracts       request/response DTOs and ApiResponse<T>
DatingWeb.Migrator        Production/Docker SQL migration CLI (--mode check|apply)
tests/DatingWeb.UnitTests         xUnit unit tests (415 / 415 verified PASS, 0W/0E Release build)
tests/DatingWeb.IntegrationTests  xUnit SQL Server integration tests (125 / 125 verified PASS)
```

## Rules

- Domain entities stay in `DatingWeb.Domain`.
- EF Core `DbContext` and Fluent API mappings live in `DatingWeb.Infrastructure`.
- API endpoints live in `DatingWeb.Api`, not in `DatingWeb.Contracts`.
- Contracts contains DTOs only.
- Do not hardcode roles, permissions, policies, status strings, limits, providers, or reusable messages in controllers/services. Read runtime business settings via `IAppSettingReader` and static configuration via `IOptions<T>`.
- Use `TimeProvider` instead of direct `DateTime.UtcNow` for deadline/expiry/cooldown logic.
- Use `USER` as the only default end-user role code. Do not introduce a `CUSTOMER` role.
- Backend documents are tracked under `docs/`.
- Backend business rules are tracked in `docs/backend-business-rules-v1.md`.
- Requirement document is tracked at `docs/requirement/DatingWeb_Requirement_Document_V1.docx`.
- Database schema is managed by **15 versioned SQL scripts** under `docs/DB/` (`DB_DATINGWEB_V1.sql`, 2 pre-patches, and `docs/DB/migrations/01..12` through `2027-01-01-12-refresh-token-hash-index-and-report-guard.sql`) — EF Core migrations are not used.

## Build, Migrate & Test

```powershell
dotnet restore DatingWeb.sln
dotnet build DatingWeb.sln --configuration Release --nologo

# Check or apply all 15 SQL scripts via DatingWeb.Migrator
$env:ConnectionStrings__DefaultConnection = "Server=localhost;Database=DatingWebDb;Trusted_Connection=True;TrustServerCertificate=True;Encrypt=False"
dotnet run --project src/DatingWeb.Migrator -- --mode check --scripts-path docs/DB
dotnet run --project src/DatingWeb.Migrator -- --mode apply --create-db-if-missing --scripts-path docs/DB

# Run Unit & SQL Integration tests (Release)
dotnet test tests/DatingWeb.UnitTests/DatingWeb.UnitTests.csproj --configuration Release --no-build --verbosity minimal
$env:TEST_SQL_CONNECTION_STRING = "Server=localhost;Database=master;Trusted_Connection=True;TrustServerCertificate=True;"
dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --configuration Release --no-build --verbosity minimal
```

## v1.0.1 Security & Runtime Baseline

- **Auth & Password Hardening**: `PasswordMaxLength = 128` enforced pre-hashing (`Register`, `Login`, `ResetPassword`, `ChangePassword`); refresh-token reuse rotates `SecurityStamp` and emits SignalR `SessionRevoked`; `UX_RefreshTokens_TokenHash` (Migration 12) prevents full-table scans under `Serializable`.
- **RBAC, Rate Limiting & BOLA**: `DashboardController` requires `CanUseUserApp`; `POST /api/files` enforces purpose-level RBAC (`403 AUTH_PERMISSION_REQUIRED`); `POST /api/couple-invitations` is rate-limited (`10 req / 3600s` -> `429 COMMON_RATE_LIMITED`); `POST /api/reports` (`TargetType = User`) enforces BOLA (`404 REPORT_TARGET_NOT_FOUND`) and `UX_Reports_OpenTargetPerReporter` (Migration 12).
- **Concurrency & Payload Caps**: 5 additional aggregate-specific `*_CONCURRENCY_CONFLICT` codes (`COUPLE_`, `DATE_PLAN_`, `FOOD_ITEM_`, `MEMORY_`, `FILE_`); Kestrel defaults to `2 MiB` with dynamic `/api/files` sizing aligned to `File.MaxUploadSizeMb`; Docker API runtime uses least-privilege SQL login `datingweb_app` (DML on schema `app` only).
- **Logging & SMTP Safety**: Serilog `CompactJsonFormatter` in Production with `X-Correlation-Id`; `MailKit 5.2.1` + `MimeKit.Core 5.2.1` (`SmtpTimeoutSeconds = 15`, clamped `1..120`, `.ValidateOnStart()`, wired via `SMTP_TIMEOUT_SECONDS` in `docker-compose.yml`/`.env.example`/`appsettings.json`, STARTTLS `587` & implicit SSL `465`) executes outbound SMTP outside SQL transactions/`sp_getapplock` and scrubs raw recipient email (`u***@domain.com`), SMTP passwords, and OTPs end-to-end across `SmtpEmailSender` (including disconnect & sanitized rethrown exceptions) and `AuthService` logs.
- **Clean Architecture, Schema Sync & Vulnerability Gate**: `DatingWeb.Application` uses `Microsoft.Extensions.DependencyInjection.Abstractions 8.0.2` (`0` `Microsoft.AspNetCore.*`); `ReadinessHealthService` delegates DB probing to `IDatabaseReadinessProbe` (`timeoutSeconds` clamped `1..30`); `ManagerContentService` injects `IReportService` & `ISupportTicketService`; EF Core configurations match all 15 SQL scripts (`44/44` tables, `74/74` indexes, `18/18` CHECK constraints, `76/76` FKs, `PendingRegistrations` defaults, **`0` drifts**). CI enforces a blocking Python `--format json` NuGet CVE gate across all 6 production/migrator projects (**`0` Critical/High CVEs**; pre-existing transitive High advisories remain confined to test projects). Full-repo verified suite: **415** BE Unit + **125** BE SQL Int. + **31** FE Vitest + **17** Playwright E2E = **588 / 588 PASS**.

If PowerShell blocks NuGet user config under the sandbox, run restore/build from a normal terminal.

## Local Configuration

Do not commit real secrets or machine-specific connection strings.

For local SQL Server setup, copy:

```text
src/DatingWeb.Api/appsettings.Local.example.json
```

to:

```text
src/DatingWeb.Api/appsettings.Local.json
```

Then update the local file for your machine. `appsettings.Local.json` is ignored by git.

For Gmail OTP delivery, keep the app password only in `appsettings.Local.json` or user secrets. The local example contains the required `EmailVerification` section; use `smtp.gmail.com`, port `587`, TLS enabled, and an app password generated from the sender's Google account. Do not use the regular Gmail password and do not commit the app password.

The committed `appsettings.json` and `appsettings.Development.json` intentionally keep `ConnectionStrings:DefaultConnection` empty.

## Documentation Reading Order

The approved 17/11/2026 Phase 1/2 decisions are recorded in [approved decisions](docs/implementation/approved-decisions-phase12.md). They supersede the corresponding draft V1 rules below; approval does not imply implementation or test completion. Gemini delivery prompts/reports live in `src/BE/AgentReport/README.md` (local-only, git-ignored), starting from G00 to reconcile the detailed contract before coding.

Read backend documents in this order before implementation:

1. `docs/mvp-scope-v1.md`
2. `docs/use-cases-detail-v1.md`
3. `docs/api-contract-v1.md`
4. `docs/acceptance-criteria-v1.md`
5. `docs/error-code-standard-v1.md`
6. `docs/non-functional-requirements-v1.md`
7. `docs/traceability-matrix-v1.md`
8. `docs/role-permission-baseline-v1.md`
9. `docs/backend-business-rules-v1.md`
10. `docs/DB/DB_DATINGWEB_V1.sql`
11. `docs/requirement/DatingWeb_Requirement_Document_V1.docx`

## GitHub Safety Checklist

- Do not commit `.vs/`, `bin/`, `obj/`, `*.user`, logs, `.env`, or local appsettings files.
- Keep generated documentation under `docs/`.
- Keep database scripts under `docs/DB/`.
- Keep real credentials in local config, user-secrets, environment variables, or deployment secrets.
- Run `dotnet build DatingWeb.sln` before pushing.
