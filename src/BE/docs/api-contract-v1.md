# DatingWeb API Contract V1

> **THỨ TỰ ƯU TIÊN TÀI LIỆU (DOCUMENTATION PRECEDENCE RULE - G00 BASELINE):**
> 1. docs/implementation/approved-decisions-phase12.md (Các quyết định kiến trúc và nghiệp vụ đã duyệt D01–D11).
> 2. docs/implementation/delivery-contract-phase12.md (Hợp đồng chuyển giao chi tiết Phase 1/2, wire contracts hiện hữu, planned changes, ma trận phân quyền và DTOs).
> 3. Mã nguồn implementation thực tế trong src/BE (Controllers, DTOs, Services, EntityConfigurations).
> 4. docs/api-contract-v1.md, docs/backend-business-rules-v1.md, docs/acceptance-criteria-v1.md: Tài liệu đặc tả nền tảng. Khi có bất kỳ điểm khác biệt nào với delivery-contract-phase12.md, tài liệu delivery-contract-phase12.md giữ vai trò căn cứ pháp lý cao nhất để nghiệm thu và kiểm thử.

> Delivery update 02/01/2027 (**v1.0.1 — Release Gate Complete**): Đồng bộ các quy tắc hợp đồng v1.0.1 đã triển khai và kiểm chứng (**588 / 588 tests PASS**): `PasswordMaxLength = 128` trên Register/Login/Reset/Change Password, 5 policy Rate Limiting (gồm `couple-invitations` `10 req / 3600s` -> `429 COMMON_RATE_LIMITED` + `Retry-After`), purpose-level RBAC trên `POST /api/files` (`403 AUTH_PERMISSION_REQUIRED`), BOLA guard `Report.User` (`404 REPORT_TARGET_NOT_FOUND`), và 5 mã `*_CONCURRENCY_CONFLICT` mới tách riêng theo aggregate (`COUPLE_`, `DATE_PLAN_`, `FOOD_ITEM_`, `MEMORY_`, `FILE_`).
>
> Delivery update 17/11/2026: [approved Phase 1/2 decisions](implementation/approved-decisions-phase12.md) supersede corresponding draft rules here, including activity startTime/endTime, history/withdraw, ledger direction and notification settings. G00 reconciled detailed DTOs/errors/AC before implementation. Gemini delivery notes live in `src/BE/AgentReport/README.md` (local-only, git-ignored).

Created date: 2026-07-12
Last updated: 2027-01-02
Owner: Tom
Status: Synced & Implemented (v1.0.1 Release Gate Complete)

## 1. Purpose

This document defines the planned backend API contract for DatingWeb V1. It is intentionally detailed enough for backend implementation and frontend integration, but still draft until implementation begins.

## 2. Global API Standards

### Base path

```text
/api
```

### Versioning decision

V1 can start without URL versioning for speed:

```text
/api/auth/login
```

If versioning is added later:

```text
/api/v1/auth/login
```

### Authentication

Use Bearer token:

```http
Authorization: Bearer {accessToken}
```

JWT authentication and authorization are mandatory for V1. Access tokens must be signed JWTs, and private APIs must be protected by role/policy authorization.

### Roles

System role codes:

- `USER`
- `MANAGER`
- `ADMIN`

Do not use `CUSTOMER`.

Role and permission baseline is defined in `role-permission-baseline-v1.md`.

### Response envelope

```json
{
  "success": true,
  "message": "OK",
  "data": {},
  "errors": []
}
```

### Paged response data

```json
{
  "items": [],
  "pageNumber": 1,
  "pageSize": 20,
  "totalItems": 0,
  "totalPages": 0,
  "hasPreviousPage": false,
  "hasNextPage": false
}
```

### List query standard

Common query:

```text
pageNumber=1
pageSize=20
sortBy=createdAt
sortDirection=desc
keyword=
```

Rules:

- `pageNumber` minimum is 1.
- `pageSize` default is 20.
- `pageSize` max default is 100.
- `sortBy` must be mapped through endpoint whitelist.
- `sortDirection` accepts `asc` or `desc`.

### v1.0.1 Security, Password, Rate-Limiting & Concurrency Contract

