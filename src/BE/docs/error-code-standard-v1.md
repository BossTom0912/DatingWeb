# DatingWeb Error Code Standard V1

> **THỨ TỰ ƯU TIÊN TÀI LIỆU (DOCUMENTATION PRECEDENCE RULE - G00 BASELINE):**
> 1. `docs/implementation/approved-decisions-phase12.md` (Các quyết định kiến trúc và nghiệp vụ đã duyệt D01–D11).
> 2. `docs/implementation/delivery-contract-phase12.md` (Hợp đồng chuyển giao chi tiết Phase 1/2, wire contracts hiện hữu, planned changes, ma trận phân quyền và DTOs).
> 3. Mã nguồn implementation thực tế trong `src/BE` (Controllers, DTOs, Services, EntityConfigurations).
> 4. `docs/api-contract-v1.md`, `docs/backend-business-rules-v1.md`, `docs/error-code-standard-v1.md`: Tài liệu đặc tả nền tảng. Khi có bất kỳ điểm khác biệt nào với `delivery-contract-phase12.md`, tài liệu `delivery-contract-phase12.md` giữ vai trò căn cứ pháp lý cao nhất để nghiệm thu và kiểm thử.

> **Cập nhật Baseline G00 (23/11/2026 - Remediation G00-R2):** Đồng bộ mã trạng thái HTTP thực tế của source code hiện hữu (R2-08: locked user 401, invite self 409, email delivery failure 503). Bỏ đề xuất ProblemDetails (R2-12) và khẳng định envelope `ApiResponse<T>` / `ApiError` là chuẩn mực Phase 1/2. Đồng bộ các mã lỗi chuyên biệt cho Date Plan (R2-10) và File (R2-05).

> **Cập nhật Release Gate v1.0.1 (02/01/2027):** Đồng bộ đầy đủ 5 mã `*_CONCURRENCY_CONFLICT` mới tách riêng theo aggregate (`COUPLE_CONCURRENCY_CONFLICT`, `DATE_PLAN_CONCURRENCY_CONFLICT`, `FOOD_ITEM_CONCURRENCY_CONFLICT`, `MEMORY_CONCURRENCY_CONFLICT`, `FILE_CONCURRENCY_CONFLICT`), các mã luồng Forgot/Reset/Change Password (`AUTH_PASSWORD_RESET_*`, `AUTH_CURRENT_PASSWORD_INVALID`, `AUTH_NEW_PASSWORD_SAME_AS_CURRENT`), giới hạn mật khẩu `PasswordMaxLength = 128`, rate limit `couple-invitations` (`10 req / 3600s` -> `429 COMMON_RATE_LIMITED` + `Retry-After`), purpose-level RBAC trên `POST /api/files` (`403 AUTH_PERMISSION_REQUIRED`), và BOLA guard `Report.User` (`404 REPORT_TARGET_NOT_FOUND`). Toàn bộ đã được FE `adapters.ts` ánh xạ và kiểm chứng (588 / 588 tests PASS).
>
> **Cập nhật Phase 3 (06/12/2026):** Đồng bộ toàn bộ 26 mã lỗi Phase 3 đã triển khai trong `ErrorCodes.cs` cho User Reports (`REPORT_*`), Support Tickets (`SUPPORT_TICKET_*`), Manager Content Templates (`TEMPLATE_*`, `MILESTONE_TEMPLATE_*`) và Admin Governance (`ADMIN_*`).

Created date: 2026-07-12
Last updated: 2027-01-02
Owner: Tom / Codex / Antigravity
Status: Implemented & Verified (v1.0.1 Release Gate Complete)

---

## 1. Purpose

This document standardizes API errors so the frontend can handle failures consistently and the backend does not hardcode random response messages.

Every reusable error must have:

- Stable error code (`DOMAIN_REASON` uppercase snake case).
- HTTP status code matching actual backend implementation.
- User-safe message.
- Developer/debug detail when appropriate.
- Optional field-level validation errors.

---

## 2. Response Shape (Standard Envelope)

Baseline Phase 1/2 tiếp tục sử dụng cấu trúc phản hồi chuẩn `ApiResponse<T>` / `ApiError` hiện hữu. Tuyệt đối không thay đổi sang ProblemDetails.

### Success response

```json
{
  "success": true,
  "message": "OK",
  "data": {},
  "errors": []
}
```

### Error response

