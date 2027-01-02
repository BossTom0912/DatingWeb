# DatingWeb MVP Scope V1

> Delivery update 02/01/2027 (**v1.0.1 — Release Gate Complete (`OPS-P2-01..04` & `FE-P2-01..03`)**): **Phase 1–3, Phase 5 Go-Live Hardening (v1.0), Hotfix v1.0.1** (`fix/hotfix-v1.0.1-be-ops` @ `83ac564` + `fix/hotfix-v1.0.1-fe` @ `7efb043`, baseline `main @ c4f4f9d`) và toàn bộ **Release Gate v1.0.1 (`OPS-P2-01..04` & `FE-P2-01..03`)** đã hoàn thành và kiểm chứng độc lập với **588 / 588 tests PASS** (**`415/415` BE UnitTests** `0W/0E` Release Build, **`125/125` BE SQL Server IntegrationTests**, **`31/31` FE Vitest UnitTests** trên 6 files, **`17/17` Isolated Playwright E2E** trên 7 specs, `0` skipped, `0` orphan DBs), **`0` Critical/High NuGet CVEs** trên toàn bộ 6 project production/migrator (khóa bằng Python `--format json` CVE gate trong CI), và **`0` npm vulnerabilities** (`npm audit` & `npm audit --omit=dev`, `vite@6.4.6`). Bao gồm **15 SQL scripts** (`DB_DATINGWEB_V1.sql`, 2 pre-patches, Migrations `01`–`12` với `0` EF/SQL schema drifts trên `44/44` tables / `74/74` indexes / `18/18` CHECKs / `76/76` FKs), rate limit `CoupleInvitations` (`10 req / 3600s`), purpose-level RBAC trên `POST /api/files`, BOLA guard `Report.User`, `PasswordMaxLength = 128`, 5 mã `*_CONCURRENCY_CONFLICT` tách riêng theo aggregate, Kestrel `2 MiB` + `/api/files` động, Nginx non-root `8080` + CSP + `location = /swagger` & `location ^~ /swagger/` proxy (`404` Prod), SQL login quyền tối thiểu `datingweb_app`, `MailKit 5.2.1` (`SmtpTimeoutSeconds = 15` clamped `1..120`, `.ValidateOnStart()`) + che PII/secret xuyên suốt `SmtpEmailSender`/`AuthService`, Clean Architecture decoupling, FE lazy `vendor-signalr` (`63.82 kB`, không preload; Landing JS giảm còn **`383.36 kB`**; `3` SVG cục bộ / `0` Google CDN), và CI 5 jobs (`docker-compose-smoke` + `npm run test:unit` + prod CVE gate). Chỉ còn 2 bước phụ thuộc môi trường ngoài (`local Docker CLI` & `live staging SMTP` ghi nhận `BLOCKED` cục bộ, đã phủ bởi CI `docker-compose-smoke` & Staging Runbook). Phase 4 / v2.0 (Monetization `Plans`/`UserSubscriptions`, Cloud Storage S3/R2, Redis Backplane, OpenTelemetry/Sentry, Reminder Scheduler & UI/UX v2 Strangler Fig) mở khóa sau khi chạy live CI Compose smoke & Staging SMTP sign-off.
>
> Delivery update 06/12/2026: **Phase 1, Phase 2 (G00–G10, Guest/Customer QA24), và Phase 3 (`USER` UC-16 Reports & Support Tickets, `MANAGER` Operations Console, `ADMIN` Governance Console, Migration 10)** đã hoàn thành triển khai đầy đủ trên cả Backend và Frontend và đạt **206/206 UnitTests + 83/83 SQL Server IntegrationTests + FE lint/build PASS**.
>
> Delivery update 17/11/2026: [approved Phase 1/2 decisions](implementation/approved-decisions-phase12.md) define this delivery as BE plus existing FE integration for Phase 1/2. Report/Support and full staff management remain Phase 3. Approval does not imply completed implementation. Gemini delivery notes live in `src/BE/AgentReport/README.md` (local-only, git-ignored).

Created date: 2026-07-12
Last updated: 2027-01-02
Owner: Tom
Status: v1.0.1 Release Gate Complete (`main @ c4f4f9d` + `OPS-P2-01..04` & `FE-P2-01..03` -> 588/588 PASS; Phase 4 / v2.0 next)

## 1. Purpose

This document defines the first safe product boundary for DatingWeb. It prevents the project from becoming too wide too early and gives backend implementation a clear order.

