# DatingWeb Use Cases Detail V1

> **THỨ TỰ ƯU TIÊN TÀI LIỆU (DOCUMENTATION PRECEDENCE RULE - G00 BASELINE):**
> 1. docs/implementation/approved-decisions-phase12.md (Các quyết định kiến trúc và nghiệp vụ đã duyệt D01–D11).
> 2. docs/implementation/delivery-contract-phase12.md (Hợp đồng chuyển giao chi tiết Phase 1/2, wire contracts hiện hữu, planned changes, ma trận phân quyền và DTOs).
> 3. Mã nguồn implementation thực tế trong src/BE (Controllers, DTOs, Services, EntityConfigurations).
> 4. docs/api-contract-v1.md, docs/backend-business-rules-v1.md, docs/acceptance-criteria-v1.md, docs/use-cases-detail-v1.md: Tài liệu đặc tả nền tảng. Khi có bất kỳ điểm khác biệt nào với delivery-contract-phase12.md, tài liệu delivery-contract-phase12.md giữ vai trò căn cứ pháp lý cao nhất để nghiệm thu và kiểm thử.

> Delivery update 17/11/2026: apply [approved Phase 1/2 decisions](implementation/approved-decisions-phase12.md) where these draft flows differ, especially UC-09 consent/Admin disconnect, history/read-only, Date and Piggy. G00 must map Word UC IDs to Markdown IDs explicitly before code; matching numbers are not matching use cases. [Gemini delivery](../AgentReport/README.md).

Created date: 2026-07-12
Owner: Tom
Status: G09 Reconciled (28/11/2026) — Phase 1/2 UCs implemented (see traceability-matrix-v1.md); UC-16..18 kept Phase 3 Backlog

## 1. Purpose

This document describes detailed user and system flows for DatingWeb V1. It is the bridge between product scope, API contract, database design, and test cases.

## 2. Actors

| Actor | Description |
|---|---|
| Guest | Visitor who has not logged in. |
| USER | Normal authenticated app user. |
| Partner USER | The other user in a couple relationship. |
| MANAGER | Operational role for reports/support in later phase. |
| ADMIN | System administration role in later phase. |
| System | Background or server-side automated behavior. |

MANAGER and ADMIN full workflows are deferred, but their role/permission/policy baseline must exist in V1 foundation.

## 3. Use Case List

| ID | Name | Primary actor | MVP |
|---|---|---|---|
| UC-01 | Register account | Guest | Yes |
| UC-02 | Login | Guest | Yes |
| UC-03 | Refresh token | USER | Yes |
| UC-04 | Logout | USER | Yes |
| UC-05 | View/update profile | USER | Yes |
| UC-06 | Regenerate Aura ID | USER | Yes |
| UC-07 | Send couple invitation | USER | Yes |
| UC-08 | Respond to couple invitation | USER | Yes |
| UC-09 | Disconnect couple | USER | Yes |
| UC-10 | View dashboard | USER | Yes |
| UC-11 | Manage memories | USER | Yes |
| UC-12 | Manage food roulette | USER | Yes |
| UC-13 | Manage date plans | USER | Yes |
| UC-14 | Manage piggy bank goals | USER | Yes |
| UC-15 | Manage notifications | USER | Minimal |
| UC-16 | Create report/support ticket | USER | Later/minimal |
| UC-17 | Handle report/support ticket | MANAGER | Phase 3 |
| UC-18 | Manage users/settings/audit | ADMIN | Phase 3 |

## 4. UC-01 Register Account

### Goal

Guest creates a new account and receives a profile with Aura ID.

### Preconditions

- Email is not used by another active non-deleted user.
- Username is not used by another active non-deleted user if username is enabled.
- Password satisfies password policy.

### Trigger

Guest submits registration form.

### Main flow

1. Guest enters email, username/display name, password, and optional profile fields.
2. System validates required fields and format.
3. System checks duplicate email/username.
4. System hashes password.
5. System creates `Users` row.
6. System creates `UserProfiles` row.
7. System generates unique Aura ID.
8. System assigns `USER` role.
9. System creates default notification settings.
10. System returns registered user summary and token set or requires login depending final auth decision.