```json
{
  "success": false,
  "message": "Request failed",
  "data": null,
  "errors": [
    {
      "code": "INVITATION_ALREADY_PENDING",
      "message": "A pending invitation already exists.",
      "field": null,
      "details": null
    }
  ]
}
```

### Validation error response

```json
{
  "success": false,
  "message": "Validation failed",
  "data": null,
  "errors": [
    {
      "code": "VALIDATION_REQUIRED",
      "message": "Email is required.",
      "field": "email",
      "details": null
    }
  ]
}
```

---

## 3. Naming Rules

Error codes use uppercase snake case format:

```text
DOMAIN_REASON
```

Examples:
- `AUTH_INVALID_CREDENTIALS`
- `PROFILE_AURA_ID_ALREADY_EXISTS`
- `INVITATION_ALREADY_PENDING`
- `COUPLE_CANNOT_INVITE_SELF`
- `COUPLE_ALREADY_ACTIVE`
- `PIGGY_GOAL_CONCURRENCY_CONFLICT`
- `PIGGY_GOAL_CURRENCY_LOCKED`

Do not expose internal exception names, SQL errors, stack traces, provider secrets, or raw validation library messages.

---

## 4. HTTP Status Mapping & Implementation Truth (R2-08, R2-12, R4-02, R4-05, R5-01, R5-02, R5-03)

> **Lưu ý quan trọng về trạng thái HTTP thực tế (R2-08, R4-02, R4-03, R4-05, R5-01, R5-02, R5-03):**  
> - **Validation & Model Binding theo từng trường (R4-02, R5-01, R5-02, R5-03):** Với các trường non-nullable trong DTO (như `reason` trong `RespondToCoupleDisconnectionRequest`, `email` trong `ResendEmailVerificationRequest`), nếu client gửi payload thiếu field hoặc `null`, ASP.NET Core `ModelStateInvalidFilter` (`Program.cs:31`) chặn trước controller action và trả về RFC 7807 `ValidationProblemDetails` (HTTP 400) không bọc trong `ApiResponse<T>` và không có `errors[].code`.  
>   Khi client gửi chuỗi rỗng `""` hoặc toàn khoảng trắng `"   "`: dữ liệu bind thành công qua MVC và đi vào service validation của từng endpoint riêng biệt. Tuyệt đối KHÔNG suy diễn mã lỗi nghiệp vụ chỉ từ kiểu non-nullable của DTO, và KHÔNG khái quát mọi chuỗi rỗng thành `VALIDATION_MIN_LENGTH` (R5-02). Cụ thể:  
>   + Đối với `reason` trong disconnection requests (`CoupleService.ValidateReason`, `CoupleService.cs:214-225`): chuỗi rỗng, whitespace hoặc sau trim ngắn hơn `_disconnectionOptions.MinReasonLength` (cấu hình hiện tại trong repo là 10 ký tự, `appsettings.json:35`, R5-01) trả về `400 Bad Request` với mã lỗi `VALIDATION_MIN_LENGTH`. Dài hơn `_disconnectionOptions.MaxReasonLength` (1000 ký tự per `appsettings.json:36`) trả `VALIDATION_MAX_LENGTH`.  
>   + Đối với `displayName` trong registration hoặc profile update (`AuthService.cs:661`, `ProfileService.cs:281`): chuỗi rỗng hoặc whitespace trả về `400 Bad Request` với mã lỗi `VALIDATION_REQUIRED` ("Display name is required."), KHÔNG phải `VALIDATION_MIN_LENGTH`.  
>   + Đối với `login` hoặc `password` trong login request (`AuthService.cs:389-392`): chuỗi rỗng hoặc whitespace trả về `401 Unauthorized` với mã lỗi `AUTH_INVALID_CREDENTIALS`, KHÔNG phải lỗi validation 400.  
>   + Đối với `email` trong resend verification request (`AuthService.cs:308-315`): chuỗi rỗng, whitespace hoặc sai format trả về `400 Bad Request` với mã lỗi `VALIDATION_INVALID_FORMAT`, KHÔNG trả `VALIDATION_REQUIRED` (bỏ `VALIDATION_REQUIRED` per R5-03).  
> - **Locked User:** Trả về `401 Unauthorized` (`AUTH_USER_LOCKED`) theo `AuthService.ValidateUserCanAuthenticate` (ApplicationResultStatus.Unauthorized).  
> - **Self-Invitation:** Trả về `409 Conflict` (`COUPLE_CANNOT_INVITE_SELF`) theo `CoupleInvitationService.SendAsync` (ApplicationResultStatus.Conflict).  
> - **Email & SMTP Failures (R4-05):** Phân biệt 2 mã lỗi 503 riêng biệt: `AUTH_EMAIL_SMTP_NOT_CONFIGURED` khi thiếu thiết lập cấu hình SMTP (`AuthService.cs:141, 309, 628-644`) và `AUTH_EMAIL_DELIVERY_UNAVAILABLE` khi SMTP dispatcher gặp ngoại lệ khi gửi (`AuthService.cs:171, 374`). Cả hai đều được `ApiControllerBase:49` ánh xạ thành HTTP `503 Service Unavailable`.  
> - **OTP Errors & Resend Guards (R4-03, R5-03):** Trả về `401 Unauthorized` (`AUTH_EMAIL_OTP_INVALID`, `AUTH_EMAIL_OTP_EXPIRED`, `AUTH_EMAIL_OTP_TOO_MANY_ATTEMPTS`). Khi resend email verification, thứ tự guard là: (1) Thiếu/null email ➔ MVC trả 400 `ValidationProblemDetails`; email rỗng, whitespace hoặc sai format ➔ service trả 400 `VALIDATION_INVALID_FORMAT` (bỏ `VALIDATION_REQUIRED` per R5-03); (2) SMTP chưa cấu hình ➔ 503 `AUTH_EMAIL_SMTP_NOT_CONFIGURED`; (3) Pending registration không tồn tại hoặc hết hạn ➔ 401 `AUTH_EMAIL_OTP_EXPIRED` (tuyệt đối không trả 404 `USER_NOT_FOUND`); (4) Cooldown 60s ➔ 409 `AUTH_EMAIL_OTP_RESEND_TOO_SOON`; (5) Ngoại lệ dispatcher ➔ 503 `AUTH_EMAIL_DELIVERY_UNAVAILABLE`.  
> - **Resend Cooldown:** Trả về `409 Conflict` (`AUTH_EMAIL_OTP_RESEND_TOO_SOON`).  
> - **Register & Invitation Creation Success:** Trả về `201 Created` (`StatusCodes.Status201Created`).