- **Password bounds (`AuthOptions`)**: `PasswordMinLength = 8` (non-whitespace) and `PasswordMaxLength = 128` enforced pre-hashing across `POST /api/auth/register`, `POST /api/auth/login` (fast-fail `401 AUTH_INVALID_CREDENTIALS`), `POST /api/auth/reset-password`, and `POST /api/auth/change-password` (`400 VALIDATION_MAX_LENGTH` / `AUTH_CURRENT_PASSWORD_INVALID`).
- **Rate limiting (`RateLimitingOptions` → `429 COMMON_RATE_LIMITED` + `Retry-After` header + `details.retryAfterSeconds`)**:
  - `auth-login`: `10 req / 60s` per client IP (`POST /api/auth/login`, `/refresh`).
  - `auth-otp`: `5 req / 60s` per client IP (`register`, `verify-email`, `resend-email-verification`, `forgot-password`, `reset-password`).
  - `aura-lookup`: `15 req / 60s` per `UserId` (fallback IP) (`GET /api/users/by-aura/{auraId}`).
  - `file-upload`: `20 req / 60s` per `UserId` (`POST /api/files`).
  - `couple-invitations`: **`10 req / 3600s`** per `UserId` (`POST /api/couple-invitations`).
- **Aggregate-specific optimistic concurrency (`409 Conflict`)**: `COUPLE_CONCURRENCY_CONFLICT`, `DATE_PLAN_CONCURRENCY_CONFLICT`, `FOOD_ITEM_CONCURRENCY_CONFLICT`, `MEMORY_CONCURRENCY_CONFLICT`, `FILE_CONCURRENCY_CONFLICT` (added in v1.0.1), alongside `PIGGY_GOAL_CONCURRENCY_CONFLICT`, `INVITATION_ACCEPT_CONCURRENCY_CONFLICT`, `REPORT_CONCURRENCY_CONFLICT`, and `SUPPORT_TICKET_CONCURRENCY_CONFLICT`.
- **Body size & headers**: Kestrel default `MaxRequestBodySize = 2 MiB` (`2,097,152` bytes), dynamically raised on `POST /api/files` to `File.MaxUploadSizeMb` (up to `50 MB` + multipart overhead); Nginx enforces `2m` globally and `52m` on `^/api/files/?$`. Every response carries `X-Correlation-Id`.

## 3. Auth APIs

### POST /api/auth/register

Role: Anonymous

Purpose: Create an account and send a one-time email confirmation code. The account cannot sign in until the code is verified.

Request:

```json
{
  "email": "tom@example.com",
  "userName": "tom",
  "password": "string",
  "displayName": "Tom"
}
```

Response `201`:

```json
{
  "id": "guid",
  "email": "tom@example.com",
  "userName": "tom",
  "displayName": "Tom",
  "auraId": "AURA8X2K",
  "requiresEmailVerification": true,
  "verificationCodeExpiresAt": "2026-07-12T12:10:00Z"
}
```

Errors:

- `USER_EMAIL_ALREADY_EXISTS`
- `USER_USERNAME_ALREADY_EXISTS`
- `VALIDATION_REQUIRED`
- `VALIDATION_MIN_LENGTH` (`PasswordMinLength = 8`)
- `VALIDATION_MAX_LENGTH` (`PasswordMaxLength = 128`)
- `VALIDATION_INVALID_FORMAT`
- `COMMON_RATE_LIMITED` (`429`, policy `auth-otp`: `5 req / 60s`)

### POST /api/auth/verify-email

Role: Anonymous

Purpose: Verify the six-digit code sent to the registered email address. A successful verification returns JWT access and refresh tokens, so the user enters the app immediately.

Request:

```json
{
  "email": "tom@example.com",
  "code": "123456"
}
```

Response `200`: same token response as login.

Errors:

- `AUTH_EMAIL_OTP_INVALID`
- `AUTH_EMAIL_OTP_EXPIRED`
- `AUTH_EMAIL_OTP_TOO_MANY_ATTEMPTS`
- `AUTH_EMAIL_DELIVERY_UNAVAILABLE`

### POST /api/auth/resend-email-verification

Role: Anonymous

Request:

```json
{
  "email": "tom@example.com"
}
```

Response `200`:

```json
{
  "email": "tom@example.com",
  "verificationCodeExpiresAt": "2026-07-12T12:10:00Z"
}
```

The endpoint enforces a 60-second resend cooldown and returns `AUTH_EMAIL_OTP_RESEND_TOO_SOON` when the user requests another code too quickly.

### POST /api/auth/login

Role: Anonymous

Request:

```json
{
  "login": "tom@example.com",
  "password": "string"
}
```

Response `200`:

```json
{
  "accessToken": "jwt",
  "refreshToken": "opaque-token",
  "expiresAt": "2026-07-12T12:30:00Z",
  "user": {
    "id": "guid",
    "email": "tom@example.com",
    "displayName": "Tom",
    "roles": ["USER"]
  }
}
```