### Alternative flows

- A1: Email exists. System returns `USER_EMAIL_ALREADY_EXISTS`.
- A2: Aura ID collision. System retries generation up to configured max attempts.
- A3: Max Aura ID generation attempts exceeded. System returns `PROFILE_AURA_ID_ALREADY_EXISTS` or internal generation error.

### Postconditions

- User exists with `Active` status.
- Profile exists with unique Aura ID.
- User has `USER` role.

### Business rules

- Role code is `USER`, not `CUSTOMER`.
- Aura ID cannot expose database ID, email, or phone.

## 5. UC-02 Login

### Goal

Guest authenticates and receives access token plus refresh token.

### Preconditions

- User account exists.
- User status is `Active`.

### Trigger

Guest submits login form.

### Main flow

1. Guest enters email/username and password.
2. System validates credentials.
3. System checks user status.
4. System creates access token.
5. System creates refresh token record with token hash.
6. System returns token set and current user summary.

Access token must be a real JWT. Private APIs must use real authorization checks, not temporary bypass logic.

### Alternative flows

- A1: Credentials invalid. Return `AUTH_INVALID_CREDENTIALS`.
- A2: User locked. Return `AUTH_USER_LOCKED`.
- A3: User deleted. Return `AUTH_USER_DELETED`.

### Postconditions

- Refresh token is active until expiry/revoke.

## 6. UC-03 Refresh Token

### Goal

USER obtains a new access token without logging in again.

### Preconditions

- Refresh token exists.
- Refresh token is not expired.
- Refresh token is not revoked.
- User is active.

### Main flow

1. Client sends refresh token.
2. System hashes incoming token and finds token record.
3. System validates expiry and revoke state.
4. System revokes used refresh token.
5. System creates replacement refresh token.
6. System creates new access token.
7. System returns new token set.

### Exception flows

- E1: Token reused after revoked. System revokes token family/session and returns `AUTH_REFRESH_TOKEN_REUSED`.
- E2: Token expired. Return `AUTH_REFRESH_TOKEN_EXPIRED`.
- E3: User locked/deleted. Return auth status error.

### Business rules

- Refresh token rotation is mandatory.
- Raw token is never stored.

## 7. UC-04 Logout

### Goal

USER ends current session or all sessions.

### Main flow: current session

1. USER requests logout.
2. System revokes current refresh token.
3. System returns success.

### Main flow: all sessions

1. USER requests logout all.
2. System revokes all active refresh tokens for user.
3. System returns success.

### Postconditions

- Revoked refresh token cannot be used again.

## 8. UC-05 View/Update Profile

### Goal

USER views or updates own profile.

### Main flow

1. USER opens profile screen.
2. System returns profile and Aura ID.
3. USER updates display name, birthday, anniversary date, bio, avatar metadata, or preferences.
4. System validates fields.
5. System saves profile.
6. System returns updated profile.

### Exceptions

- Invalid avatar file returns file error.
- Invalid date returns validation error.

## 9. UC-06 Regenerate Aura ID

### Goal

USER changes their public connection identifier.

### Preconditions

- USER has no pending inbound invitation.
- USER has no pending outbound invitation.
- Regeneration is enabled by setting.

### Main flow

1. USER requests Aura ID regeneration.
2. System checks pending invitation constraints.
3. System generates new unique Aura ID.
4. System updates profile.
5. System returns new Aura ID.

### Alternative flows

- A1: Pending invitation exists. Return `PROFILE_AURA_ID_REGENERATE_BLOCKED`.
- A2: Aura ID generation collision. Retry.

### Postconditions

- Old Aura ID no longer works for future lookup.
- Historical invitations keep old `ReceiverAuraId`.

## 10. UC-07 Send Couple Invitation

### Goal

USER invites partner by Aura ID.

### Preconditions

- Sender is authenticated.
- Sender has no active couple.
- Receiver Aura ID exists.
- Receiver is not sender.
- Receiver has no active couple.

### Main flow