| HTTP status | Use for | Ghi chú Wire Implementation Hiện tại |
|---:|---|---|
| 400 | Invalid request body, validation errors. | Trả về bởi validation trong controller/service hiện hữu hoặc model binding problem details. |
| 401 | Missing/invalid/expired auth token, OTP errors, hoặc user bị khóa (`AUTH_USER_LOCKED`). | Áp dụng cho JWT auth, Email OTP verification, resend OTP khi pending missing/expired (`AUTH_EMAIL_OTP_EXPIRED`), và đăng nhập của tài khoản Locked. |
| 403 | Authenticated but not allowed (e.g. wrong role, partner edit disabled, diary note partner edit). | Trả về khi user nhìn thấy resource hợp lệ nhưng bị cấm quyền thực hiện thao tác (`AUTH_PERMISSION_REQUIRED`). |
| 404 | Resource not found HOẶC không có quyền nhìn thấy (Private note của đối phương, file không có quyền). | **Quy tắc BOLA:** Trả 404 thay vì 403 khi cần ẩn giấu sự tồn tại của dữ liệu private (D02, R2-05). |
| 409 | Business state conflicts: duplicate, invalid transition, concurrency conflict, cooldown active, currency locked, tự mời chính mình. | Trả về cho xung đột trạng thái (kể cả `COUPLE_CANNOT_INVITE_SELF`, resend cooldown, disconnect cooldown). |
| 422 | Planned: Domain constraints violation ở các API Phase 2 mới (như dải tọa độ, budget thiếu cặp). | Dùng cho các constraint nghiệp vụ mới của Phase 2 nếu có. |
| 429 | Rate limit exceeded. | Dành cho middleware rate limiting. |
| 500 | Unexpected server error. | Unhandled exceptions / storage provider failure. |
| 503 | Service Unavailable: Email/SMTP configuration missing (`AUTH_EMAIL_SMTP_NOT_CONFIGURED`) hoặc dispatcher delivery failure (`AUTH_EMAIL_DELIVERY_UNAVAILABLE`). | Trả về khi dịch vụ SMTP chưa cấu hình hoặc không thể gửi email xác thực. |

---

## 5. Common Error Codes