Errors:

- `AUTH_INVALID_CREDENTIALS`
- `AUTH_USER_LOCKED`
- `AUTH_USER_DELETED`
- `AUTH_EMAIL_NOT_CONFIRMED`

### POST /api/auth/refresh

Role: Anonymous or authenticated

Request:

```json
{
  "refreshToken": "opaque-token"
}
```

Response `200`: same token response as login.

Errors:

- `AUTH_REFRESH_TOKEN_INVALID`
- `AUTH_REFRESH_TOKEN_EXPIRED`
- `AUTH_REFRESH_TOKEN_REUSED`
- `AUTH_REFRESH_TOKEN_REVOKED`

### POST /api/auth/logout

Role: USER

Request:

```json
{
  "refreshToken": "opaque-token"
}
```

Response `200`:

```json
{
  "loggedOut": true
}
```

### POST /api/auth/logout-all

Role: USER

Response `200`:

```json
{
  "revokedTokenCount": 3
}
```

### POST /api/auth/forgot-password, /reset-password, /change-password & GET /api/auth/me *(Phase 5 / v1.0.1)*

- `POST /api/auth/forgot-password` (`AllowAnonymous`, rate-limited `auth-otp` `5/60s`): anti-enumeration `200 OK` dispatch for OTP password reset via `MailKit 5.2.1` (`SmtpTimeoutSeconds = 15`).
- `POST /api/auth/reset-password` (`AllowAnonymous`, rate-limited `auth-otp` `5/60s`): validates 6-digit OTP & `PasswordMinLength = 8`..`PasswordMaxLength = 128`, rotates `SecurityStamp`, revokes all refresh tokens, emits SignalR `SessionRevoked`. Errors: `AUTH_PASSWORD_RESET_CODE_INVALID`, `AUTH_PASSWORD_RESET_CODE_EXPIRED`, `AUTH_PASSWORD_RESET_TOO_MANY_ATTEMPTS`, `VALIDATION_MAX_LENGTH`.
- `POST /api/auth/change-password` (`[Authorize]` — all roles `USER`/`MANAGER`/`ADMIN`): validates current password & new password (`8..128` chars, must differ), rotates `SecurityStamp`, revokes all refresh tokens, emits `SessionRevoked`. Errors: `AUTH_CURRENT_PASSWORD_INVALID`, `AUTH_NEW_PASSWORD_SAME_AS_CURRENT`, `VALIDATION_MAX_LENGTH`.
- `GET /api/auth/me` (`[Authorize]`): returns authenticated user identity, roles, and effective permission codes.

## 4. Profile APIs

### GET /api/me

Role: USER

Response:

```json
{
  "id": "guid",
  "email": "tom@example.com",
  "userName": "tom",
  "displayName": "Tom",
  "avatarUrl": null,
  "auraId": "AURA8X2K",
  "status": "Active",
  "activeCoupleId": "guid-or-null"
}
```

### PUT /api/me/profile

Role: USER

Request:

```json
{
  "displayName": "Tom",
  "bio": "string",
  "birthDate": "2000-01-01",
  "avatarFileId": "guid-or-null"
}
```

Response: updated profile.

### POST /api/me/aura-id/regenerate

Role: USER

Response:

```json
{
  "auraId": "NEW9X2K"
}
```

Errors:

- `PROFILE_AURA_ID_REGENERATE_BLOCKED`
- `PROFILE_AURA_ID_ALREADY_EXISTS`

### GET /api/users/by-aura/{auraId}

Role: USER

Purpose: Minimal lookup before sending invitation.

Response:

```json
{
  "auraId": "AURA8X2K",
  "displayName": "Partner",
  "avatarUrl": null
}
```

Errors:

- `PROFILE_AURA_ID_NOT_FOUND`

## 5. Couple Invitation APIs

### POST /api/couple-invitations

Role: USER (`CanManageOwnCouple`), rate-limited by policy `couple-invitations` (**`10 req / 3600s`** per `UserId` → `429 COMMON_RATE_LIMITED` + `Retry-After`)

Request:

```json
{
  "receiverAuraId": "AURA8X2K",
  "message": "Let's connect"
}
```

Response `201`:

```json
{
  "id": "guid",
  "senderUserId": "guid",
  "receiverAuraId": "AURA8X2K",
  "receiverDisplayName": "Partner",
  "status": "Pending",
  "expiresAt": "2026-07-19T00:00:00Z",
  "createdAt": "2026-07-12T00:00:00Z"
}
```

