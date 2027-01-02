# DatingWeb Non-Functional Requirements V1 (Synced v1.0.1)

> Delivery update 02/01/2027 (**v1.0.1 — Release Gate Complete (`OPS-P2-01..04` & `FE-P2-01..03`)**): Hotfix v1.0.1 BE/Ops (`83ac564`) and FE (`7efb043`) merged on `main` (baseline `c4f4f9d`), plus full Release Gate v1.0.1 (`OPS-P2-01..04` & `FE-P2-01..03`), delivering Migration 12 (`UX_RefreshTokens_TokenHash`, `UX_Reports_OpenTargetPerReporter`), `CoupleInvitations` rate limit (`10 req / 3600s`), purpose-level RBAC on `POST /api/files`, BOLA guard on `Report.User`, `PasswordMaxLength = 128`, 5 aggregate-specific `*_CONCURRENCY_CONFLICT` codes, Kestrel `2 MiB` + dynamic `/api/files` limit, Nginx non-root `8080` + CSP + `location = /swagger` & `location ^~ /swagger/` proxy (`404` in Prod), least-privilege SQL login `datingweb_app`, `MailKit 5.2.1` + end-to-end PII/secret scrubbing (`SmtpTimeoutSeconds = 15` clamped `1..120`, `.ValidateOnStart()`, wired via `SMTP_TIMEOUT_SECONDS`), Clean Architecture decoupling & EF/SQL drift sync (`44/44` tables, `74/74` indexes, `18/18` CHECKs, `76/76` FKs, `0` drifts), FE lazy `vendor-signalr` (`383.36 kB` Landing JS, `0` npm vulnerabilities, `vite@6.4.6`), and 5-job CI (`docker-compose-smoke` + `npm run test:unit` + blocking prod/migrator NuGet CVE gate). Verified suite (**588 / 588 PASS**): **`0W/0E` Release Build**, **`415/415` BE UnitTests**, **`125/125` SQL IntegrationTests**, **`31/31` FE Vitest UnitTests** (`6` files), **`17/17` Isolated Playwright E2E** (`7` specs, `0` skipped, `0` orphan DBs), **`0` Critical/High CVEs** in all 6 production/migrator projects, and **`0` npm vulnerabilities** (local Docker CLI & staging SMTP live smoke recorded honestly as `BLOCKED`).
>
> Delivery update 17/11/2026: [approved decisions](implementation/approved-decisions-phase12.md) and the [review checklist](implementation/review-checklist-phase12.md) require SQL Server integration/race tests, atomic audit/notification, authorized private-file reads and isolated test databases. Build success is not business/E2E evidence. Gemini delivery notes live in `src/BE/AgentReport/README.md` (local-only, git-ignored).

Created date: 2026-07-12
Last updated: 2027-01-02
Owner: Tom
Status: v1.0.1 Release Gate Complete (`0W/0E`, 415 BE Unit, 125 SQL Int., 31 FE Vitest, 17 Playwright E2E = 588/588 PASS)

## 1. Purpose

This document defines quality attributes for DatingWeb. Functional requirements describe what the system does. Non-functional requirements define how safely, reliably, and maintainably it must do it.

## 2. Security Requirements

### NFR-SEC-01 Authentication

- API endpoints are private by default unless explicitly marked anonymous.
- Anonymous endpoints in v1.0.1: `register`, `verify-email`, `resend-email-verification`, `login`, `refresh`, `forgot-password`, `reset-password`, `/api/health`, `/api/health/ready`.
- Access token should be short-lived (`AccessTokenMinutes = 15` default).
- Access token must be a real signed JWT (`SigningKey >= 32 bytes`, `SecurityStamp` claim validated).
- JWT issuer, audience, signing key, expiry, and clock skew must be configurable.
- Refresh token must be rotated on every refresh (`UX_RefreshTokens_TokenHash` enforces unique hash lookup).
- Reuse of revoked refresh token must revoke all active refresh tokens of the user, rotate `SecurityStamp`, invalidate active sessions, and emit SignalR `SessionRevoked`.