| Code | HTTP | Meaning |
|---|---:|---|
| `COMMON_UNEXPECTED_ERROR` | 500 | Unhandled server error. |
| `COMMON_INVALID_REQUEST` | 400 | Request shape is invalid. |
| `COMMON_NOT_FOUND` | 404 | Generic resource not found. |
| `COMMON_FORBIDDEN` | 403 | User has no functional permission. |
| `COMMON_CONFLICT` | 409 | Generic state conflict. |
| `COMMON_IDEMPOTENCY_KEY_REUSE_PAYLOAD_MISMATCH` | 409 | Idempotency key reused with different request payload (D07). |
| `COMMON_RATE_LIMITED` | 429 | Too many requests across 5 policies (`auth-login` `10/60s`, `auth-otp` `5/60s`, `aura-lookup` `15/60s`, `file-upload` `20/60s`, `couple-invitations` `10/3600s`) with `Retry-After` header & `details.retryAfterSeconds`. |
| `COMMON_SERVICE_UNAVAILABLE` | 503 | Service or dependency is temporarily unavailable. |
| `VALIDATION_REQUIRED` | 400 | Required field missing. |
| `VALIDATION_INVALID_FORMAT` | 400 | Invalid format. |
| `VALIDATION_MAX_LENGTH` | 400 | Text exceeds max length (bao gồm `PasswordMaxLength = 128` ở Register/Reset/Change Password). |
| `VALIDATION_MIN_LENGTH` | 400 | Text below min length (bao gồm `PasswordMinLength = 8`). |
| `VALIDATION_OUT_OF_RANGE` | 400 | Numeric/date value out of range. |

---

## 6. Auth Error Codes

| Code | HTTP | Meaning |
|---|---:|---|
| `AUTH_INVALID_CREDENTIALS` | 401 | Email/username or password is incorrect (cũng fast-fail `401` trước khi hash PBKDF2 nếu `password.Length > 128` trên `/api/auth/login`). |
| `AUTH_USER_LOCKED` | 401 | User account is locked (R2-08: wire implementation trả 401). |
| `AUTH_USER_DELETED` | 401 | User account is deleted. |
| `AUTH_EMAIL_NOT_CONFIRMED` | 403 | Email verification is required before signing in. |
| `AUTH_EMAIL_OTP_INVALID` | 401 | One-time verification code is invalid. |
| `AUTH_EMAIL_OTP_EXPIRED` | 401 | One-time verification code has expired (cũng áp dụng khi resend OTP mà pending registration không tồn tại/đã hết hạn, AuthService.cs:337). |
| `AUTH_EMAIL_OTP_TOO_MANY_ATTEMPTS` | 401 | Too many invalid OTP attempts; code invalidated. |
| `AUTH_EMAIL_OTP_RESEND_TOO_SOON` | 409 | Resend verification code is in 60s cooldown. |
| `AUTH_EMAIL_SMTP_NOT_CONFIGURED` | 503 | SMTP service is not properly configured (host/username/password/sender missing, AuthService.cs:628-644). |
| `AUTH_EMAIL_DELIVERY_UNAVAILABLE` | 503 | Email dispatcher failed to deliver verification/reset email (AuthService.cs:171, 374: wire code trả 503). |
| `AUTH_PASSWORD_RESET_CODE_INVALID` | 400 | Password reset OTP code is invalid or no matching pending reset exists (anti-enumeration; `AuthService.cs` returns `ValidationError` → HTTP `400`). |
| `AUTH_PASSWORD_RESET_CODE_EXPIRED` | 400 | Password reset OTP code has expired (`AuthService.cs` returns `ValidationError` → HTTP `400`). |
| `AUTH_PASSWORD_RESET_TOO_MANY_ATTEMPTS` | 400 | Too many invalid password reset OTP attempts; token invalidated (`AuthService.cs` returns `ValidationError` → HTTP `400`). |
| `AUTH_PASSWORD_RESET_RESEND_TOO_SOON` | 409 | Reserved constant in `ErrorCodes.cs:42` for password reset cooldown (actual `POST /api/auth/forgot-password` returns silent anti-enumeration `200 OK` during cooldown without dispatching another email). |
| `AUTH_CURRENT_PASSWORD_INVALID` | 400 | Current password is incorrect (or exceeds `PasswordMaxLength = 128`) on `POST /api/auth/change-password`. |
| `AUTH_NEW_PASSWORD_SAME_AS_CURRENT` | 400 | New password must differ from current password on `POST /api/auth/change-password`. |
| `AUTH_ACCESS_TOKEN_MISSING` | 401 | Access token is missing. |
| `AUTH_ACCESS_TOKEN_INVALID` | 401 | Access token is invalid. |
| `AUTH_ACCESS_TOKEN_EXPIRED` | 401 | Access token expired. |
| `AUTH_REFRESH_TOKEN_INVALID` | 401 | Refresh token is invalid. |
| `AUTH_REFRESH_TOKEN_EXPIRED` | 401 | Refresh token expired. |
| `AUTH_REFRESH_TOKEN_REUSED` | 409 | Revoked refresh token was reused; `SecurityStamp` rotated, all refresh tokens revoked, and SignalR `SessionRevoked` emitted. |
| `AUTH_REFRESH_TOKEN_REVOKED` | 401 | Refresh token was revoked. |
| `AUTH_ROLE_REQUIRED` | 403 | Required role missing. |
| `AUTH_PERMISSION_REQUIRED` | 403 | Required permission missing (bao gồm policy endpoint như `CanUseUserApp` trên `DashboardController` và purpose-level RBAC trên `POST /api/files`: `Avatar`→`CanManageOwnProfile`, `MemoryImage`→`CanManageOwnMemories`, `DatePlanCover`→`CanManageOwnDatePlans`, `CoupleHeroBackground`→`CanManageOwnCouple`, `SupportAttachment`→`CanCreateSupportTicket`/`CanManageSupportTickets`). |