Errors:

- `COUPLE_CANNOT_INVITE_SELF`
- `PROFILE_AURA_ID_NOT_FOUND`
- `COUPLE_ALREADY_ACTIVE`
- `INVITATION_ALREADY_PENDING`
- `INVITATION_REVERSE_PENDING_EXISTS`
- `COMMON_RATE_LIMITED` (`429`, `couple-invitations` `10 req / 3600s` + `Retry-After`)

### GET /api/couple-invitations

Role: USER

Query:

```text
box=inbox|sent
status=Pending
pageNumber=1
pageSize=20
```

Response: paged invitation summaries.

### POST /api/couple-invitations/{id}/accept

Role: USER

Request: send an empty object to use today's date, or set a past/current date if the relationship began earlier.

```json
{
  "relationshipStartDate": "2024-02-14"
}
```

Response:

```json
{
  "coupleId": "guid",
  "displayName": null,
  "relationshipStartDate": "2026-07-12",
  "status": "Active"
}
```

Errors:

- `INVITATION_NOT_FOUND`
- `INVITATION_RECEIVER_ONLY`
- `INVITATION_EXPIRED`
- `INVITATION_NOT_PENDING`
- `COUPLE_ALREADY_ACTIVE`
- `INVITATION_ACCEPT_CONCURRENCY_CONFLICT`
- `VALIDATION_OUT_OF_RANGE` when the relationship start date is in the future

### POST /api/couple-invitations/{id}/reject

Role: USER

Response: invitation summary with `Rejected` status.

### POST /api/couple-invitations/{id}/cancel

Role: USER

Response: invitation summary with `Cancelled` status.

Errors:

- `INVITATION_SENDER_ONLY`
- `INVITATION_NOT_PENDING`

## 6. Couple APIs

### GET /api/couples/current

Role: USER

Response:

```json
{
  "id": "guid",
  "displayName": "Tom & Partner",
  "relationshipStartDate": "2026-07-12",
  "daysTogether": 1,
  "status": "Active",
  "members": [
    {
      "userId": "guid",
      "displayName": "Tom",
      "avatarUrl": null,
      "memberRole": "Owner"
    }
  ]
}
```

The endpoint is the source of truth after login, refresh, or pairing. A client with no active couple receives `404 COUPLE_NOT_FOUND` and should continue to show the Aura pairing flow.

### GET /api/couples/current/disconnection-request

Role: USER, active couple member

Returns the active cancellation request visible to the current couple. If no pending or partner-rejected request exists, returns `404 COUPLE_DISCONNECTION_REQUEST_NOT_FOUND`.

### POST /api/couples/current/disconnection-requests

Role: USER, active couple member

Creates a cancellation request; it does not disconnect the couple immediately.

Request:

```json
{
  "reason": "Lý do xin hủy ghép đôi của người gửi"
}
```

Response: `201 Created` with the request below.

```json
{
  "id": "guid",
  "coupleId": "guid",
  "requestedByUserId": "guid",
  "requestedByDisplayName": "Tom",
  "requestReason": "Lý do xin hủy ghép đôi của người gửi",
  "respondedByUserId": null,
  "partnerReason": null,
  "status": "PendingPartnerApproval",
  "createdAt": "2026-07-15T00:00:00Z",
  "respondedAt": null
}
```

Errors:

- `COUPLE_NOT_FOUND`
- `COUPLE_NOT_ACTIVE`
- `COUPLE_MEMBER_NOT_FOUND`
- `COUPLE_DISCONNECTION_REQUEST_ALREADY_PENDING`

### POST /api/couples/current/disconnection-requests/{requestId}/respond

Role: USER, the other active member of the request's couple

The partner must provide a reason for either decision. `approve: true` disconnects the couple atomically; `approve: false` keeps it active and records the partner's reason for later admin review.

Request:

```json
{
  "approve": true,
  "reason": "Tôi đồng ý hủy ghép đôi."
}
```

Response: `200 OK` with the cancellation-request response; status is `PartnerApproved` or `PartnerRejected`.

Errors:

- `COUPLE_DISCONNECTION_REQUEST_NOT_FOUND`
- `COUPLE_DISCONNECTION_REQUEST_RESPONDER_ONLY`
- `COUPLE_DISCONNECTION_REQUEST_NOT_PENDING`

### POST /api/couples/current/disconnection-requests/{requestId}/escalate