The MVP is not intended to clone every couple app in the market. The MVP should prove one core value:

DatingWeb gives two people a private shared space to connect, remember, plan, and track small relationship goals.

## 1.1 Confirmed Product Decisions (Baseline V1 vs v1.0.1 Evolution)

These decisions defined the V1 MVP boundary, with notes where v1.0 / v1.0.1 subsequently delivered operational or auth enhancements:

- Chat is not implemented in MVP (Support Ticket two-way messaging was delivered in Phase 3 for USER ↔ MANAGER cases).
- AI coaching/prompts are not implemented in MVP (deferred to Phase 4 / v2.0).
- Real payment, bank transfer, wallet, and subscription charging are not implemented in MVP (deferred to Phase 4 / v2.0; `Plans` & `UserSubscriptions` schema placeholders exist).
- Real push/event-reminder email delivery is not implemented in MVP; notifications are database-only plus SignalR `CoupleSyncHub` realtime sync (`CoupleEvent`). *(SMTP email OTP is implemented separately for Auth registration & password reset.)*
- JWT authentication, refresh token rotation, role-based authorization, and policy-based authorization are mandatory P0 backend work, not placeholder work.
- Piggy Bank supports manual contribution, withdrawal, and adjustment records as a ledger. It does not move real money.
- USER, MANAGER, and ADMIN baselines must exist from the beginning so role expansion is not forgotten (and full Manager/Admin consoles were delivered in Phase 3).

## 2. Product References And Lessons

These references are used for product thinking only. They are not requirements.

| Product/reference | What to learn | What to avoid |
|---|---|---|
| Paired | Small daily habits, prompts, quizzes, expert-backed topics, short sessions. | Do not start V1 with heavy coaching/content engine. |
| Between | Private couple-only space, memory box, emotional ownership. | Do not build full chat/social network in V1. |
| Agape-style daily questions | One simple daily prompt can create connection for long-distance couples. | Do not overuse AI or personalize without enough privacy design. |
| Love Nudge/Coupleness | Nudges and mood check-ins can create lightweight emotional touchpoints. | Do not make notifications annoying or reduce feelings to shallow metrics. |
| Splitwise-style shared finance | Clear history and transparency reduce money-related conflict. | Do not implement real payment/banking in V1. |

Reference links:

- Paired: https://www.paired.com/
- Guardian overview of relationship apps: https://www.theguardian.com/lifeandstyle/2022/apr/08/could-a-couples-app-revive-your-relationship
- Between article: https://www.newyorker.com/magazine/2013/11/25/the-love-app
- AI relationship apps article: https://www.allure.com/story/ai-relationship-dating-apps
- Splitwise overview: https://www.investopedia.com/articles/company-insights/090816/how-splitwise-works-and-makes-money.asp

## 3. MVP Product Positioning

DatingWeb V1 should be positioned as:

- Private, not public.
- Couple-focused, not dating/matchmaking.
- Practical-romantic, not therapy replacement.
- Web-first, not mobile-native at the start.
- Personal project scope, not enterprise operation scope.

## 4. Target Users

### Primary user

A person in a romantic relationship who wants a private digital space with their partner.

Needs:

- Connect with partner easily.
- See how long they have been together.
- Save memories.
- Plan dates.
- Decide what to eat.
- Track shared saving goals.

### Secondary user

The partner who receives an invitation and joins the couple space.

Needs:

- Understand who invited them.
- Accept or reject safely.
- Access shared data after connecting.

### Operational users (Delivered in Phase 3 — v1.0/v1.0.1)

Manager and Admin roles (`MANAGER`, `ADMIN`) exist in the database and architecture, and their full operational consoles (`#/manager`, `#/admin`) plus User Support/Reports (`UC-16`..`UC-18`) were delivered in Phase 3.

## 5. MVP Success Criteria

The MVP is successful when a real couple can:

1. Register two accounts.
2. Connect through Aura ID.
3. View a shared dashboard.
4. Add at least one memory.
5. Add food options and spin roulette.
6. Create a date plan with activities/checklist.
7. Create a piggy bank goal and add transactions.
8. Disconnect and have old shared data become read-only.

Technical success:

- Backend builds cleanly.
- Database can be created from the V1 script or migrations.
- API follows one response/error format.
- No hardcoded roles, statuses, limits, providers, or reusable messages inside controllers/services.
- Refresh token rotation and revoke rules are implemented before real login is considered done.

## 6. In Scope For MVP

### M1. Auth, User, Profile, Aura ID