---

## 7. User And Profile Error Codes

| Code | HTTP | Meaning |
|---|---:|---|
| `USER_EMAIL_ALREADY_EXISTS` | 409 | Email is already used. |
| `USER_USERNAME_ALREADY_EXISTS` | 409 | Username is already used. |
| `USER_NOT_FOUND` | 404 | User not found. |
| `USER_INVALID_STATUS` | 401 / 409 | User status invalid for authentication or action. |
| `PROFILE_NOT_FOUND` | 404 | Profile not found. |
| `PROFILE_AURA_ID_NOT_FOUND` | 404 | Aura ID does not match an active profile. |
| `PROFILE_AURA_ID_ALREADY_EXISTS` | 409 | Generated or requested Aura ID already exists. |
| `PROFILE_AURA_ID_REGENERATE_BLOCKED` | 409 | Aura ID cannot be regenerated due to pending invitation or active rule. |
| `PROFILE_AVATAR_INVALID_FILE` | 400 | Avatar file does not exist or is soft-deleted. |

---

## 8. Couple And Invitation Error Codes

| Code | HTTP | Meaning |
|---|---:|---|
| `COUPLE_NOT_FOUND` | 404 | Couple not found or not visible to caller. |
| `COUPLE_ALREADY_ACTIVE` | 409 | User already has an active couple. |
| `COUPLE_NOT_ACTIVE` | 409 | Couple is not active. |
| `COUPLE_DISCONNECTED_READONLY` | 409 | Cannot write to disconnected couple data (D02). |
| `COUPLE_MEMBER_NOT_FOUND` | 404 | Current user is not a member. |
| `COUPLE_HERO_SYNC_REQUEST_NOT_FOUND` | 404 | Hero background sync request was not found or is not visible to caller. |
| `COUPLE_HERO_SYNC_TARGET_ONLY` | 403 | Only the invited partner (`TargetUserId`) can respond to this hero background sync request. |
| `COUPLE_HERO_SYNC_NOT_PENDING` | 409 | Hero background sync request is no longer pending. |
| `COUPLE_DISCONNECTION_REQUEST_NOT_FOUND` | 404 | No visible current couple cancellation request exists. |
| `COUPLE_DISCONNECTION_REQUEST_ALREADY_PENDING` | 409 | An open cancellation request already exists for this couple. |
| `COUPLE_DISCONNECTION_REQUEST_RESPONDER_ONLY` | 403 | Only the other active member can respond to this request. |
| `COUPLE_DISCONNECTION_REQUEST_REQUESTER_ONLY` | 403 | Only the request creator can escalate or withdraw it. |
| `COUPLE_DISCONNECTION_REQUEST_NOT_PENDING` | 409 | This cancellation request can no longer be responded to. |
| `COUPLE_DISCONNECTION_REQUEST_NOT_ESCALATABLE` | 409 | Only a partner-rejected or overdue pending request can be escalated. |
| `COUPLE_DISCONNECTION_REQUEST_NOT_UNDER_ADMIN_REVIEW` | 409 | The request is not awaiting an Admin decision. |
| `COUPLE_DISCONNECTION_WITHDRAW_NOT_ALLOWED` | 409 | Only unresolved requests (PendingPartnerApproval, PartnerRejected, PendingAdminReview) can be withdrawn (D01). |
| `COUPLE_DISCONNECTION_COOLDOWN_ACTIVE` | 409 | Disconnection request is within 7-day cooldown period after Admin rejection (D01). |
| `COUPLE_CONCURRENCY_CONFLICT` | 409 | Couple or disconnection request state was modified concurrently (`RowVersion` / optimistic concurrency, added in v1.0.1). |
| `COUPLE_CANNOT_INVITE_SELF` | 409 | User cannot invite their own Aura ID (R2-08: wire implementation trả 409). |
| `INVITATION_NOT_FOUND` | 404 | Invitation not found or not visible. |
| `INVITATION_ALREADY_PENDING` | 409 | Pending invitation already exists. |
| `INVITATION_REVERSE_PENDING_EXISTS` | 409 | Reverse pending invitation exists. |
| `INVITATION_EXPIRED` | 409 | Invitation expired. |
| `INVITATION_NOT_PENDING` | 409 | Invitation cannot be accepted/rejected/cancelled. |
| `INVITATION_RECEIVER_ONLY` | 403 | Only receiver can accept/reject. |
| `INVITATION_SENDER_ONLY` | 403 | Only sender can cancel. |
| `INVITATION_ACCEPT_CONCURRENCY_CONFLICT` | 409 | Invitation was changed by another request. |