Role: USER, the active member who created a `PartnerRejected` request, or an overdue `PendingPartnerApproval` request

Moves the request, its original reason, and the partner's response into `PendingAdminReview`. The endpoint accepts no replacement reason, preserving the recorded statements for review.

Errors:

- `COUPLE_DISCONNECTION_REQUEST_REQUESTER_ONLY`
- `COUPLE_DISCONNECTION_REQUEST_NOT_ESCALATABLE`

### GET /api/admin/couple-disconnection-requests/pending

Role: ADMIN (`CanManageUsers` permission)

Lists requests awaiting Admin review, including the requester reason and partner reason.

### POST /api/admin/couple-disconnection-requests/{requestId}/decision

Role: ADMIN (`CanManageUsers` permission)

Request:

```json
{
  "approve": true,
  "reason": "The submitted reasons meet the review policy."
}
```

An approved decision disconnects the couple atomically; a rejected decision retains the active couple and records the Admin decision reason.

### GET /api/couples/history

Role: USER

Response: paged couple history.

## 7. Dashboard APIs

### GET /api/dashboard

Role: USER

Response:

```json
{
  "hasActiveCouple": true,
  "couple": {
    "id": "guid",
    "relationshipStartDate": "2026-07-12",
    "daysTogether": 1
  },
  "partner": {
    "displayName": "Partner",
    "avatarUrl": null
  },
  "summaries": {
    "memories": 5,
    "datePlans": 2,
    "foodItems": 10,
    "activePiggyGoals": 1
  },
  "upcomingMilestones": []
}
```

## 8. Memory APIs

### GET /api/memories

Role: USER

Query:

```text
type=Visited
isFavorite=true
fromDate=2026-01-01
toDate=2026-12-31
keyword=beach
sortBy=memoryDate
sortDirection=desc
pageNumber=1
pageSize=20
```

Response: paged memory summaries.

### POST /api/memories

Role: USER

Request:

```json
{
  "title": "First date",
  "note": "Short note",
  "memoryDate": "2026-07-12",
  "type": "Visited",
  "locationName": "Cafe",
  "latitude": 10.762622,
  "longitude": 106.660172,
  "fileIds": ["guid"]
}
```

Response `201`: memory detail.

Errors:

- `MEMORY_COUPLE_READONLY`
- `MEMORY_FILE_LIMIT_EXCEEDED`
- `MEMORY_LOCATION_INVALID`

### GET /api/memories/{id}

Role: USER

Response: memory detail.

### PUT /api/memories/{id}

Role: USER

Response: updated memory detail.

### DELETE /api/memories/{id}

Role: USER

Response:

```json
{
  "deleted": true
}
```

### POST /api/memories/{id}/favorite

Role: USER

Request:

```json
{
  "isFavorite": true
}
```

## 9. Food Roulette APIs

### GET /api/food-items

Role: USER

Response: paged food items.

### POST /api/food-items

Role: USER

Request:

```json
{
  "name": "Pizza",
  "category": "Dinner",
  "note": "Partner likes this",
  "weight": 1
}
```

Response `201`: food item detail.

### PUT /api/food-items/{id}

Role: USER

Response: updated food item.

### DELETE /api/food-items/{id}

Role: USER

Response:

```json
{
  "deleted": true
}
```

### POST /api/food-roulette/spins

Role: USER

Request:

```json
{
  "category": "Dinner"
}
```

Response:

```json
{
  "spinId": "guid",
  "selectedFoodItem": {
    "id": "guid",
    "name": "Pizza"
  },
  "spunAt": "2026-07-12T00:00:00Z"
}
```

Errors:

- `FOOD_ROULETTE_EMPTY`

## 10. Date Plan APIs

### GET /api/date-plans

Role: USER

Query:

```text
status=Planned
fromDate=2026-07-01
toDate=2026-07-31
sortBy=plannedAt
sortDirection=asc
pageNumber=1
pageSize=20
```

### POST /api/date-plans

Role: USER

Request:

```json
{
  "title": "Movie night",
  "description": "Watch a film together",
  "plannedAt": "2026-07-20T12:00:00Z",
  "locationName": "Cinema",
  "budgetAmount": 300000,
  "currencyCode": "VND",
  "coverFileId": null
}
```

Response `201`: date plan detail.

### PUT /api/date-plans/{id}

Role: USER

Response: updated detail.

### POST /api/date-plans/{id}/status

Role: USER

Request:

```json
{
  "status": "Done"
}
```

Errors:

- `DATE_PLAN_INVALID_STATUS_TRANSITION`

### POST /api/date-plans/{id}/activities

Role: USER

Request:

```json
{
  "title": "Dinner",
  "description": "Before movie",
  "startAt": "2026-07-20T10:00:00Z",
  "endAt": "2026-07-20T11:00:00Z",
  "sortOrder": 1
}
```

### PUT /api/date-plans/{id}/activities/{activityId}

Role: USER

### DELETE /api/date-plans/{id}/activities/{activityId}

Role: USER

### POST /api/date-plans/{id}/checklist-items

Role: USER

Request:

```json
{
  "title": "Buy tickets",
  "sortOrder": 1
}
```

### POST /api/date-plans/{id}/checklist-items/{itemId}/complete

Role: USER

Request:

```json
{
  "isCompleted": true
}
```

### POST /api/date-plans/{id}/diary-notes

Role: USER

Request:

```json
{
  "content": "It was a good date.",
  "visibility": "CoupleOnly"
}
```

## 11. Piggy Bank APIs

### GET /api/piggy-bank/goals

Role: USER

Query:

```text
status=Active
pageNumber=1
pageSize=20
```

### POST /api/piggy-bank/goals

Role: USER

Request:

```json
{
  "name": "Da Lat trip",
  "targetAmount": 5000000,
  "currencyCode": "VND",
  "targetDate": "2026-12-31"
}
```

Response `201`: goal detail.

### PUT /api/piggy-bank/goals/{id}

Role: USER

Response: updated goal detail.

### POST /api/piggy-bank/goals/{id}/archive

Role: USER

Response: archived goal detail.

### GET /api/piggy-bank/goals/{id}/transactions

Role: USER

Response: paged transactions.

### POST /api/piggy-bank/goals/{id}/transactions

Role: USER

Request:

```json
{
  "type": "Contribution",
  "amount": 200000,
  "note": "Saved from coffee budget",
  "expectedRowVersion": "base64-row-version"
}
```

Allowed V1 transaction types:

- `Contribution`: increases current amount.
- `Withdrawal`: decreases current amount.
- `Adjustment`: increases or decreases current amount and should include a reason in `note`.

This endpoint records a manual ledger entry only. It does not trigger real payment, bank, wallet, or transfer behavior.

Response:

```json
{
  "goalId": "guid",
  "currentAmount": 1200000,
  "rowVersion": "base64-row-version",
  "transaction": {
    "id": "guid",
    "amount": 200000,
    "type": "Contribution"
  }
}
```

Errors:

- `PIGGY_AMOUNT_INVALID`
- `PIGGY_TRANSACTION_TYPE_INVALID`
- `PIGGY_GOAL_CONCURRENCY_CONFLICT`
- `PIGGY_CURRENT_AMOUNT_NEGATIVE`

## 12. Notification APIs

### GET /api/notifications

Role: USER

Query:

```text
isRead=false
pageNumber=1
pageSize=20
```

### POST /api/notifications/{id}/read

Role: USER

Response:

```json
{
  "id": "guid",
  "isRead": true,
  "readAt": "2026-07-12T00:00:00Z"
}
```

### POST /api/notifications/read-all

Role: USER

Response:

```json
{
  "updatedCount": 5
}
```

## 13. File APIs

### POST /api/files

Role: Authenticated (`[Authorize]` — hỗ trợ `USER`, `MANAGER`, `ADMIN`), rate-limited by `file-upload` (`20 req / 60s` per `UserId`), Kestrel dynamic body limit aligned to `File.MaxUploadSizeMb` (up to `50 MB` + multipart overhead; Nginx `52m` on `^/api/files/?$`).

Content-Type: `multipart/form-data`

Form fields:

- `file`
- `purpose` (required; **purpose-level RBAC enforced in v1.0.1** — unauthorized callers receive `403 Forbidden` with `AUTH_PERMISSION_REQUIRED`):
  - `Avatar` → requires `CanManageOwnProfile`
  - `MemoryImage` → requires `CanManageOwnMemories`
  - `DatePlanCover` → requires `CanManageOwnDatePlans`
  - `CoupleHeroBackground` → requires `CanManageOwnCouple`
  - `SupportAttachment` → requires `CanCreateSupportTicket` OR `CanManageSupportTickets` (non-couple-scoped, `.jpg/.jpeg/.png/.webp`, tối đa cấu hình `File.MaxUploadSizeMb` mặc định `10 MB`).