Must include:

- Register account.
- Login.
- Real JWT access token generation.
- Refresh token rotation.
- Logout current device.
- Logout all devices.
- Role-based and policy-based authorization.
- Current-user context extraction from JWT claims.
- Get current profile.
- Update basic profile.
- Generate Aura ID when profile is created.
- Regenerate Aura ID only when allowed by business rules.

Not included in initial V1 MVP draft *(updated status in v1.0/v1.0.1)*:

- Social login *(still deferred to Phase 4 / v2.0)*.
- Email verification *(implemented via `PendingRegistration` + SMTP OTP)*.
- Password reset email flow *(implemented in Phase 5 / Migration 11: forgot-password, reset-password, change-password with `PasswordMaxLength = 128` and `SecurityStamp` rotation)*.
- MFA/2FA *(still deferred; email OTP is used for registration & password reset)*.

### M2. Couple Connection

Must include:

- Search user by Aura ID.
- Send couple invitation.
- List sent/received invitations.
- Accept invitation.
- Reject invitation.
- Cancel sent invitation.
- Expire invitation by rule.
- Request cancellation of an active couple with a reason and partner consent; only an approved request disconnects the couple.
- View couple history after disconnect.

Important V1 rule:

- A user can have only one active couple.
- Reconnecting the same two users creates a new couple row.
- Disconnected couple data is read-only.

### M3. Couple Dashboard

Must include:

- Current couple summary.
- Partner summary.
- Relationship start date.
- Days together.
- Upcoming milestone summary.
- Counts or latest items for memories, date plans, food options, piggy goals.

Not included:

- Real-time dashboard updates.
- Analytics-heavy charts.

### M4. Memory Map

Must include:

- Create memory.
- Update memory.
- Soft-delete memory.
- List memories with pagination/filter/sorting.
- Mark favorite.
- Attach image metadata through file table or placeholder file service.

Recommended V1 fields:

- Title.
- Note.
- Memory date.
- Location name.
- Latitude/longitude optional.
- Type: visited, dream, special, other.
- Favorite flag.

Not included:

- Public sharing.
- Comments.
- Social reactions.
- Advanced map provider integration.

### M5. Food Roulette

Must include:

- Add food item.
- Update food item.
- Soft-delete food item.
- List food items.
- Spin roulette from active food items.
- Store spin history.

Not included:

- Restaurant booking.
- Food delivery integration.
- External recommendation engine.

### M6. Date Planner

Must include:

- Create date plan.
- Update date plan.
- Change status.
- Add/update/delete activities.
- Add/update/delete checklist items.
- Mark checklist item completed.
- List date plans with filter and sort.
- Add diary note after date.

Not included:

- Calendar sync.
- Reminder push notification.
- External booking.

### M7. Piggy Bank

Must include:

- Create saving goal.
- Update saving goal.
- Archive goal.
- Add contribution transaction.
- Add withdrawal transaction.
- Add adjustment transaction.
- Recalculate/update current amount transactionally.
- List goal transactions.

Important V1 rule:

- This is a manual ledger for money the couple says they saved or used.
- This is not real money movement.
- No payment gateway.
- No bank account.
- No wallet.

### M8. Notification Database

Must include:

- Store notification records.
- List current user's notifications.
- Mark one as read.
- Mark all as read.

Not included:

- Email delivery.
- Push notification.
- Realtime websocket notification.

### M9. Minimal Admin/Manager Foundations

Must include only enough backend foundation to avoid redesign:

- Role seed: USER, MANAGER, ADMIN.
- Permission seed.
- Role-permission mapping seed.
- Auth constants and policy constants for all base roles.
- Base authorization policies registered from constants.
- AppSettings table.
- AuditLogs table.
- Reports and SupportTickets tables.
- Documentation of base permissions in `role-permission-baseline-v1.md`.

Not included in V1 UI/API unless explicitly chosen:

- Full admin dashboard.
- Full report moderation workflow.
- Full support center.
- Content template management UI.

## 7. Out Of Scope For MVP

These are intentionally not part of V1:

- Chat/messaging.
- Realtime websocket.
- AI-generated coaching.
- Therapist/expert content management.
- Subscription/payment charging.
- Bank transfer/payment gateway/wallet.
- Mobile app.
- Public profile.
- Social feed.
- Multi-partner/group relationship.
- Advanced manager/admin portal.
- Full email/push provider integration.
- OAuth/social login.
- Password reset email.
- File virus scanning provider.

