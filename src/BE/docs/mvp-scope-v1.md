# DatingWeb MVP Scope V1

> Delivery update 06/12/2026: **Phase 1, Phase 2 (G00–G10, Guest/Customer QA24), và Phase 3 (`USER` UC-16 Reports & Support Tickets, `MANAGER` Operations Console, `ADMIN` Governance Console, Migration 10)** đã hoàn thành triển khai đầy đủ trên cả Backend và Frontend và đạt **206/206 UnitTests + 83/83 SQL Server IntegrationTests + FE lint/build PASS**. Phase 4 (Monetization/Subscription) giữ cho v2; Phase 5 (Production Hardening & DevOps: Forgot/Reset/Change Password, Rate Limiting, ForwardedHeaders/HSTS, DB HealthCheck, Cloud Storage, Docker/CI-CD) là bước tiếp theo trước khi Public Deploy.
>
> Delivery update 17/11/2026: [approved Phase 1/2 decisions](implementation/approved-decisions-phase12.md) define this delivery as BE plus existing FE integration for Phase 1/2. Report/Support and full staff management remain Phase 3. Approval does not imply completed implementation. [Gemini delivery](../AgentReport/README.md).

Created date: 2026-07-12
Last updated: 2026-12-06
Owner: Tom
Status: Phase 1–3 Implemented & Verified (Preparing Phase 5 Deploy Hardening)

## 1. Purpose

This document defines the first safe product boundary for DatingWeb. It prevents the project from becoming too wide too early and gives backend implementation a clear order.

The MVP is not intended to clone every couple app in the market. The MVP should prove one core value:

DatingWeb gives two people a private shared space to connect, remember, plan, and track small relationship goals.

## 1.1 Confirmed Product Decisions

These decisions are approved for V1 direction:

- Chat is not implemented in MVP.
- AI coaching/prompts are not implemented in MVP.
- Real payment, bank transfer, wallet, and subscription charging are not implemented in MVP.
- Real push/email delivery is not implemented in MVP; notifications are database-only.
- JWT authentication, refresh token rotation, role-based authorization, and policy-based authorization are mandatory P0 backend work, not placeholder work.
- Piggy Bank supports manual contribution, withdrawal, and adjustment records as a ledger. It does not move real money.
- USER, MANAGER, and ADMIN baselines must exist from the beginning so role expansion is not forgotten.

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

### Future operational users

Manager and Admin roles exist in the database and architecture, but full operational UI is not part of MVP.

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

Not included:

- Social login.
- Email verification.
- Password reset email flow.
- MFA/OTP.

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

## 8. Phase Plan

### Phase 0: Foundation

- Finalize docs.
- Lock database V1.
- Use database-first scaffold from SQL Server, then move generated entities into Domain and keep EF Core mappings in Infrastructure.
- Add EF Core and DbContext.
- Add response/error model.
- Add options/config model.
- Add authentication infrastructure.

### Phase 1: Identity And Couple Core

- Auth.
- Profile.
- Aura ID.
- Couple invitation.
- Couple cancellation request and consent.
- Dashboard basic.

### Phase 2: Couple Features

- Memory Map.
- Food Roulette.
- Date Planner.
- Piggy Bank.
- Notification database.

### Phase 3: Operations

- Report.
- Support ticket.
- Admin user management.
- Audit log viewer.
- App settings management.

### Phase 4: Enhancements

- Email/push.
- AI prompts.
- Calendar sync.
- Payment/subscription.
- Mobile app.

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

## 12. MVP Readiness Checklist

- [ ] MVP scope approved.
- [ ] Use cases approved.
- [ ] API contract approved.
- [ ] Error code standard approved.
- [ ] Acceptance criteria approved.
- [ ] Database schema reviewed against MVP scope.
- [ ] Domain entities generated/implemented from approved schema.
- [ ] Auth and couple core implemented first.