---

## 9. Memory Error Codes

| Code | HTTP | Meaning |
|---|---:|---|
| `MEMORY_NOT_FOUND` | 404 | Memory not found or not visible. |
| `MEMORY_INVALID_STATUS` | 409 | Memory cannot be changed in current status. |
| `MEMORY_FILE_LIMIT_EXCEEDED` | 400 / 422 | Exceeds max 10 images per memory (D03). |
| `MEMORY_LOCATION_INVALID` | 400 / 422 | Latitude/longitude invalid format or out of bounds. |
| `MEMORY_COORDINATE_INVALID` | 400 / 422 | Latitude and Longitude must both be provided or both be null (D03/F11). |
| `MEMORY_PUBLIC_SHARING_NOT_ALLOWED` | 422 | Public memory sharing is not permitted in Phase 2. |
| `MEMORY_COUPLE_READONLY` | 409 | Couple is disconnected, memory is read-only (D02). |
| `MEMORY_CONCURRENCY_CONFLICT` | 409 | Memory record was modified concurrently (`RowVersion` / optimistic concurrency, added in v1.0.1). |

---

## 10. Food Error Codes

| Code | HTTP | Meaning |
|---|---:|---|
| `FOOD_ITEM_NOT_FOUND` | 404 | Food item not found or not in active couple. |
| `FOOD_ITEM_DUPLICATE_NAME` | 409 | Food item name already exists for this couple (D04). |
| `FOOD_ROULETTE_EMPTY` | 409 | No active food item available to spin (D04). |
| `FOOD_COUPLE_READONLY` | 409 | Couple is disconnected, food data is read-only (D02). |
| `FOOD_CATEGORY_NOT_FOUND` | 404 / 422 | Food category not found (`404` on `ValidateActiveCategoryAsync` / `ManagerContentService`; `422 UnprocessableEntity` when updating an item with a missing retained category). |
| `FOOD_CATEGORY_INACTIVE` | 422 | Food category is inactive and cannot be assigned (`FoodService.cs` returns `UnprocessableEntity` → HTTP `422`). |
| `FOOD_ITEM_CONCURRENCY_CONFLICT` | 409 | Food item was modified concurrently (`RowVersion` / optimistic concurrency, added in v1.0.1). |

---

## 11. Date Plan Error Codes (R2-10)