### NFR-SEC-02 Password Storage & Length Guard

- Store password hash only (`IPasswordHasher<User>` / PBKDF2).
- Never store raw password.
- Enforce `PasswordMinLength = 8` (non-whitespace) and `PasswordMaxLength = 128` across `Register`, `Login` (fast-fail `InvalidCredentials` before PBKDF2 to prevent CPU DoS), `ResetPassword`, and `ChangePassword`.
- Password policy must be configurable via `AuthOptions`.

### NFR-SEC-03 Authorization & BOLA Guards

- Use role/permission constants and policies (`USER`, `MANAGER`, `ADMIN`; 19 permission policies).
- Do not hardcode role strings in controllers/services.
- `DashboardController` enforces `[Authorize(Policy = AuthPolicies.CanUseUserApp)]`.
- `POST /api/files` enforces purpose-level RBAC (`Avatar` → `CanManageOwnProfile`, `MemoryImage` → `CanManageOwnMemories`, `DatePlanCover` → `CanManageOwnDatePlans`, `CoupleHeroBackground` → `CanManageOwnCouple`, `SupportAttachment` → `CanCreateSupportTicket` / `CanManageSupportTickets`; unauthorized → `403 AUTH_PERMISSION_REQUIRED`).
- `POST /api/reports` with `TargetType = User` enforces BOLA guard: only current/former couple partners or users with invitation history can be reported (`404 REPORT_TARGET_NOT_FOUND` otherwise, preventing user GUID enumeration).
- USER can only access own account and active/history couple data where they are a member.
- MANAGER and ADMIN access must be explicitly policy-protected (`Staff Evidence Scoping` restricts `SupportAttachment` reads to valid cases).

### NFR-SEC-04 Sensitive Data & PII Log Masking

Never log or store in audit before/after JSON or Serilog/SMTP logs:

- Raw password or password hash.
- Raw refresh/access token (including SignalR `?access_token=` query string).
- OTP/verification secret.
- Raw SMTP/DB connection credentials or payment/provider credential.
- Raw recipient email PII in error logs (scrubbed end-to-end as `u***@domain.com` across `SmtpEmailSender`, including disconnect & sanitized rethrown exceptions, and `ErrorType`-only logs in `AuthService`).
- Full file binary/base64.

### NFR-SEC-05 Rate Limiting

Implemented rate-limit policies (`RateLimitingOptions` via `IOptions<RateLimitingOptions>`, returning `429 COMMON_RATE_LIMITED` + `Retry-After` exposed in CORS):

- `auth-login`: `10` requests per `60s` per client IP (`POST /api/auth/login`, `/refresh`).
- `auth-otp`: `5` requests per `60s` per client IP (`register`, `verify-email`, `resend-email-verification`, `forgot-password`, `reset-password`).
- `aura-lookup`: `15` requests per `60s` per `UserId` (fallback IP).
- `file-upload`: `20` requests per `60s` per `UserId`.
- `couple-invitations`: `10` requests per `3600s` per `UserId` (`POST /api/couple-invitations`).

Values are configurable in `appsettings.json` / environment variables.

### NFR-SEC-06 Transport, Container & Least-Privilege Database Hardening

