# DatingWeb Backend Business Rules V1

Created date: 2026-07-12
Owner: Tom

## 1. Role Naming

Use `USER` as the only default end-user role name.

Do not use `CUSTOMER` as a role code, enum value, policy name, folder name, API route, or database seed. The word "customer" can appear only in plain business explanation when describing a paying user, not as a system identifier.

Base roles:

- `USER`: normal app user who uses couple features.
- `MANAGER`: operational user who handles reports, support tickets, content templates, and moderation dashboard.
- `ADMIN`: system owner role for user management, role/permission management, system settings, and audit logs.

Role baseline must exist from the beginning. Full Manager/Admin workflows can be deferred, but role constants, permission constants, seed data, and authorization policy names must not be postponed.

## 2. Domain Status Definitions

### Couple

- `Active = 1`: the couple relationship is active and both users can access shared data.
- `Disconnected = 2`: the relationship has ended. Shared data becomes read-only unless a business rule explicitly allows export/delete.
- `Archived = 3`: administrative or retention state after disconnect, used when data should no longer appear in normal user lists.

### CoupleInvitation

- `Pending = 1`: invitation was sent and can still be accepted/rejected.
- `Accepted = 2`: invitation has created an active couple.
- `Rejected = 3`: receiver declined the invitation.
- `Expired = 4`: invitation passed configured expiry time.
- `Cancelled = 5`: sender cancelled before receiver accepted.

### DatePlan

- `Draft = 1`: plan is being prepared and may not have a planned date.
- `Planned = 2`: plan has enough information to be shown as upcoming.
- `Done = 3`: couple marked the date as completed.
- `Cancelled = 4`: plan was cancelled before completion.
- `Archived = 5`: plan is hidden from default lists but retained for history.

### PiggyBankGoal

- `Active = 1`: goal can receive transactions.
- `Completed = 2`: target has been reached or manually marked completed.
- `Archived = 3`: hidden from default lists and no longer accepts new transactions.

### Report

- `Pending = 1`: report was submitted and waits for review.
- `Reviewing = 2`: manager is actively handling the report.
- `Resolved = 3`: valid report has been resolved with an action or decision.
- `Rejected = 4`: report is invalid, duplicate, or no action is needed.

### SupportTicket

- `Open = 1`: user created ticket, not yet handled.
- `InProgress = 2`: manager is handling the ticket.
- `Resolved = 3`: answer or fix was provided.
- `Closed = 4`: ticket is finished and locked from normal replies.

## 3. Couple Disconnect And Reconnect

A user can have only one active couple at a time.

When a couple is disconnected:

- Set `Couples.Status = Disconnected`.
- Set active `CoupleMembers.Status = Left` and `LeftAt = current UTC time`.
- Keep memories, date plans, diary notes, food items, piggy bank goals, and transactions for history.
- Shared couple data becomes read-only for both former partners.
- New shared writes are blocked for the disconnected couple.
- Each user may create a new couple with another user after disconnect.
- Reconnecting the same two users must create a new `Couples` row, not reactivate the old one.
- The old couple remains available only through history/export/admin views.

Reason: a new relationship period needs a clean timeline, clean permissions, and clean audit history. Reusing the old couple would make date counters, piggy bank totals, and permissions ambiguous.

## 4. Aura ID Rules

Aura ID is the public connection identifier for a user profile.

Rules:

- Aura ID must be unique among active, non-deleted profiles.
- Aura ID must not expose database IDs, email, phone number, or predictable sequence.
- Suggested format: uppercase alphanumeric, 8 to 12 characters, no confusing characters such as `O`, `0`, `I`, `1`.
- Aura ID is generated when a user profile is created.
- User can regenerate Aura ID only when there is no pending inbound or outbound invitation.
- Regenerating Aura ID invalidates future lookup by the old Aura ID.
- Historical invitations keep the old `ReceiverAuraId` value for audit/debugging.
- Admin may force regenerate Aura ID for abuse/security reasons.

Config keys:

- `AuraId.Length`
- `AuraId.AllowedCharacters`
- `AuraId.MaxGenerateAttempts`
- `AuraId.AllowUserRegenerate`

## 5. Invitation Duplicate And Two-Way Rules

Duplicate rule:

- The same sender cannot create a second `Pending` invitation to the same receiver Aura ID.
- If a pending invitation already exists, return the existing invitation or return conflict depending on API design.

Two-way rule:

- If user A invites user B and user B invites user A while the first invitation is still pending, the second request must not create a separate pending invitation.
- The system should resolve the two-way case by accepting the existing invitation when both users confirm, or by returning a conflict requiring the receiver to accept/reject the existing one.

Acceptance rule:

- Invitation acceptance must run in a transaction.
- Lock both user active-couple checks and the invitation row.
- Only `Pending` invitation can be accepted.
- If either user already has an active couple, acceptance fails.
- On success, create one active `Couples` row and two active `CoupleMembers` rows, then mark invitation `Accepted`.

## 6. File Upload Policy

Allowed file groups:

- Image: `jpg`, `jpeg`, `png`, `webp`.
- Optional later: short video `mp4`, `mov`.

Default limits:

- Avatar: max 3 MB.
- Memory image: max 10 MB per file, max 10 images per memory.
- Date plan cover: max 10 MB.
- Support attachment: max 10 MB per file, max 5 files per ticket/message.

Security rules:

- Validate by extension and MIME type.
- Store generated server file name, never trust client file name as storage path.
- Keep original file name only as metadata.
- Scan or quarantine suspicious uploads when scanner integration exists.
- Files must be owned by a user or attached to a domain entity.
- Delete should be soft-delete first; physical cleanup can run by scheduled job.

Config keys:

- `File.MaxUploadSizeMb`
- `File.AllowedImageExtensions`
- `File.MemoryMaxImages`
- `File.SupportMaxAttachments`
- `File.StorageProvider`

## 7. List API Query Standard

All list APIs must support consistent pagination.

Default query:

- `pageNumber`: default `1`, minimum `1`.
- `pageSize`: default `20`, maximum from config, default max `100`.
- `sortBy`: must be whitelisted per endpoint.
- `sortDirection`: `asc` or `desc`, default endpoint-specific.
- `keyword`: optional text search where supported.
- Domain filters: status, date range, type, owner, assigned manager, etc.

Response should include:

- `items`
- `pageNumber`
- `pageSize`
- `totalItems`
- `totalPages`
- `hasPreviousPage`
- `hasNextPage`

Never allow raw client-provided column names to be used directly in dynamic SQL or LINQ reflection without whitelist mapping.

## 8. Notification Delivery

V1 stores notifications in database only.

Rules:

- Create `Notifications` records for important events.
- User reads notification list from API.
- `NotificationSettings` controls whether a notification type is generated.
- Email/push are future delivery channels and must be behind provider abstractions.

Future provider config:

- `Notification.EnableEmail`
- `Notification.EnablePush`
- `Notification.EmailProvider`
- `Notification.PushProvider`

## 9. Refresh Token Rotation And Logout

Use refresh token rotation.

JWT authentication and authorization are mandatory V1 backend requirements. They must not be mocked or left as a loose placeholder.

Rules:

- Login creates access token and refresh token.
- Access token must be a real JWT signed with configured issuer/audience/key settings.
- Private APIs must require `[Authorize]` or equivalent policy enforcement.
- Role and policy names must come from constants/seeded permissions, not raw strings in controllers.
- Refresh token request must revoke the used refresh token and issue a new one.
- Reuse of an already revoked refresh token is treated as suspicious and should revoke the whole token family/session.
- Logout revokes the current refresh token.
- Logout all devices revokes all active refresh tokens of the user.
- Admin force logout increments a user security stamp or revokes all refresh tokens for the target user.
- Locked or deleted users cannot refresh token.

Database fields needed:

- token hash, expiry, revoked at, replaced by token id, device info, IP address, created at.

## 10. Audit Log Detail Level

Audit logs must record enough information to investigate important changes without storing sensitive secrets.

Store:

- actor user id
- action
- entity name
- entity id
- UTC timestamp
- request path and method
- IP address and user agent when available
- before data for changed business fields
- after data for changed business fields

Do not store:

- password
- refresh/access token raw value
- OTP/verification secret
- full file binary/base64
- payment secret/provider credential

For large entities, store only changed fields in before/after JSON. For create, before is null. For delete/soft-delete, after contains deleted state.

## 11. Piggy Bank Concurrency

Piggy bank transactions must be consistent.

Piggy Bank V1 is a manual ledger. It tracks money the couple says they saved or used; it does not move real money through a bank, wallet, or payment gateway.

Rules:

- Adding/removing transaction and updating `PiggyBankGoals.CurrentAmount` must happen in one database transaction.
- Use optimistic concurrency with a `RowVersion` column or serializable/update lock on the goal row.
- Amount must be positive at command input; transaction type decides add/subtract.
- Supported V1 transaction types: Contribution, Withdrawal, Adjustment.
- Contribution increases current amount.
- Withdrawal decreases current amount.
- Adjustment can increase or decrease current amount and should require a note/reason.
- Current amount cannot go below zero unless a future rule explicitly allows debt.
- Archived goals cannot receive transactions.
- Completed goals can receive transactions only if business setting allows over-saving; default is blocked.

Config keys:

- `PiggyBank.AllowOverTargetContribution`
- `PiggyBank.AllowCompletedGoalTransaction`

## 12. Invitation Acceptance Concurrency

Invitation acceptance must be idempotent and race-safe.

Rules:

- Use a database transaction.
- Lock invitation row before status transition.
- Re-check active couple status for both users inside the same transaction.
- Create couple and members only once.
- If two requests accept the same invitation concurrently, one succeeds and the other returns current accepted state or conflict.
- If two different invitations involving the same user are accepted concurrently, only one can create an active couple.

Database constraints should enforce the service rule where possible, for example filtered unique indexes for active couple membership.