1. USER enters partner Aura ID.
2. System normalizes Aura ID.
3. System finds receiver profile.
4. System checks sender and receiver active couple state.
5. System checks duplicate pending invitation.
6. System checks reverse pending invitation.
7. System creates `CoupleInvitations` with `Pending` status and expiry.
8. System creates notification record for receiver.
9. System returns invitation summary.

### Alternative flows

- A1: Sender enters own Aura ID. Return `COUPLE_CANNOT_INVITE_SELF`.
- A2: Receiver not found. Return `PROFILE_AURA_ID_NOT_FOUND`.
- A3: Duplicate pending exists. Return `INVITATION_ALREADY_PENDING`.
- A4: Reverse pending exists. Return `INVITATION_REVERSE_PENDING_EXISTS`.
- A5: Either user already has active couple. Return `COUPLE_ALREADY_ACTIVE`.

## 11. UC-08 Respond To Couple Invitation

### Goal

Receiver accepts or rejects invitation.

### Preconditions

- Invitation exists.
- Current user is receiver.
- Invitation status is `Pending`.
- Invitation is not expired.

### Main flow: accept

1. Receiver chooses accept.
2. System starts database transaction.
3. System locks invitation row or uses concurrency token.
4. System re-checks invitation status and expiry.
5. System re-checks active couple state for both users.
6. System creates `Couples` row.
7. System creates two active `CoupleMembers`.
8. System sets invitation `Accepted`.
9. System creates couple settings.
10. System creates notification for sender.
11. System commits transaction.
12. System returns couple summary.

### Main flow: reject

1. Receiver chooses reject.
2. System validates receiver and pending status.
3. System sets invitation `Rejected`.
4. System records responded time.
5. System returns invitation summary.

### Exception flows

- Concurrent accept returns `INVITATION_ACCEPT_CONCURRENCY_CONFLICT`.
- Already accepted/rejected/cancelled returns `INVITATION_NOT_PENDING`.
- Expired returns `INVITATION_EXPIRED`.

## 12. UC-09 Disconnect Couple

### Goal

USER ends active couple connection while retaining history.

### Preconditions

- USER is active member of active couple.

### Main flow

1. USER requests disconnect.
2. System validates active couple membership.
3. System starts transaction.
4. System sets couple status to `Disconnected`.
5. System sets `DisconnectedAt`.
6. System sets active couple members to `Left` and `LeftAt`.
7. System cancels pending invitations involving both users where applicable.
8. System creates notifications.
9. System writes audit log-ready event.
10. System commits.
11. System returns disconnected couple summary.

### Postconditions

- Former members can read history.
- Shared writes are blocked.
- Each user can create a new active couple.
- Reconnecting same two users creates a new `Couples` row.

## 13. UC-10 View Dashboard

### Goal

USER sees a private couple dashboard.

### Preconditions

- USER has active couple.

### Main flow

1. USER opens dashboard.
2. System finds active couple.
3. System calculates days together from relationship start date.
4. System loads partner summary.
5. System loads milestone summary.
6. System loads feature summaries: memories, date plans, food items, piggy goals.
7. System returns dashboard response.

### Alternative flows

- A1: No active couple. Return profile state with "not connected" dashboard.
- A2: Couple disconnected. Return read-only history dashboard or no active couple response depending API design.

## 14. UC-11 Manage Memories

### Goal

USER stores important couple memories.

### Main flow: create

1. USER opens Memory Map.
2. USER enters title, date, type, location, note, optional image.
3. System validates active couple.
4. System validates fields and file policy.
5. System creates memory.
6. System links files if provided.
7. System returns memory detail.

### Main flow: list

1. USER requests memories with pagination/filter/sort.
2. System validates query.
3. System returns paged memory list.

### Main flow: update/delete/favorite

1. USER selects memory.
2. System validates membership and active couple.
3. System applies update, soft-delete, or favorite flag.
4. System returns updated state.

### Exceptions

- Disconnected couple returns `MEMORY_COUPLE_READONLY`.
- Too many files returns `MEMORY_FILE_LIMIT_EXCEEDED`.