- **Kestrel & Nginx body limits**: Kestrel defaults `MaxRequestBodySize = 2 MiB` (`2,097,152` bytes) for all API routes and dynamically raises `POST /api/files` to `File.MaxUploadSizeMb` (up to `50 MB` + `1 MB` multipart overhead). Nginx sets `client_max_body_size 2m` globally and `52m` on `^/api/files/?$`.
- **Non-root containers & HTTP Security Headers**: `api` runs non-root (`UID 1654`); `web` runs `nginxinc/nginx-unprivileged:1.27-alpine` on container port `8080`. Responses enforce `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: strict-origin-when-cross-origin`, `Permissions-Policy`, `HSTS` (non-Development), and `Content-Security-Policy` (on Nginx static SPA locations). `ForwardedHeaders` trusts only `KnownProxies`/`KnownNetworks` (`172.28.0.0/24` in Docker Compose).
- **Least-Privilege SQL Runtime**: `api` connects with `datingweb_app` granted DML-only (`SELECT, INSERT, UPDATE, DELETE`) on schema `app` (zero DDL privileges); `sa` is restricted to `migrator` and `db-init`.
- **SMTP Non-Blocking Boundary & MailKit**: Outbound SMTP uses `MailKit 5.2.1` (`MimeKit.Core 5.2.1`) with real `CancellationToken` propagation, `ResolveSecureSocketOptions` (`465` implicit SSL/TLS, `587` STARTTLS), bounded timeout (`SmtpTimeoutSeconds = 15` default, clamped `1..120`, `.ValidateOnStart()`, exposed via `SMTP_TIMEOUT_SECONDS`), and executes outside SQL transactions and `sp_getapplock`. End-to-end PII/secret scrubbing covers `SmtpEmailSender` (including `disconnectException`, `InnerException`/`AggregateException`, and sanitized rethrown exceptions) and `AuthService` (`ErrorType`-only logs) so 0 raw email, password, or OTP can leak.
- **Nginx `/swagger` Production Guard & CI Smoke**: Nginx explicitly proxies `location = /swagger` and `location ^~ /swagger/` to `http://api:8080` so `/swagger/index.html` returns `404` in Production instead of SPA `200`; CI `docker-compose-smoke` validates all containers (`up -d --build --wait --wait-timeout 300 web`), `migrator`/`db-init` exit-0, 5 security headers + CSP, body limits, and `datingweb_app` DML-only grants (`CREATE TABLE` rejected).
- **Dependency Vulnerability Gates (NuGet & npm)**: CI `backend-unit-and-build` runs a blocking Python `--format json` NuGet CVE gate across all 6 production/migrator projects (`Api`, `Application`, `Domain`, `Infrastructure`, `Contracts`, `Migrator`) reporting **0 Critical/High CVEs** (pre-existing transitive High advisories remain confined to test projects: `DatingWeb.UnitTests` and `DatingWeb.IntegrationTests`). On Frontend (`src/FE/aura-of-intimacy`), both `npm audit` and `npm audit --omit=dev` report **0 vulnerabilities** (`vite@6.4.6`, `ws@7.5.16`, `semver@6.3.2`; `@tailwindcss/vite` and `@vitejs/plugin-react` in `devDependencies`).

## 3. Privacy Requirements

### NFR-PRI-01 Couple Privacy

Couple data is private to active or historical members of that couple.

Protected couple data includes:

- Memories.
- Date plans.
- Food items.
- Piggy bank goals.
- Diary notes.
- Notifications related to the couple.

### NFR-PRI-02 Data Visibility After Disconnect

After disconnect:

- Former members can read history.
- Former members cannot create new shared records under the disconnected couple.
- Admin access should be audit-logged.

### NFR-PRI-03 Aura ID Privacy

Aura ID lookup should return minimal public profile information:

- User display name.
- Avatar URL if public enough for invite confirmation.
- Aura ID.

It must not return:

- Email.
- Phone.
- User internal ID unless needed by API and authorized.
- Relationship/couple history.

## 4. Performance Requirements

### NFR-PERF-01 API Latency

Target for normal MVP endpoints on local/dev-grade data:

- P95 under 500 ms for simple reads.
- P95 under 1000 ms for writes with transaction.
- File upload depends on size and storage provider.

### NFR-PERF-02 Pagination

All list endpoints must use pagination.

Default:

- `pageNumber = 1`
- `pageSize = 20`
- max page size = 100 unless endpoint-specific config overrides.

### NFR-PERF-03 Query Safety