## 8. Phase Plan (Aligned to v1.0.1 & Phase 4 / v2.0 Roadmap)

### Phase 0: Foundation *(Completed 100%)*

- Finalize docs and delivery contract.
- Versioned SQL scripts (15 scripts: `DB_DATINGWEB_V1.sql`, 2 pre-patches, Migrations `01`–`12`) executed via `DatingWeb.Migrator` (`app.SchemaVersions`).
- Domain entities (44), EF Core `DbContext`/mappings in Infrastructure, response/error model, `IOptions<T>` + `IAppSettingReader`, auth infrastructure.

### Phase 1: Identity And Couple Core *(Completed 100% in v1.0 / Hardened in v1.0.1)*

- Auth (register + SMTP OTP, login, refresh token rotation, logout/logout-all, forgot/reset/change password, `PasswordMaxLength = 128`, `SecurityStamp` rotation on reuse, `UX_RefreshTokens_TokenHash`).
- Profile & Aura ID (`GET/PUT /api/me`, `regenerate`), Couple invitation (with `10 req / 3600s` rate limit), Couple cancellation request (`PartnerApproved`, `PendingAdminReview`, `Withdraw`, `Expiry`, `Cooldown`), Couple history read-only, Hero Background Sync, Dashboard (`CanUseUserApp`).

### Phase 2: Couple Features *(Completed 100% in v1.0 / Hardened in v1.0.1)*

- Memory Map + authenticated private file storage (purpose-level RBAC on `POST /api/files`).
- Food Roulette (`Idempotency-Key`, snapshot).
- Date Planner (multi-locations, activities, checklist, diary notes, Piggy Bank budget sync).
- Piggy Bank (append-only ledger, `RowVersion`, `Idempotency-Key`).
- Notification database + SignalR realtime (`CoupleSyncHub`) + isolated Guest Demo Mode + aggregate-specific `*_CONCURRENCY_CONFLICT` codes.

### Phase 3: Operations & Governance *(Completed 100% in v1.0 / Hardened in v1.0.1)*

- User Reports & Support Tickets (`UC-16`, BOLA guard `Report.User`, `UX_Reports_OpenTargetPerReporter`).
- Manager Operations Console (`UC-17`: report/ticket/disconnection queues, content templates).
- Admin Governance Console (`UC-18`: users, set-diff roles/permissions with `AdminGovernance` lock, couple metadata, `Int32`-validated AppSettings, audit log CSV/JSON export).

### Phase 5: Production Hardening, DevOps & Release Gate v1.0.1 *(Completed 100% — `OPS-P2-01..04` & `FE-P2-01..03` Verified)*

- Rate limiting (5 policies), `ForwardedHeaders`, HSTS, security headers, DataProtection persistence, Serilog JSON + `X-Correlation-Id`, `/api/health/ready`, FE code-splitting (`13` `createRetryableLazy` modules + `strict: true` TS).
- Kestrel `2 MiB` default + dynamic `/api/files` cap, Nginx non-root `8080` + CSP + `location = /swagger` & `location ^~ /swagger/` proxy (`404` in Prod), least-privilege SQL login `datingweb_app`.
- Release Gate v1.0.1 BE/Ops (`OPS-P2-01..04`): CI 5 jobs (`docker-compose-smoke` + `npm run test:unit` + blocking prod/migrator NuGet CVE gate: `0` Critical/High CVEs), `MailKit 5.2.1` + end-to-end PII/secret scrubbing (`SmtpTimeoutSeconds = 15` clamped `1..120`, `.ValidateOnStart()`), Clean Architecture refactors (`IDatabaseReadinessProbe`, `IReportService`/`ISupportTicketService`, `AuthController : ApiControllerBase`, `0` `Microsoft.AspNetCore.*` in Application) + EF/SQL metadata sync (`44/44` tables, `74/74` indexes, `18/18` CHECKs, `76/76` FKs, `0` drifts).
- Release Gate v1.0.1 FE (`FE-P2-01..03`): `0` npm vulnerabilities (`vite@6.4.6`), lazy `vendor-signalr` (`63.82 kB`, not preloaded in `dist/index.html`; initial Landing JS **`383.36 kB`**, max chunk `vendor-react` `193.81 kB`), `3` local SVGs (`0` Google CDN), all 8 concurrency codes + `AUTH_PERMISSION_REQUIRED` + `REPORT_TARGET_NOT_FOUND` mapped, `maxLength={128}` on all password inputs, dynamic role filter via `adminApi.getRolesMatrix()`, **31/31** Vitest unit tests (`6` files), and **17/17** Isolated Playwright E2E (`7` specs, `0` skipped, `0` orphan DBs) — total **588 / 588 PASS**.