## 15. UC-12 Manage Food Roulette

### Goal

USER maintains food options and randomly selects one.

### Main flow

1. USER adds food item.
2. System validates active couple and duplicate name.
3. System saves food item.
4. USER requests roulette spin.
5. System loads active food items.
6. System randomly selects one.
7. System stores spin history.
8. System returns selected result.

### Exceptions

- No food item returns `FOOD_ROULETTE_EMPTY`.
- Disconnected couple returns `FOOD_COUPLE_READONLY`.

## 16. UC-13 Manage Date Plans

### Goal

USER creates and tracks shared date plans.

### Main flow

1. USER creates date plan with title, planned time/date, place, budget, note.
2. System validates active couple.
3. System saves date plan as `Draft` or `Planned`.
4. USER adds activities and checklist items.
5. USER changes status to `Done` or `Cancelled`.
6. USER optionally writes diary note after completion.

### Status rules

- Draft can become Planned, Cancelled, Archived.
- Planned can become Done, Cancelled, Archived.
- Done can become Archived.
- Cancelled can become Archived.
- Archived is read-only for normal user changes.

## 17. UC-14 Manage Piggy Bank Goals

### Goal

USER tracks shared saving progress through a manual ledger of contribution, withdrawal, and adjustment records.

### Main flow

1. USER creates goal with name, target amount, currency, target date.
2. System validates active couple.
3. System saves goal as `Active`.
4. USER adds contribution, withdrawal, or adjustment transaction.
5. System starts transaction.
6. System validates goal status and RowVersion/lock.
7. System validates transaction type and positive amount.
8. System inserts transaction.
9. System updates current amount.
10. System prevents current amount from going below zero.
11. System commits.
12. System returns updated goal.

### Transaction type rules

- Contribution increases current amount.
- Withdrawal decreases current amount.
- Adjustment can increase or decrease current amount and should require a note/reason.
- This flow does not move real money. It only records what the couple manually says they saved or used.

### Exceptions

- Amount invalid returns `PIGGY_AMOUNT_INVALID`.
- Current amount would go negative returns `PIGGY_CURRENT_AMOUNT_NEGATIVE`.
- Concurrent update returns `PIGGY_GOAL_CONCURRENCY_CONFLICT`.
- Archived goal returns `PIGGY_GOAL_ARCHIVED`.

## 18. UC-15 Manage Notifications

### Goal

USER reads system-generated notifications.

### Main flow

1. USER opens notification list.
2. System returns paged notifications.
3. USER marks one notification as read.
4. System updates `ReadAt`.
5. USER marks all as read.
6. System updates all unread notifications for user.

### V1 limitation

Notifications are database-only. No email/push.

## 19. UC-16 Create Report Or Support Ticket

### MVP decision

This is optional for V1 implementation. Tables exist to avoid redesign, but full workflow can wait until Phase 3.

### Main flow: support ticket

1. USER creates ticket with subject/message.
2. System validates user and content.
3. System creates `SupportTickets`.
4. System creates first `SupportTicketMessages`.
5. System returns ticket summary.

### Main flow: report

1. USER reports memory, diary note, user, or other target.
2. System validates target visibility.
3. System creates report with `Pending` status.
4. System returns report summary.

## 20. UC-17 Handle Report/Support Ticket

### MVP decision

Phase 3.

Manager can:

- List queue.
- Assign case.
- Add note.
- Change status.
- Resolve/reject/close.

## 21. UC-18 Manage Users/Settings/Audit

### MVP decision

Phase 3.

Admin can:

- View users.
- Lock/unlock user.
- Force logout user.
- Manage roles/permissions.
- Manage app settings.
- View audit logs.

## 22. Review Checklist

- [ ] Auth use cases approved.
- [ ] Couple invitation and disconnect rules approved.
- [ ] Memory/DatePlan/PiggyBank scope approved.
- [ ] Report/support/admin deferred scope approved.
- [ ] Error codes mapped in `error-code-standard-v1.md`.
- [ ] API endpoints mapped in `api-contract-v1.md`.