| Code | HTTP | Meaning |
|---|---:|---|
| `DATE_PLAN_NOT_FOUND` | 404 | Date plan not found or not visible. |
| `DATE_PLAN_INVALID_STATUS_TRANSITION` | 409 | Status transition is not allowed by lifecycle state machine (D05). |
| `DATE_PLAN_ACTIVITY_NOT_FOUND` | 404 | Activity not found in target plan. |
| `DATE_PLAN_CHECKLIST_ITEM_NOT_FOUND` | 404 | Checklist item not found in target plan. |
| `DATE_PLAN_CHECKLIST_MUTATION_BLOCKED` | 409 | Checklist items can only be modified, completed, or uncompleted when plan is Draft or Planned (D05/F12, R2-10). |
| `DATE_PLAN_PARTNER_EDIT_DISABLED` | 403 | Partner cannot edit date plan, change status, or edit activities/checklists when AllowPartnerEditDatePlan is false (D05/F13, R2-03, R2-10). |
| `DATE_PLAN_DIARY_NOTE_NOT_FOUND` | 404 | Diary note not found OR is Private note of partner (R2-05: visibility check first, returns 404). |
| `DATE_PLAN_DIARY_NOTE_AUTHOR_ONLY` | 403 | Only author can update or delete a CoupleOnly diary note (D05/F13, R2-05, R2-10). |
| `DATE_PLAN_DIARY_NOTE_READONLY` | 409 | Diary note cannot be modified after couple disconnect or plan archive. |
| `DATE_PLAN_COUPLE_READONLY` | 409 | Couple is disconnected, date plan is read-only (D02). |
| `DATE_PLAN_BUDGET_BELOW_PIGGY_CURRENT_AMOUNT` | 409 | Cannot lower date plan budget below the linked Piggy Bank goal's current accumulated balance. |
| `DATE_PLAN_CONCURRENCY_CONFLICT` | 409 | Date plan was modified concurrently (`RowVersion` / optimistic concurrency, added in v1.0.1). |

---

## 12. Piggy Bank Error Codes (R2-07)

| Code | HTTP | Meaning |
|---|---:|---|
| `PIGGY_GOAL_NOT_FOUND` | 404 | Goal not found or not in active couple. |
| `PIGGY_GOAL_ARCHIVED` | 409 | Archived goal cannot receive transactions (D06). |
| `PIGGY_GOAL_COMPLETED_TRANSACTION_BLOCKED` | 409 | Completed goal cannot receive transaction when AllowCompletedGoalTransaction is false (D06, R2-07). |
| `PIGGY_GOAL_CURRENCY_LOCKED` | 409 | Currency code cannot be changed once transactions exist in ledger (D06/F14). |
| `PIGGY_AMOUNT_EXCEEDS_TARGET` | 409 | Contribution/adjustment would cause balance to exceed target amount when AllowOverTargetContribution is false (D06, R2-07). |
| `PIGGY_TRANSACTION_TYPE_INVALID` | 400 | Transaction type is not supported. |
| `PIGGY_AMOUNT_INVALID` | 400 | Amount must be positive decimal. |
| `PIGGY_CURRENT_AMOUNT_NEGATIVE` | 409 | Transaction would make current amount negative (D06). |
| `PIGGY_GOAL_CONCURRENCY_CONFLICT` | 409 | Goal RowVersion was changed by another concurrent request (D06). |
| `PIGGY_TRANSACTION_NOT_FOUND` | 404 | Transaction not found. |
| `PIGGY_COUPLE_READONLY` | 409 | Couple is disconnected, piggy bank data is read-only (D02). |
| `PIGGY_GOAL_LINKED_TO_ACTIVE_DATE_PLAN` | 409 | Goal is synchronized with an active (`Draft`/`Planned`) date plan; update or clear budget via the date plan instead. |
| `PIGGY_GOAL_HAS_TRANSACTIONS` | 409 | Linked Piggy Bank goal already has recorded transactions or non-zero balance, blocking budget removal or unlink. |
| `PIGGY_TARGET_BELOW_CURRENT_AMOUNT` | 409 | Cannot lower target amount below the goal's current accumulated balance. |

---

## 13. File Upload & Authorization Error Codes (R2-01, R2-02, R2-05)

| Code | HTTP | Meaning |
|---|---:|---|
| `FILE_EMPTY` | 400 | File is empty. |
| `FILE_TOO_LARGE` | 400 | File exceeds configured max size (Avatar: 3MB, Memory/Date: 10MB). |
| `FILE_EXTENSION_NOT_ALLOWED` | 400 | Extension is not allowed (.jpg, .jpeg, .png, .webp). |
| `FILE_MIME_NOT_ALLOWED` | 400 | MIME type is not allowed. |
| `FILE_OWNER_REQUIRED` | 400 | File must be owned by user. |
| `FILE_ATTACH_INVALID_PROVENANCE` | 400 / 422 | Attempting to attach file belonging to another user, another couple, or invalid provenance (R2-01). |
| `FILE_NOT_FOUND` | 404 | File not found OR caller does not have visibility (R2-05: unattached file of another user, private memory image of another user; returns 404 to avoid leaking ID). |
| `FILE_ACCESS_DENIED` | 403 | Caller does not have permission to access the file (purpose-level upload permission denials return `403 AUTH_PERMISSION_REQUIRED`). |
| `FILE_INVALID_FORMAT` | 400 | File format or magic-byte signature is invalid. |
| `FILE_SIZE_EXCEEDED` | 400 | File exceeds configured size constraint. |
| `FILE_STORAGE_FAILED` | 500 | Storage provider failed. |
| `FILE_CONCURRENCY_CONFLICT` | 409 | File metadata was modified concurrently (`RowVersion` / optimistic concurrency, added in v1.0.1). |