Additional errors: `AUTH_PERMISSION_REQUIRED` (`403`), `FILE_CONCURRENCY_CONFLICT` (`409`), `COMMON_RATE_LIMITED` (`429`).

### GET /api/files/{id}/content

Role: Authenticated (`[Authorize]`). Kiểm tra quyền sở hữu / thành viên couple / visibility; từ Phase 3 hỗ trợ:
- Staff có `CanManageSupportTickets` đọc `SupportAttachment` của ticket.
- Staff có `CanManageReports` / `CanModerateUserContent` đọc `MemoryImage` / `DatePlanCover` **chỉ khi gắn với `Report`** (kể cả khi `MemoryStatus.Hidden`) kèm ghi nhận `AuditLog` (`Moderation.EvidenceFile.Viewed`).

## 13B. User Reports & Support Tickets APIs (Phase 3 — Hardened v1.0.1)

### Reports (`Policy: CanCreateReport`)

- `POST /api/reports` — Tạo báo cáo (`TargetType`: `Memory | Diary | User | Other`; BOLA `404 REPORT_TARGET_NOT_FOUND` nếu target không tồn tại / khác couple / `Private` của partner / hoặc từ v1.0.1 khi `TargetType = User` mà không phải đối tác hiện tại/cũ hoặc người có lịch sử lời mời kết đôi; `409 REPORT_DUPLICATE_OPEN` được bảo vệ thêm bởi filtered unique index `UX_Reports_OpenTargetPerReporter` ở Migration 12).
- `GET /api/reports/my` — Danh sách báo cáo do user gửi (phân trang, lọc `status`).
- `GET /api/reports/my/{id}` — Chi tiết báo cáo của user (tuyệt đối không trả `ReportNotes` nội bộ).

### Support Tickets (`Policy: CanCreateSupportTicket`)

- `POST /api/support-tickets` — Tạo ticket + tin nhắn đầu tiên atomic (hỗ trợ `attachmentFileId` mục đích `SupportAttachment`).
- `GET /api/support-tickets/my` — Danh sách ticket của user (phân trang, lọc `status`, `priority`, `search`).
- `GET /api/support-tickets/my/{id}` — Chi tiết ticket + lịch sử tin nhắn.
- `POST /api/support-tickets/my/{id}/messages` — Phản hồi ticket (`409 SUPPORT_TICKET_CLOSED` nếu đã đóng; tự mở lại `InProgress` nếu đang `Resolved`).
- `POST /api/support-tickets/my/{id}/close` — Đóng vĩnh viễn ticket.

## 14. Manager APIs (Phase 3 — Implemented 06/12/2026)

- `GET /api/manager/dashboard` (`CanViewManagerDashboard`) — Số liệu KPI hàng đợi báo cáo, tickets, templates & top 5 mục khẩn cấp.
- `GET /api/manager/reports` (`CanManageReports`) — Hàng đợi báo cáo phân trang (`status`, `targetType`, `assignedToMe`, `unassignedOnly`, `search`).
- `GET /api/manager/reports/{id}` (`CanManageReports`) — Chi tiết báo cáo + bằng chứng nội dung + ghi chú nội bộ + ghi audit `Report.EvidenceViewed`.
- `POST /api/manager/reports/{id}/assign` (`CanManageReports`) — Nhận / phân công xử lý (optimistic concurrency `expectedRowVersion`).
- `POST /api/manager/reports/{id}/notes` (`CanManageReports`) — Thêm ghi chú nội bộ (chỉ hiển thị cho staff).
- `PATCH /api/manager/reports/{id}/status` (`CanManageReports`) — Chuyển trạng thái (`Pending | Reviewing | Resolved | Rejected`) + `resolutionNote` + thông báo & SignalR cho người gửi.
- `POST /api/manager/reports/{id}/moderate-target` (`CanManageReports` + `CanModerateUserContent`) — `Hide` hoặc `Restore` nội dung `Memory` / `Diary` bị báo cáo + thông báo & SignalR `ContentModerated`.
- `GET /api/manager/support-tickets` (`CanManageSupportTickets`) — Danh sách tickets (`status`, `priority`, `assignedToMe`, `unassignedOnly`, `search`).
- `GET /api/manager/support-tickets/{id}` (`CanManageSupportTickets`) — Chi tiết hội thoại ticket.
- `POST /api/manager/support-tickets/{id}/assign` (`CanManageSupportTickets`) — Phân công ticket (`expectedRowVersion`).
- `POST /api/manager/support-tickets/{id}/messages` (`CanManageSupportTickets`) — Staff trả lời ticket (kèm đính kèm tùy chọn) + thông báo & SignalR `SupportTicketUpdated`.
- `PATCH /api/manager/support-tickets/{id}` (`CanManageSupportTickets`) — Cập nhật `status` / `priority` (`expectedRowVersion`).
- `GET /api/manager/templates/food-categories`, `POST`, `PUT /{id}` (`CanManageContentTemplates`) — Quản lý danh mục món ăn kèm `referencedFoodItemCount`.
- `GET /api/manager/templates/milestones`, `POST`, `PUT /{id}` (`CanManageContentTemplates`) — Quản lý mẫu cột mốc (`DayNumber` XOR `MonthNumber`).