### Phase 4 / v2.0: Monetization, Horizontal Scale & UI/UX v2 *(Next after Release Gate v1.0.1)*

- Monetization (`Plans`, `UserSubscriptions`, Migration 13, Quota Free/Premium, Payment Gateway + HMAC Webhook).
- Horizontal Scale (Cloud Storage `IFileContentStore` S3/R2/Azure Blob, SignalR Redis Backplane, Distributed Cache/Rate Limiting).
- Observability & Lifecycle (OpenTelemetry/Sentry, Reminder Scheduler + `CoupleMilestones`, Background Cleanup Jobs, automated backups) & FE UI/UX v2 Strangler Fig migration (`../new ux ui/`).

## 9. Priority Matrix

| Feature | Priority | MVP decision | Reason |
|---|---:|---|---|
| Register/login/refresh/logout | P0 | Include | Required for all user-owned data. |
| Aura ID | P0 | Include | Core connection mechanism. |
| Couple invitation | P0 | Include | Core product activation. |
| Couple cancellation request | P0 | Include | Requires requester and partner reasons; partner approval disconnects the couple. |
| Dashboard days together | P0 | Include | First emotional value after connection. |
| Memory Map | P1 | Include | Core romantic archive. |
| Food Roulette | P1 | Include | Lightweight daily utility. |
| Date Planner | P1 | Include | Practical shared planning. |
| Piggy Bank | P1 | Include | Shared future planning through manual contribution/withdrawal ledger. |
| Notification database | P2 | Include minimal | Needed for event history; no push/email. |
| Report/support | P2 | Foundation only | Useful later; not MVP UX. |
| Admin/Manager role base | P1 | Include foundation | Avoid forgetting authorization expansion. |
| Admin/Manager UI | P3 | Exclude | Too wide for first release. |
| AI prompts | P3 | Exclude | Needs privacy/content strategy. |
| Chat | P3 | Exclude | Competes with messaging apps; high scope. |
| Payment | P3 | Exclude | High risk, compliance, not needed. |

## 10. MVP Assumptions

- Each user uses one account.
- Each user can have at most one active couple.
- A couple has exactly two active members.
- A disconnected couple is read-only.
- V1 is web-first.
- SQL Server is the primary database.
- Files can start with local or simple storage abstraction.
- Email/push can be added later through provider abstractions.
- JWT and authorization must be production-shaped from the first auth implementation.

## 11. Open Questions For Review

These need Tom's decision before implementation goes too deep:

1. Should registration require email uniqueness only, or username plus email?
2. Should Aura ID be shown immediately after registration or only after profile completion?
3. Should disconnected users be able to export old couple data?
4. Should Memory Map require actual latitude/longitude in V1, or allow text-only location?
5. Should DatePlan `Done` require at least one diary note or just a status update?
6. Should SupportTicket/Report APIs be deferred entirely until Phase 3?
7. Should Manager/Admin have only seed/policy baseline in V1 or also minimal protected health/demo endpoints?

## 12. MVP & v1.0.1 Readiness Checklist

- [x] MVP scope approved.
- [x] Use cases approved.
- [x] API contract approved.
- [x] Error code standard approved (including v1.0.1 aggregate `*_CONCURRENCY_CONFLICT` codes).
- [x] Acceptance criteria approved.
- [x] Database schema reviewed and migrated through Migration 12 (15 SQL scripts).
- [x] Domain entities and Infrastructure EF mappings implemented from approved schema.
- [x] Phase 1–3, Phase 5 Go-Live Hardening, and Hotfix v1.0.1 implemented and merged (`83ac564` & `7efb043`).
- [x] Release Gate v1.0.1 (`OPS-P2-01..04` & `FE-P2-01..03`) verified (**588/588 PASS**: `415` BE UnitTests `0W/0E`, `125` SQL IntegrationTests, `31` FE Vitest, `17` Isolated Playwright E2E across 7 specs, `0` prod NuGet CVEs, `0` npm vulnerabilities, `0` EF/SQL drifts, Landing JS `383.36 kB` with lazy SignalR).
- [ ] Live external environment sign-off (GitHub Actions `docker-compose-smoke` run + Staging SMTP live credentials smoke runbook) before unlocking Phase 4 / v2.0.