- No unbounded list query.
- Sort fields must be whitelisted.
- Search/filter columns must be indexed where expected to grow.

## 5. Availability And Reliability

### NFR-REL-01 Transactional Integrity

Transactions are required for:

- Accept invitation.
- Disconnect couple.
- Add piggy bank transaction.
- Revoke/rotate refresh token.
- Delete user or lock user with token revoke.

### NFR-REL-02 Concurrency

Concurrency protection is implemented for:

- Invitation acceptance (`Serializable` + `sp_getapplock` → `INVITATION_ACCEPT_CONCURRENCY_CONFLICT`).
- Active couple membership (`UX_CoupleMembers_ActiveUser` filtered unique index) & couple disconnection (`Couple` `RowVersion` → `COUPLE_CONCURRENCY_CONFLICT`).
- Piggy bank current amount (`PiggyBankGoal` `RowVersion` → `PIGGY_GOAL_CONCURRENCY_CONFLICT`).
- Date plans, food items, memories, files, reports, and support tickets (`DATE_PLAN_CONCURRENCY_CONFLICT`, `FOOD_ITEM_CONCURRENCY_CONFLICT`, `MEMORY_CONCURRENCY_CONFLICT`, `FILE_CONCURRENCY_CONFLICT`, `REPORT_CONCURRENCY_CONFLICT`, `SUPPORT_TICKET_CONCURRENCY_CONFLICT`).
- Refresh token reuse detection (`UX_RefreshTokens_TokenHash` from Migration 12 eliminates table scans under lock).
- Duplicate open report race guard (`UX_Reports_OpenTargetPerReporter` filtered unique index on `Status IN (1, 2)` from Migration 12).
- Admin governance mutations (`AdminGovernance` `sp_getapplock` serializing last-admin & role/status mutations; set-diff `UserRoles`/`RolePermissions`).

Use:

- Database transaction + `sp_getapplock` (never holding locks across SMTP calls).
- `RowVersion` optimistic concurrency mapped per aggregate via `DbExceptionMapper.MapFailure`.
- Unique filtered indexes where possible.

### NFR-REL-03 Idempotency

Recommended idempotent behavior:

- Accepting an already accepted invitation returns accepted state or conflict with stable error.
- Mark notification read can be called multiple times safely.
- Logout with already revoked token returns success or safe auth error.

## 6. Configuration Requirements

### NFR-CONF-01 No Hardcode

Do not hardcode:

- Role code.
- Permission code.
- Status string.
- Token lifetime.
- Invitation expiry.
- File size limit.
- Allowed file extensions.
- Provider name.
- User-facing reusable message.

### NFR-CONF-02 Config Sources

Allowed config sources:

- `appsettings.json` for safe defaults.
- `appsettings.Development.json` for non-secret dev defaults.
- `appsettings.Local.json` for local machine values; ignored by git.
- Environment variables.
- User secrets.
- `AppSettings` table read uniformly via `IAppSettingReader` (with `Int32` / range validation in `AdminService`) for runtime editable business values.

## 7. Logging And Audit

### NFR-LOG-01 Application Logging

Log:

- Request path and method.
- Correlation id.
- User id if authenticated.
- Error code.
- Exception details for server logs only.

Do not log:

- Password.
- Raw token.
- File binary.
- Sensitive provider credentials.

### NFR-AUD-01 Audit Log

Audit required for:

- User lock/unlock/delete.
- Role/permission changes.
- App setting changes.
- Couple disconnect.
- Admin/Manager inspection of sensitive data.
- Report/support status changes.

Audit should store:

- Actor user id.
- Action.
- Entity name.
- Entity id.
- Before/after changed fields.
- Timestamp UTC.
- Request path/method.
- IP and user agent when available.

## 8. File Upload Requirements

### NFR-FILE-01 Allowed Types

V1 allowed:

- jpg
- jpeg
- png
- webp

Future:

- mp4
- mov

### NFR-FILE-02 Size Limits

Default limits:

- Avatar: 3 MB.
- Memory image: 10 MB per file.
- Date plan cover: 10 MB.
- Support attachment: 10 MB per file.

### NFR-FILE-03 Storage

V1 can use local storage abstraction, but API/application code must depend on an interface.

Required metadata:

- Original file name.
- Stored file name.
- Content type.
- Size.
- Extension.
- Owner user id.
- Linked entity type/id where applicable.
- Created at.
- Deleted at for soft delete.

## 9. Backup And Data Retention

V1 decision:

- No automated production backup implementation yet.
- Database schema must allow soft delete for user-generated shared content.
- Audit logs should not be edited by normal user flows.

Recommended future policy:

- Daily database backup.
- File storage backup.
- Retention policy for deleted files.
- Export data for user/couple.

## 10. Compatibility

### NFR-COMP-01 Backend

- .NET 8.
- SQL Server.
- Clean Architecture structure.

### NFR-COMP-02 Frontend

- React/Vite frontend consumes JSON APIs.
- CORS must be configurable by environment.

## 11. Accessibility And UX Requirements

Frontend-specific but relevant to API:

- Error response must be readable enough for accessible UI.
- Form validation should return field-specific errors.
- Lists should support pagination to avoid slow UI.

## 12. Observability

Implemented V1 / v1.0.1:

- Liveness (`GET /api/health`) and deep readiness (`GET /api/health/ready` probing SQL Server + `FileStorage` write access).
- Serilog structured logging (readable console in Development, `CompactJsonFormatter` 1-line JSON in Production).
- `CorrelationIdMiddleware` syncing `X-Correlation-Id` across HTTP response headers, Serilog `LogContext`, and `app.AuditLogs`.
- Secret & PII redaction (no raw passwords, OTPs, JWTs, `?access_token=`, or raw SMTP recipient email in logs).

Future (Phase 4 / v2.0):

- Metrics & distributed tracing (OpenTelemetry).
- Error monitoring provider (Sentry).

## 13. Maintainability

### NFR-MAINT-01 Layering

- Domain does not depend on Infrastructure.
- Application does not depend on Infrastructure implementation.
- Api depends on Application, Contracts, Infrastructure for composition.
- Contracts contain DTOs only.

### NFR-MAINT-02 Documentation

Docs live under `src/BE/docs`.

Core docs:

- MVP scope.
- Use cases.
- API contract.
- Acceptance criteria.
- Error code standard.
- NFR.
- Traceability matrix.
- Business rules.
- Database script.

## 14. NFR Acceptance Checklist

- [x] No real secret committed (`.env`, `appsettings.Local.json` git-ignored).
- [x] Local config ignored by git.
- [x] API list endpoints paginated and sort-whitelisted.
- [x] Auth uses refresh token rotation, `PasswordMaxLength = 128`, `UX_RefreshTokens_TokenHash`, and `SecurityStamp` rotation on reuse.
- [x] Couple access is member-scoped; `POST /api/files` enforces purpose-level RBAC; `Report.User` enforces BOLA guard.
- [x] Disconnected couple data is read-only.
- [x] File upload validates extension, MIME magic bytes (temp-file streaming), and size (Kestrel `2 MiB` default + dynamic `/api/files`).
- [x] Important state changes are audit-ready with `X-Correlation-Id` and PII/secret redaction.
- [x] Release build (`0W/0E`), **415/415** BE UnitTests, **125/125** SQL IntegrationTests, **31/31** FE Vitest UnitTests (`6` files), **17/17** Isolated Playwright E2E (`7` specs, `0` skipped, `0` orphan DBs) = **588 / 588 PASS**, **`0` Critical/High prod NuGet CVEs**, **`0` npm vulnerabilities**, and **`0` EF/SQL drifts** (`main @ c4f4f9d` + `OPS-P2-01..04` & `FE-P2-01..03`; local Docker CLI & staging SMTP live smoke recorded as `BLOCKED` pending CI/staging).