## 15. Admin APIs (Phase 3 — Implemented 06/12/2026)

- `GET /api/admin/overview` (`CanManageUsers`) — Số liệu quản trị tổng quan toàn hệ thống.
- `GET /api/admin/users` (`CanManageUsers`) — Danh sách tài khoản phân trang (`search`, `status`, `roleCode`, `hasActiveCouple`).
- `GET /api/admin/users/{id}` (`CanManageUsers`) — Hồ sơ quản trị chi tiết (roles, permissions, active refresh tokens, active couple & partner).
- `POST /api/admin/users/{id}/lock` (`CanManageUsers`) — Khóa tài khoản (chống tự khóa & bảo vệ last active `ADMIN`, thu hồi refresh tokens + xoay `SecurityStamp` + push SignalR `SessionRevoked`, hủy lời mời pending, giữ nguyên Couple Active).
- `POST /api/admin/users/{id}/unlock` (`CanManageUsers`) — Mở khóa tài khoản.
- `POST /api/admin/users/{id}/force-logout` (`CanManageUsers`) — Cưỡng bức đăng xuất toàn bộ phiên + SignalR `SessionRevoked`.
- `DELETE /api/admin/users/{id}` (`CanManageUsers`) — Xóa mềm tài khoản (tự động ngắt kết nối Couple đang hoạt động & gửi thông báo cho đối tác).
- `POST /api/admin/users/{id}/force-regenerate-aura-id` (`CanManageUsers`) — Cấp lại Aura ID và hủy lời mời pending.
- `PUT /api/admin/users/{id}/roles` (`CanManageUsers` + `CanManageRoles`) — Gán vai trò cho user (bảo vệ tự hạ quyền & last active `ADMIN`, xoay `SecurityStamp`).
- `GET /api/admin/couple-disconnection-requests` (`CanManageUsers`) — Danh sách yêu cầu ly thân phân trang (đối chiếu 2 bên) bên cạnh `/pending` & `/{requestId}/decision`.
- `GET /api/admin/roles`, `POST /api/admin/roles`, `PUT /api/admin/roles/{id}/permissions`, `DELETE /api/admin/roles/{id}` (`CanManageRoles`) — Ma trận RBAC (bảo vệ system roles & quyền `CanManageUsers`/`CanManageRoles` của `ADMIN`).
- `GET /api/admin/settings`, `PUT /api/admin/settings/{key}` (`CanManageSystemSettings`) — Quản lý runtime `AppSettings` (ẩn `IsSensitive` ở cả response lẫn AuditLog, invalidate cache tức thì).
- `GET /api/admin/audit-logs`, `GET /api/admin/audit-logs/export?format=csv|json` (`CanViewAuditLogs`) — Truy vấn đa bộ lọc và xuất file kiểm toán an toàn (tối đa 5.000 dòng, chống CSV formula injection).

## 16. API Review Checklist (Verified v1.0.1)

- [x] Every endpoint has role/permission policy decision (including `CanUseUserApp` on `DashboardController` and purpose-level RBAC on `POST /api/files`).
- [x] Every list endpoint has pagination.
- [x] Every `sortBy` is whitelisted.
- [x] Every write endpoint has validation/error mapping (including `PasswordMaxLength = 128` and 9 aggregate-specific `*_CONCURRENCY_CONFLICT` codes).
- [x] Couple data endpoints enforce membership and BOLA guards (`REPORT_TARGET_NOT_FOUND`).
- [x] Disconnected couple data is read-only.
- [x] Token endpoints follow refresh rotation rule (`UX_RefreshTokens_TokenHash`, `SecurityStamp` rotation on reuse).
- [x] Piggy transaction & concurrent aggregates enforce optimistic concurrency (`RowVersion` / `sp_getapplock`) and rate limits (`5` policies including `couple-invitations` `10/3600s`).