---

## 14. Notification Error Codes

| Code | HTTP | Meaning |
|---|---:|---|
| `NOTIFICATION_NOT_FOUND` | 404 | Notification not found. |
| `NOTIFICATION_NOT_OWNER` | 403 | Current user does not own notification. |

---

## 15. Phase 3 Error Codes — Reports, Support Tickets, Templates & Admin Governance (Implemented 06/12/2026)

| Code | HTTP | Meaning |
|---|---:|---|
| `REPORT_NOT_FOUND` | 404 | Report not found or not owned by caller (`/api/reports/my/{id}`). |
| `REPORT_TARGET_NOT_FOUND` | 404 | Reported target does not exist, is deleted, or is invisible to reporter (BOLA 404 on foreign couple / partner `Private` content; từ v1.0.1 cũng áp dụng cho `TargetType = User` nếu không phải đối tác hiện tại/cũ hoặc người có lịch sử lời mời kết đôi). |
| `REPORT_DUPLICATE_OPEN` | 409 | Reporter already has an open (`Pending`/`Reviewing`) report for the same target. |
| `REPORT_INVALID_STATUS_TRANSITION` | 409 | Report status transition is not allowed. |
| `REPORT_CONCURRENCY_CONFLICT` | 409 | Report `RowVersion` mismatch under concurrent staff update. |
| `REPORT_MODERATION_TARGET_UNSUPPORTED` | 422 | Hide/Restore content moderation only supports `Memory` and `Diary` targets. |
| `SUPPORT_TICKET_NOT_FOUND` | 404 | Support ticket not found or not owned by caller. |
| `SUPPORT_TICKET_CLOSED` | 409 | Closed ticket is locked permanently and cannot receive replies or reopen. |
| `SUPPORT_TICKET_INVALID_STATUS_TRANSITION` | 409 | Support ticket status transition is not allowed. |
| `SUPPORT_TICKET_CONCURRENCY_CONFLICT` | 409 | Support ticket `RowVersion` mismatch under concurrent update. |
| `TEMPLATE_CODE_DUPLICATE` | 409 | FoodCategory or MilestoneTemplate `Code` already exists. |
| `MILESTONE_TEMPLATE_NOT_FOUND` | 404 | Milestone template not found. |
| `MILESTONE_TEMPLATE_INVALID_INTERVAL` | 422 | Exactly one of `DayNumber` or `MonthNumber` must be provided. |
| `ADMIN_SELF_ACTION_BLOCKED` | 409 | Admin cannot lock, soft-delete, or strip `ADMIN` role from their own account. |
| `ADMIN_LAST_ADMIN_PROTECTED` | 409 | Cannot lock, soft-delete, or remove `ADMIN` role from the last active system administrator. |
| `ADMIN_SYSTEM_ROLE_PROTECTED` | 409 | System roles (`USER`, `MANAGER`, `ADMIN`) cannot be deleted and `ADMIN` cannot lose `CanManageUsers`/`CanManageRoles`. |
| `ADMIN_ROLE_NOT_FOUND` | 404 / 400 | Target role or requested role code does not exist. |
| `ADMIN_ROLE_CODE_DUPLICATE` | 409 | Custom role `Code` already exists. |
| `ADMIN_ROLE_IN_USE` | 409 | Custom role cannot be deleted while still assigned to users. |
| `ADMIN_PERMISSION_INVALID` | 400 | One or more requested permission codes are invalid. |
| `ADMIN_SETTING_NOT_FOUND` | 404 | App setting key not found. |
| `ADMIN_SETTING_INVALID_VALUE` | 400 | Setting value does not match expected type or allowed runtime range. |

---

## 16. Implementation Rules

- Do not throw raw strings from services.
- Return typed result/error objects from Application layer (`Result<T>`).
- Map domain/application errors to HTTP responses in API layer.
- Keep error code constants in Application or Contracts.
- Keep user-facing messages centralized for future localization.
- Log internal exception details server-side only; never return stack traces or raw SQL errors to clients.
