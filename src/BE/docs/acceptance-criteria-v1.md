# DatingWeb Acceptance Criteria V1

> **THỨ TỰ ƯU TIÊN TÀI LIỆU (DOCUMENTATION PRECEDENCE RULE - G00 BASELINE):**
> 1. `docs/implementation/approved-decisions-phase12.md` (Các quyết định kiến trúc và nghiệp vụ đã duyệt D01–D11).
> 2. `docs/implementation/delivery-contract-phase12.md` (Hợp đồng chuyển giao chi tiết Phase 1/2, wire contracts hiện hữu, planned changes, ma trận phân quyền và DTOs).
> 3. Mã nguồn implementation thực tế trong `src/BE` (Controllers, DTOs, Services, EntityConfigurations).
> 4. `docs/api-contract-v1.md`, `docs/backend-business-rules-v1.md`, `docs/acceptance-criteria-v1.md`: Tài liệu đặc tả nền tảng. Khi có bất kỳ điểm khác biệt nào với `delivery-contract-phase12.md`, tài liệu `delivery-contract-phase12.md` giữ vai trò căn cứ pháp lý cao nhất để nghiệm thu và kiểm thử.

> Delivery update 23/11/2026 (Remediation G00-R5): Đồng bộ 3 findings R5-01..R5-03 theo review của Codex: chuẩn hóa MinReasonLength = 10 và MaxReasonLength = 1000 theo options cấu hình repo (R5-01); phân biệt rõ mã lỗi theo từng trường nghiệp vụ, không khái quát chuỗi rỗng thành VALIDATION_MIN_LENGTH (R5-02); và chuẩn hóa guard resend OTP, bỏ VALIDATION_REQUIRED, xác định email thiếu/null trả MVC ValidationProblemDetails còn email rỗng/sai định dạng trả VALIDATION_INVALID_FORMAT (R5-03).

Created date: 2026-07-12  
Last updated: 2026-11-23  
Owner: Tom / Codex / Gemini G00  
Status: Sẵn sàng cho Codex Review (READY FOR REVIEW)

---

## 1. Purpose

This document turns requirements into testable acceptance criteria. Tom can use it as the first manual QA checklist and later convert it into automated tests.

Format:

```text
Given ...
When ...
Then ...
```

---

## 2. Definition Of Done For A Backend Feature

A backend feature is done when:

- API contract is implemented according to `delivery-contract-phase12.md`.
- Required business rules are enforced.
- Validation errors return standard error codes.
- Unauthorized access is rejected.
- Cross-user/cross-couple data access is blocked (returning 404 for invisible private data).
- List endpoints support pagination with `totalItems`.
- Build passes (0 warning, 0 error).
- At least main happy path and important failure paths are tested manually or automatically.

---

## 3. Auth Acceptance Criteria

### AC-AUTH-01 Register success

Given a guest provides a unique email, unique username, valid password (min 8 chars from `_authOptions.PasswordMinLength`), and display name  
When the guest registers via `POST /api/auth/register`  
Then the system creates a `PendingRegistration`, sends a verification code via email, and returns HTTP 201 Created with `ApiResponse<EmailVerificationDispatchResponse(Email, VerificationCodeExpiresAt)>`.  
*(Ghi chú As-Is R2-08, R2-09 & R4-05: Code `AuthService.ValidateRegisterRequest` kiểm tra `string.IsNullOrWhiteSpace` cho `userName` [DB nvarchar(100)] và `displayName` [DB nvarchar(120)]. Nếu dịch vụ SMTP chưa cấu hình, trả về HTTP 503 `AUTH_EMAIL_SMTP_NOT_CONFIGURED` [AuthService.cs:141, 628-644]. Nếu việc gửi email qua SMTP dispatcher thất bại, hệ thống trả về HTTP 503 `AUTH_EMAIL_DELIVERY_UNAVAILABLE` [AuthService.cs:171]).*

### AC-AUTH-02 Register duplicate email

Given an email already belongs to an active non-deleted user  
When a guest registers with that email  
Then the system returns HTTP 409 `USER_EMAIL_ALREADY_EXISTS`.

### AC-AUTH-02A Resend verification email guards (R4-03, R4-05, R5-03)

Given a guest requests resend verification email via `POST /api/auth/resend-email-verification`  
When evaluated by the system according to `AuthService.cs:304-380`:
- If `email` field is missing or `null` in payload: ASP.NET Core MVC `ModelStateInvalidFilter` intercepts before action, returning HTTP 400 `ValidationProblemDetails` (RFC 7807 problem details, no application envelope, no `errors[].code`).
- If `email` is empty string `""`, whitespace `"   "`, or invalid email format: `AuthService.ResendEmailVerificationAsync:308-315` returns HTTP 400 `VALIDATION_INVALID_FORMAT` (bỏ `VALIDATION_REQUIRED` per R5-03).
- If SMTP is not properly configured: returns HTTP 503 `AUTH_EMAIL_SMTP_NOT_CONFIGURED` (`AuthService.cs:309, 628-644`).
- If no pending registration exists or it has expired: returns HTTP 401 `AUTH_EMAIL_OTP_EXPIRED` (`AuthService.cs:337`). (Tuyệt đối KHÔNG trả 404 `USER_NOT_FOUND`).
- If resend request is within 60-second cooldown: returns HTTP 409 `AUTH_EMAIL_OTP_RESEND_TOO_SOON` (`AuthService.cs:353`).
- If SMTP email dispatcher throws an exception during delivery: returns HTTP 503 `AUTH_EMAIL_DELIVERY_UNAVAILABLE` (`AuthService.cs:374`).
- If all guards pass: dispatches new verification OTP code and returns HTTP 200 with `ApiResponse<EmailVerificationDispatchResponse>`.

### AC-AUTH-03 Login success

Given a user exists, has confirmed email, and is Active  
When the user logs in with valid login identifier (email or username) and password via `POST /api/auth/login` (`LoginRequest(Login, Password)`)  
Then the system returns HTTP 200 with access token, refresh token, token expiry, and user summary.

### AC-AUTH-03A JWT access token is real

Given a user logs in successfully  
When the system returns an access token  
Then the access token is a signed JWT containing required identity/role claims and can be validated by protected APIs.

### AC-AUTH-04 Login invalid credentials

Given a login identifier or password is wrong  
When the guest attempts login via `POST /api/auth/login` with `{"login": "...", "password": "..."}`  
Then the system returns HTTP 401 `AUTH_INVALID_CREDENTIALS` without revealing which field was wrong. (Lưu ý R4-01: wire field là `"login"`, không dùng `"emailOrUsername"`).

### AC-AUTH-05 Locked user cannot login

Given a user has status `Locked` in `app.Users`  
When the user attempts login via `POST /api/auth/login`  
Then the system returns HTTP 401 `AUTH_USER_LOCKED`.  
*(Ghi chú As-Is R2-08: Code `AuthService.ValidateUserCanAuthenticate` trả về `ApplicationResultStatus.Unauthorized` map sang HTTP 401, không trả 403).*

### AC-AUTH-06 Refresh token rotation

Given a user has an active refresh token  
When the user calls `POST /api/auth/refresh`  
Then the system returns a new access token and a new refresh token, revoking the previous refresh token.

### AC-AUTH-07 Refresh token reuse detection

Given a refresh token has already been revoked  
When an attacker attempts to use the revoked refresh token  
Then the system returns HTTP 409 `AUTH_REFRESH_TOKEN_REUSED` and immediately revokes all active refresh tokens of that user.

### AC-AUTH-08 Logout current session

Given a user is authenticated with an active session  
When the user calls `POST /api/auth/logout` with their refresh token  
Then the system revokes that refresh token and returns HTTP 200 with `{ loggedOut: true }`.

### AC-AUTH-09 Logout all sessions

Given a user has multiple active sessions across devices  
When the user calls `POST /api/auth/logout-all`  
Then the system revokes all refresh tokens belonging to the user, rotates `Users.SecurityStamp`, invalidates any active access-token session cache entry for the user, and returns HTTP 200 with `LogoutAllResponse(RevokedTokenCount)`. Any previously issued JWT access token (as well as tokens of locked or soft-deleted users) is immediately rejected with HTTP 401 `AUTH_ACCESS_TOKEN_INVALID`.

### AC-AUTH-10 Private APIs require authorization

Given an unauthenticated request without a valid Bearer token  
When accessing any protected endpoint  
Then the system returns HTTP 401 `AUTH_ACCESS_TOKEN_MISSING` or `AUTH_ACCESS_TOKEN_INVALID`.

### AC-AUTH-11 Role/policy authorization is enforced

Given an authenticated user lacks the required role or policy (e.g. `CanManageUsers`)  
When attempting to access an administrative endpoint (e.g. Admin couple disconnection decision)  
Then the system returns HTTP 403 `AUTH_PERMISSION_REQUIRED` or `COMMON_FORBIDDEN`.

---

## 4. Profile And Aura ID Acceptance Criteria

### AC-PROFILE-01 Profile created with Aura ID

Given a newly verified user  
When the user profile is created  
Then a non-predictable, unique Aura ID is assigned, and `GET /api/me` returns `CurrentProfileResponse` with `Id`, `Email`, `UserName`, `DisplayName`, `Bio`, `BirthDate`, `Gender` (wire type `byte?`), `AvatarFileId`, `AvatarUrl`, `AuraId`, `Status`, and `ActiveCoupleId`.

### AC-PROFILE-02 Aura ID lookup returns minimal data

Given an existing active profile whose backing account in `app.Users` is active (`!IsDeleted && Status == Active`)  
When another authenticated active user calls `GET /api/users/by-aura/{auraId}`  
Then the response returns HTTP 200 with `AuraLookupResponse(AuraId, DisplayName, AvatarUrl)` without leaking `UserId`, `Email`, or other private fields. If the target account is locked or soft-deleted, HTTP 404 `PROFILE_AURA_ID_NOT_FOUND` is returned; if the caller account is locked or soft-deleted, HTTP 401 `AUTH_USER_LOCKED` / `AUTH_USER_DELETED` is returned.

### AC-PROFILE-03 Aura ID not found

Given an Aura ID that does not exist  
When an authenticated user calls `GET /api/users/by-aura/{auraId}`  
Then the system returns HTTP 404 `PROFILE_AURA_ID_NOT_FOUND`.

### AC-PROFILE-04 Regenerate Aura ID success

Given an authenticated user with no active couple and no pending invitations  
When the user calls `POST /api/me/aura-id/regenerate`  
Then a new unique Aura ID is generated and returned, and the old Aura ID can no longer be used to send invitations.

### AC-PROFILE-05 Regenerate Aura ID blocked

Given an authenticated user who currently has an invitation in `Pending` status (as sender or receiver)  
When the user attempts `POST /api/me/aura-id/regenerate`  
Then the system returns HTTP 409 `PROFILE_AURA_ID_REGENERATE_BLOCKED`.

### AC-PROFILE-06 Profile update validation and couple state synchronization

Given an authenticated active user updates their profile via `PUT /api/me/profile`:  
When the request payload is validated:
- `Bio` is validated for `<= 500` characters on its trimmed value before persisting (`400 VALIDATION_MAX_LENGTH` if longer).
- `BirthDate`, when supplied, must not be in the future relative to current UTC date (`<= DateOnly.FromDateTime(UtcNow)`), else HTTP 400 `VALIDATION_OUT_OF_RANGE`.
- `Gender`, when supplied, must be `1`, `2`, or `3` (matches `Gender` enum), else HTTP 400 `VALIDATION_OUT_OF_RANGE`.
- When `DisplayName` or `AvatarFileId` changes while the user has an active couple, the system broadcasts `CoupleStateChanged` only to the active partner(s) (`UserId != CurrentUserId`) so the partner's dashboard/sidebar stays synchronized without invalidating the caller's own active UI state.

---

## 5. Couple Invitation Acceptance Criteria

### AC-INV-01 Send invitation success

Given an authenticated active (`!IsDeleted && Status == Active`) user with no active couple and `CanManageOwnCouple` permission  
When the user calls `POST /api/couple-invitations` with `SendCoupleInvitationRequest(ReceiverAuraId, Message)` where optional `Message` is trimmed and at most 200 characters  
Then within a serializable transaction after `AcquireUserPairLocksAsync` (re-verifying both users' active account status and `HasActiveCoupleAsync` inside the lock to prevent TOCTOU races), a new invitation row is inserted with status `Pending` and normalized `Message`, a notification containing serialized `message` is queued for the active receiver, and the system returns HTTP 201 Created with `ApiResponse<CoupleInvitationSummaryResponse>` (including `message`). If `Message` exceeds 200 characters, HTTP 400 `VALIDATION_MAX_LENGTH` is returned; if receiver is locked/deleted, HTTP 404 `PROFILE_AURA_ID_NOT_FOUND` is returned.

### AC-INV-02 Cannot invite self

Given an authenticated user  
When the user sends an invitation specifying their own Aura ID  
Then the system returns HTTP 409 `COUPLE_CANNOT_INVITE_SELF`.  
*(Ghi chú As-Is R2-08: Code `CoupleInvitationService.SendAsync` trả về `ApplicationResultStatus.Conflict` map sang HTTP 409, không trả 422).*

### AC-INV-03 Cannot send duplicate pending invitation

Given a pending invitation already exists from sender to receiver  
When the sender attempts to send another invitation to the same receiver  
Then the system returns HTTP 409 `INVITATION_ALREADY_PENDING`.

### AC-INV-04 Reverse invitation handling

Given User B has already sent a pending invitation to User A  
When User A attempts to send an invitation to User B  
Then the system returns HTTP 409 `INVITATION_REVERSE_PENDING_EXISTS`.

### AC-INV-05 Accept invitation success

Given User B receives a pending invitation from User A, neither user has an active couple, and User B passes optional `AcceptCoupleInvitationRequest(RelationshipStartDate)`  
When User B calls `POST /api/couple-invitations/{id}/accept`  
Then in a single serializable database transaction: invitation becomes `Accepted`, competing `Pending` invitations involving either member are automatically cancelled (notifying waiting third-party `SenderUserId` via notification + SignalR without notifying the accepting receiver `actorUserId`), a new `Couple` row is created, two `CoupleMember` rows are created with status `Active`, `CoupleSetting` is initialized, and HTTP 200 is returned.

### AC-INV-06 Accept expired invitation

Given an invitation whose `ExpiresAt` is in the past  
When the receiver attempts to accept it  
Then the system returns HTTP 409 `INVITATION_EXPIRED`.

### AC-INV-07 Accept when either user already active couple

Given an invitation is pending, but sender or receiver has since joined another active couple  
When the receiver attempts to accept the invitation  
Then the system returns HTTP 409 `COUPLE_ALREADY_ACTIVE`.

### AC-INV-08 Concurrent accept

Given two concurrent accept requests arrive for the same invitation or involving the same user  
When both transactions execute  
Then database concurrency controls ensure exactly one accept commits successfully, and the other returns HTTP 409 `INVITATION_ACCEPT_CONCURRENCY_CONFLICT` or `COUPLE_ALREADY_ACTIVE`.

### AC-INV-09 Reject invitation

Given User B is the receiver of a pending invitation  
When User B calls `POST /api/couple-invitations/{id}/reject`  
Then invitation status becomes `Rejected`.

### AC-INV-10 Cancel invitation

Given User A is the sender of a pending invitation  
When User A calls `POST /api/couple-invitations/{id}/cancel`  
Then invitation status becomes `Cancelled`.

---

## 6. Couple Disconnect Acceptance Criteria

### AC-COUPLE-01 Submit cancellation request

Given USER is an active member of an active couple and no unresolved request exists  
When USER calls `POST /api/couples/current/disconnection-requests` with a reason (10–1000 chars after trim theo `MinReasonLength = 10` và `MaxReasonLength = 1000`, `appsettings.json:35-36`, `CoupleService.cs:79, 214-225`)  
Then the system returns HTTP 201 Created with `ApiResponse<CoupleDisconnectionRequestResponse>` (khớp `CouplesController.cs:59` và `CoupleService.cs:104`), inserts a request with status `PendingPartnerApproval`, snapshots `PartnerDeadlineAt` (+72h) và `ExpiresAt` (+7d), sets `IsOpen = true`, và keeps the couple `Active`.

### AC-COUPLE-02 Partner approves cancellation

Given a partner receives a `PendingPartnerApproval` request  
When the partner calls `POST /api/couples/current/disconnection-requests/{id}/respond` with `approve: true` and a reason  
Then atomically in one transaction: request status becomes `PartnerApproved`, `IsOpen = false`, couple becomes `Disconnected`, and both active memberships become `Left` with `LeftAt = now`.  
*(Ghi chú Two-Tier Validation As-Is R4-02 & R5-01:
1. Nếu payload JSON thiếu field `reason` hoặc truyền `null`: ASP.NET Core MVC `ModelStateInvalidFilter` chặn trước khi vào controller action (`Program.cs:31`), trả về HTTP 400 kiểu RFC 7807 `ValidationProblemDetails` (chứa `errors.Reason: ["The Reason field is required."]`, không có envelope `ApiResponse<T>` và không có `errors[].code`).
2. Nếu payload truyền chuỗi rỗng `""`, toàn khoảng trắng `"   "`, hoặc chuỗi có độ dài sau trim ngắn hơn `MinReasonLength` (cấu hình hiện tại trong repo là 10 ký tự, `appsettings.json:35`): Dữ liệu bind qua MVC, đi vào `CoupleService.ValidateReason` (`CoupleService.cs:214-225`), trả về `ValidationError`, và `ApiControllerBase:44` bọc trong envelope ứng dụng `ApiResponse<T>` với mã lỗi `VALIDATION_MIN_LENGTH` [HTTP 400]. Nếu độ dài sau trim vượt quá `MaxReasonLength` [1000 ký tự per `appsettings.json:36`], trả về mã lỗi `VALIDATION_MAX_LENGTH` [HTTP 400]. Cả hai nhánh approve=true và approve=false đều bắt buộc reason theo quy tắc này).*

### AC-COUPLE-03 Partner rejects cancellation

Given a partner receives a `PendingPartnerApproval` request  
When the partner calls `POST /api/couples/current/disconnection-requests/{id}/respond` with `approve: false` and a reason  
Then the request status becomes `PartnerRejected`, `IsOpen` remains `true`, and the couple remains `Active`.  
*(Ghi chú Two-Tier Validation As-Is R4-02 & R5-01: Tuân theo cùng cơ chế 2 tầng như AC-COUPLE-02: thiếu/null reason trả RFC 7807 `ValidationProblemDetails` [HTTP 400]; chuỗi rỗng/khoảng trắng hoặc ngắn hơn 10 ký tự qua MVC được `CoupleService.ValidateReason` trả `ApiResponse<T>` với mã lỗi `VALIDATION_MIN_LENGTH` [HTTP 400]).*

### AC-COUPLE-04 Escalate a rejected request to Admin

Given USER created a request that is either `PartnerRejected` OR (`PendingPartnerApproval` with `now >= PartnerDeadlineAt` [72h])  
When USER calls `POST /api/couples/current/disconnection-requests/{id}/escalate`  
Then the request status becomes `PendingAdminReview`, `ExpiresAt` is cleared to `null` (Admin reviews do not expire), and `IsOpen` remains `true`.

### AC-COUPLE-05 Admin approves a justified request

Given an ADMIN with `CanManageUsers` policy accesses `POST /api/admin/couple-disconnection-requests/{id}/decision` with `approve: true` and a reason  
When the request is in `PendingAdminReview`  
Then atomically in one transaction: request status becomes `AdminApproved`, `IsOpen = false`, couple becomes `Disconnected`, and both memberships become `Left`.

### AC-COUPLE-06 Data becomes read-only

Given couple is Disconnected  
When former member tries to create/update shared memory/date/food/piggy data  
Then the system rejects the operation with HTTP 409 `COUPLE_DISCONNECTED_READONLY`.

### AC-COUPLE-07 Create new couple after disconnect

Given USER has only disconnected couple history  
When USER sends or accepts a new valid invitation  
Then USER can create a new active couple.

### AC-COUPLE-08 Reconnect same two users creates new row

Given A and B disconnected an old couple  
When A and B connect again  
Then the system creates a new `Couples` row with a new `CoupleId` and does not reactivate or merge data with the old couple.

### AC-COUPLE-09 Requester withdraws cancellation request

Given USER created a disconnection request that is currently in `PendingPartnerApproval`, `PartnerRejected`, or `PendingAdminReview`  
When USER calls `POST /api/couples/current/disconnection-requests/{requestId}/withdraw`  
Then the system updates the request status to `Withdrawn`, sets `IsOpen = false`, keeps the couple `Active`, and records an audit log. If a competing approval commits first, this request fails with HTTP 409 `COMMON_CONFLICT`.

### AC-COUPLE-10 Automatic expiry of disconnection requests

Given an unresolved disconnection request in `PendingPartnerApproval` or `PartnerRejected` exceeds 7 days (168 hours) from CreatedAt  
When the background expiry worker runs or any command evaluates the request  
Then the system updates the request status to `Expired`, sets `IsOpen = false`, keeps the couple `Active`, and dispatches expiration notifications to both members. Requests in `PendingAdminReview` never expire automatically.

### AC-COUPLE-11 Cooldown enforcement after Admin rejection

Given a disconnection request was rejected by Admin (`AdminRejected`) within the last 7 days for the current couple  
When the original requester attempts to submit a new disconnection request for that same couple  
Then the system rejects the request with HTTP 409 and error code `COUPLE_DISCONNECTION_COOLDOWN_ACTIVE`, returning `errors[].details.nextAllowedAt`. The partner is not subject to this cooldown and can submit their own request.

### AC-COUPLE-12 Historical couple data access and read-only enforcement

Given a former member of a disconnected couple requests historical couple summaries, details, or disconnection request history  
When the user queries `GET /api/couples/history`, `GET /api/couples/{coupleId}`, or `GET /api/couples/{coupleId}/disconnection-requests` with valid historical membership  
Then the system returns the requested historical data scoped to that membership, calculating `daysTogether` against `DisconnectedAt` whenever present (including `Archived` couples) and returning `canWithdraw = false` / `canEscalate = false` once a disconnection request's `ExpiresAt` has passed (`now >= ExpiresAt`). Any attempt by the former member to write shared couple data (memories, date plans, food items, piggy bank, file attachment) is rejected with HTTP 409 `COUPLE_DISCONNECTED_READONLY`.

### AC-COUPLE-13 Home hero background & two-phase partner consent sync (G09)

Given an active couple (state exposed via `GET /api/dashboard` fields `heroBackgroundUrl` and `pendingHeroSync`):
- **Update / Propose (`POST /api/couples/current/hero-background`):** Updates the caller's `CoupleMembers.HeroBackgroundFileId` (`FilePurpose.CoupleHeroBackground`), supersedes prior `Pending` sync requests, creates a `Pending` `CoupleHeroSyncRequest` for the partner, and dispatches notification + SignalR `HeroBackgroundChanged`.
- **Respond (`POST /api/couples/current/hero-background/sync-requests/{requestId}/respond`):** Only `TargetUserId` can respond (`403 COUPLE_HERO_SYNC_TARGET_ONLY`) while `Pending` (`409 COUPLE_HERO_SYNC_NOT_PENDING`). Approval copies `FileId` to the partner's `HeroBackgroundFileId`; rejection leaves the partner's background unchanged.
- **Clear (`DELETE /api/couples/current/hero-background`):** Resets only the caller's `HeroBackgroundFileId` to `null` and supersedes open sync proposals created by the caller without overwriting the partner's background.

---

## 7. Dashboard Acceptance Criteria

### AC-DASH-01 Connected dashboard

Given USER has an active couple  
When USER requests `GET /api/dashboard`  
Then response returns HTTP 200 with `hasActiveCouple: true`, couple summary, partner summary, days together (same UTC formula as current couple), and feature summary counts.

### AC-DASH-02 Not connected dashboard

Given USER has no active couple  
When USER requests `GET /api/dashboard`  
Then response returns HTTP 200 with `hasActiveCouple: false`, `couple: null`, `daysTogether: 0`, all summary counts equal to 0, and `upcomingMilestones: []`.

### AC-DASH-03 Incomplete milestones within 90-day window

Given an active couple has couple milestones  
When the user requests `GET /api/dashboard`  
Then `upcomingMilestones` returns up to 5 incomplete milestones having `TargetDate` between the current UTC date and `UTC date + 90 days`, sorted by `TargetDate ASC` then `Id ASC`. If no milestones qualify, an empty array `[]` is returned.

### AC-DASH-04 Dashboard feature summaries visibility isolation

Given an active couple with shared and private content  
When the user requests `GET /api/dashboard`  
Then `summaries.memoriesCount` includes only memories visible to the user (excluding partner's Private memories), `datePlansCount` excludes Archived date plans, `foodItemsCount` includes only non-deleted active food items, and `activePiggyGoalsCount` includes only Active non-deleted goals. Soft-deleted items and records from past couples are completely excluded.

---

## 8. Memory Acceptance Criteria

### AC-MEM-01 Create memory success

Given USER has active couple  
When USER creates memory with valid title (max 200), memoryDate, and type via `POST /api/memories`  
Then memory is created under current couple with optional locationName (max 250), optional description (max 2000), and optional valid coordinates.

### AC-MEM-02 List memories paginated

Given couple has more memories than page size  
When USER requests memory list via `GET /api/memories`  
Then response includes `PagedResult` with `totalItems` and only memories visible to requester (CoupleOnly or own Private).

### AC-MEM-03 Memory access scoped to couple

Given memory belongs to another couple  
When USER requests that memory by id  
Then system returns HTTP 404 `MEMORY_NOT_FOUND`.

### AC-MEM-04 Memory image limit

Given file count exceeds configured memory image limit (max 10)  
When USER creates/updates memory  
Then system returns HTTP 422 `MEMORY_FILE_LIMIT_EXCEEDED`.

### AC-MEM-05 Soft delete

Given memory exists  
When USER deletes memory via `DELETE /api/memories/{id}`  
Then memory is marked deleted (`IsDeleted = true`, `DeletedAt = now`) and hidden from default lists.

### AC-MEM-06 Memory coordinate pair and location optionality

Given a memory create or update request via `POST /api/memories` or `PUT /api/memories/{id}`  
When `locationName` is provided or omitted (it is strictly optional; database column is altered to nullable by Script 03)  
Then:
- If both `latitude` and `longitude` are null: The system accepts the coordinates as null.
- If both `latitude` and `longitude` are non-null and within range (`-90.000000 <= latitude <= 90.000000` and `-180.000000 <= longitude <= 180.000000`): The system persists the coordinates.
- If only one of `latitude` or `longitude` is provided, or coordinates exceed valid bounds: The system rejects the request with HTTP 400/422 and error code `MEMORY_COORDINATE_INVALID`.

### AC-MEM-07 Public memory sharing rejected in Phase 2

Given an active member creates or updates a memory  
When the request specifies `visibility: "Public"`  
Then the system rejects the request with HTTP 422 and error code `MEMORY_PUBLIC_SHARING_NOT_ALLOWED`.

---

## 9. Food Roulette Acceptance Criteria

### AC-FOOD-01 Add food item

Given USER has active couple  
When USER adds a food item with name (max 150 chars, matching EF/SQL schema) via `POST /api/food-items`  
Then food item is saved with trimmed name.

### AC-FOOD-02 Duplicate food name

Given same couple already has an active, non-deleted food item with same case-insensitive trimmed name  
When USER adds duplicate  
Then system returns HTTP 409 `FOOD_ITEM_DUPLICATE_NAME`.

### AC-FOOD-03 Spin success

Given couple has at least one active non-deleted food item  
When USER spins roulette via `POST /api/food-roulette/spins` with `Idempotency-Key` header  
Then system selects a winner with uniform probability, persists the spin with winner snapshot, and returns the selected item.

### AC-FOOD-04 Spin empty

Given couple has no active non-deleted food item matching filter  
When USER spins roulette  
Then system returns HTTP 409 `FOOD_ROULETTE_EMPTY` without creating a spin record.

### AC-FOOD-05 Winner food name snapshot persistence

Given an active couple spins the food roulette and a food item is selected  
When the spin record is persisted  
Then `app.FoodRouletteSpins` saves both `SelectedFoodItemId` and `SelectedFoodItemNameSnapshot` (`nvarchar(150)`). Subsequent renaming or soft-deletion of the food item does not alter or corrupt historical spin records.

### AC-FOOD-06 Idempotent food spin execution and replay

Given a user submits `POST /api/food-roulette/spins` with an `Idempotency-Key` header  
When the request succeeds and the user replays the request with the same key and identical canonical payload  
Then the system returns the cached committed spin result without selecting a new winner or inserting a duplicate spin record. If the key is reused with a different payload, the system rejects it with HTTP 409 `COMMON_CONFLICT`.

---

## 10. Date Plan Acceptance Criteria

### AC-DATE-01 Create date plan

Given USER has active couple  
When USER creates a date plan with title (max 200), optional `locations` (`max 10`), plannedAt UTC, optional budget/currency, and status Draft or Planned  
Then date plan is saved under current couple (and auto-links a `PiggyBankGoal` when budget is specified).

### AC-DATE-02 Add activity

Given date plan exists in Draft or Planned status  
When USER adds activity with title (max 180), startTime, and optional endTime (local time HH:mm:ss)  
Then activity is stored under date plan.

### AC-DATE-03 Complete checklist item

Given date plan exists in Draft or Planned status  
When USER marks checklist item complete  
Then item is completed and date plan `ProgressPercent` is recalculated.

### AC-DATE-04 Date plan lifecycle and invalid status transition

Given a date plan exists:  
When a status transition is requested via `POST /api/date-plans/{id}/status`:
- Valid transitions are permitted:
  - `Draft (1)` ➔ `Planned (2)`, `Cancelled (4)`, `Archived (5)`.
  - `Planned (2)` ➔ `Done (3)`, `Cancelled (4)`, `Archived (5)`.
  - `Done (3)` ➔ `Archived (5)`.
  - `Cancelled (4)` ➔ `Archived (5)` *(Cancelled plans can transition to Archived)*.
- Any other transition (e.g. `Done` ➔ `Planned`, `Cancelled` ➔ `Done`, or any transition out of `Archived`) is rejected with HTTP 409 `DATE_PLAN_INVALID_STATUS_TRANSITION`.

### AC-DATE-05 Diary note creation

Given a date plan is in `Done` status  
When an active member submits a diary note via `POST /api/date-plans/{id}/diary-notes`  
Then note is saved with author = current user and specified visibility (`CoupleOnly` or `Private`). Attempts to create diary notes on plans not yet `Done` return HTTP 409.

### AC-DATE-06 Activity local time validation

Given an activity is added or updated under a date plan  
When `startTime` and optional `endTime` are provided in format `HH:mm:ss`  
Then the system validates format, ensures times are within 00:00:00 to 23:59:59 (Asia/Ho_Chi_Minh), and if `endTime` is present, `startTime <= endTime`.

### AC-DATE-07 Date plan budget validation

Given a date plan is created or updated with budget information  
When `budgetAmount` and `currencyCode` are provided:
- If both are null: System accepts the plan without budget.
- If both are provided, `budgetAmount > 0`, and `currencyCode` is exactly 3 uppercase letters: System saves budget.
- If only one is provided or values are invalid: System rejects with HTTP 400/422.

### AC-DATE-08 Diary note visibility, author-only modification, and read-only enforcement (R3-01)

Given a date plan in `Done` status has diary notes:  
When accessing or modifying diary notes:
- **Private note:** Only the author can read, update, or delete it. When partner attempts `GET`, `PUT`, or `DELETE`, the system returns HTTP 404 `DATE_PLAN_DIARY_NOTE_NOT_FOUND` (visibility checked first; does not leak note existence).
- **CoupleOnly note:** Both members can read via `GET` (HTTP 200). But only the author can update (`PUT`) or delete (`DELETE`); partner modification attempts return HTTP 403 `DATE_PLAN_DIARY_NOTE_AUTHOR_ONLY`.
- **Read-only state (đối với note được nhìn thấy):** Khi plan `Archived` hoặc couple `Disconnected`, tác giả thực hiện cập nhật (`PUT`) hoặc xóa (`DELETE`) nhận về HTTP 409 `DATE_PLAN_DIARY_NOTE_READONLY`. Visibility luôn được kiểm tra trước tiên: bất kể trạng thái plan hay couple, mọi nỗ lực của partner đối với note `Private` của người kia LUÔN nhận HTTP 404 `DATE_PLAN_DIARY_NOTE_NOT_FOUND`.

### AC-DATE-09 AllowPartnerEditDatePlan setting and checklist mutation freeze

Given an active couple has a date plan:  
When a partner attempts to mutate the plan:
- **Partner edit disabled:** When `CoupleSetting.AllowPartnerEditDatePlan` is `false`, only the plan creator can update the plan (`PUT`), transition its status (`POST /status`), or modify activities and checklist items. Partner attempts return HTTP 403 `DATE_PLAN_PARTNER_EDIT_DISABLED`.
- **Checklist mutation freeze:** Checklist items can only be created, updated, deleted, or completed/uncompleted when the plan is in `Draft` or `Planned` status. Once the plan transitions to `Done`, `Cancelled`, or `Archived`, all checklist mutations return HTTP 409 `DATE_PLAN_CHECKLIST_MUTATION_BLOCKED`.

### AC-DATE-10 Date plan locations, Piggy Bank synchronization, and CancelledAt preservation (G09 & G10)

Given an active couple creates, updates, or transitions a DatePlan:
- **Multiple locations (G09):** Optional `locations` collection (`max 10`, ordered) is stored in `app.DatePlanLocations` with `LocationName` synced for backward compatibility.
- **Piggy Bank sync (G10):** Setting budget on `Draft`/`Planned` DatePlan creates or updates a linked `PiggyBankGoal`. Lowering `BudgetAmount` below the linked goal's `CurrentAmount` is rejected with HTTP 409 `DATE_PLAN_BUDGET_BELOW_PIGGY_CURRENT_AMOUNT`. Increasing `BudgetAmount` above `CurrentAmount` reopens a `Completed` linked goal to `Active`. Clearing budget when linked goal has transactions or non-zero balance returns HTTP 409 `PIGGY_GOAL_HAS_TRANSACTIONS`.
- **Cancellation timestamp:** Transitioning a plan to `Cancelled` records `DatePlans.CancelledAt`, which is preserved if the plan later transitions `Cancelled -> Archived`.

---

## 11. Piggy Bank Acceptance Criteria

### AC-PIGGY-01 Create goal

Given USER has active couple  
When USER creates goal with name (max 200 chars, matching `PiggyBankGoal.MaxNameLength` and EF/SQL schema), positive target amount, and currencyCode (3 uppercase chars)  
Then goal is saved as Active with `CurrentAmount = 0`.

### AC-PIGGY-02 Add contribution

Given Active goal exists  
When USER adds positive contribution with `expectedRowVersion` and `Idempotency-Key`  
Then transaction is inserted and current amount increases in same database transaction.

### AC-PIGGY-02A Add withdrawal

Given Active goal exists with sufficient balance  
When USER adds positive withdrawal amount with `expectedRowVersion` and `Idempotency-Key`  
Then transaction is inserted and current amount decreases in same database transaction.

### AC-PIGGY-02B Add adjustment

Given Active goal exists  
When USER adds adjustment with direction Increase or Decrease, positive amount, and mandatory note  
Then transaction is inserted with direction and current amount updates accordingly.

### AC-PIGGY-03 Reject invalid amount

Given amount is <= 0 or invalid decimal  
When USER attempts contribution, withdrawal, or adjustment  
Then system returns HTTP 400/422 `PIGGY_AMOUNT_INVALID`.

### AC-PIGGY-04 Prevent negative current amount

Given withdrawal or decrease amount exceeds goal `CurrentAmount`  
When transaction is submitted  
Then system rejects transaction with HTTP 409 `PIGGY_CURRENT_AMOUNT_NEGATIVE`.

### AC-PIGGY-05 Concurrency conflict

Given client passes outdated `expectedRowVersion`  
When goal update, archive, or transaction is processed  
Then system returns HTTP 409 `PIGGY_GOAL_CONCURRENCY_CONFLICT` and rollback occurs.

### AC-PIGGY-06 Archived goal blocked

Given goal has status `Archived`  
When transaction is submitted  
Then system returns HTTP 409 `PIGGY_GOAL_ARCHIVED`.

### AC-PIGGY-07 Adjustment direction and mandatory reason validation

Given an Active piggy bank goal  
When a user submits a transaction with `type: "Adjustment"`  
Then `adjustmentDirection` must be `"Increase"` or `"Decrease"`, `note` must be non-empty after trim, and `amount` must be positive. G06 adjusts the goal balance according to the direction in the same database transaction.

### AC-PIGGY-08 Idempotent piggy ledger transaction creation and replay

Given a user creates a transaction on an Active goal with an `Idempotency-Key` header and valid `expectedRowVersion`  
When the transaction succeeds and the same request is replayed with the same key and canonical payload  
Then the system returns the cached committed transaction response without double-crediting/debiting the balance. If a concurrent update alters the goal's RowVersion, the stale request returns HTTP 409 `PIGGY_GOAL_CONCURRENCY_CONFLICT`.

### AC-PIGGY-09 Piggy goal currency modification lock

Given a piggy bank goal exists  
When the goal has zero ledger transactions, updating `currencyCode` via `PUT /api/piggy-bank/goals/{id}` is permitted. When the goal has one or more transactions, attempting to alter `currencyCode` is rejected with HTTP 409 `PIGGY_GOAL_CURRENCY_LOCKED`.

### AC-PIGGY-10 Over-target contribution option enforcement and target completion (R3-02, R3-03)

Given an Active piggy bank goal with `TargetAmount = 1000` and `CurrentAmount = 800`:  
When a user submits a Contribution or Adjustment Increase of `200` (reaching exactly `CurrentAmount = 1000 == TargetAmount`):
- Under default configuration (`AllowOverTargetContribution = false`): The system accepts the transaction, writes the ledger record, updates `CurrentAmount = 1000`, and transitions goal status from `Active` to `Completed` in the same database transaction (R3-02).
When a user submits a Contribution or Adjustment Increase of `300` (which would make `CurrentAmount = 1100 > TargetAmount`):
- If `PiggyBank:AllowOverTargetContribution` is `false` (default): The system rejects the request with HTTP 409 `PIGGY_AMOUNT_EXCEEDS_TARGET` (R3-03); no ledger record is created, and balance and status remain unchanged.
- If `PiggyBank:AllowOverTargetContribution` is `true`: The system accepts the transaction, sets `CurrentAmount = 1100`, and automatically transitions goal status from `Active` to `Completed` (R3-02, R3-03).

### AC-PIGGY-11 Completed goal transaction option and status preservation

Given a piggy bank goal in `Completed` status:  
When a user attempts to submit a transaction:
- If `PiggyBank:AllowCompletedGoalTransaction` is `false` (default): Any transaction (Contribution, Withdrawal, Adjustment) is rejected with HTTP 409 `PIGGY_GOAL_COMPLETED_TRANSACTION_BLOCKED` (except eligible linked DatePlan refunds per `AC-PIGGY-13`).
- If `PiggyBank:AllowCompletedGoalTransaction` is `true`: Transactions are permitted on the Completed goal.
  - If a Withdrawal or Adjustment Decrease reduces `CurrentAmount` below `TargetAmount`, the balance decreases (never below 0), and the goal **REMAINS in `Completed` status** without automatically reverting to `Active`.
  - Contribution on Completed goal is permitted up to target (or beyond target if `AllowOverTargetContribution = true`).
  - Reopen API does not exist; completed status is preserved.

### AC-PIGGY-12 Target floor guard & active DatePlan lock (G10)

Given a Piggy Bank goal with accumulated balance `CurrentAmount`:  
- When a user calls `PUT /api/piggy-bank/goals/{id}` with `TargetAmount < CurrentAmount` (except preserving an existing over-target value when `AllowOverTargetContribution` already allowed it), the system rejects the update with HTTP 409 `PIGGY_TARGET_BELOW_CURRENT_AMOUNT`.
- When a Piggy Bank goal is linked to an active DatePlan (`Draft` or `Planned`), direct `PUT` or `POST /archive` on the goal is rejected with HTTP 409 `PIGGY_GOAL_LINKED_TO_ACTIVE_DATE_PLAN`.

### AC-PIGGY-13 Refund withdrawal for Cancelled or Cancelled-then-Archived DatePlan & CORS idempotency header

Given a Piggy Bank goal in `Completed` status linked to a DatePlan (`AllowCompletedGoalTransaction = false`):  
- When the linked DatePlan has status `Cancelled` OR has transitioned `Cancelled -> Archived` (`DatePlans.CancelledAt != null`), `Withdrawal` and `Adjustment Decrease` transactions remain permitted so couples can refund locked savings. Plans archived from `Done` (`CancelledAt == null`) remain blocked (`409 PIGGY_GOAL_COMPLETED_TRANSACTION_BLOCKED`).
- When clients replay idempotent requests to `/api/piggy-bank/goals/{id}/transactions` or `/api/food-roulette/spin` across origins, `FrontendCorsPolicy` exposes response header `X-Cache-Lookup` (`HIT-IDEMPOTENT`).

---

## 12. Notification Acceptance Criteria

### AC-NOTI-01 Notification created for invitation

Given an invitation or couple event occurs  
When recipient has enabled the corresponding notification setting  
Then a database notification row is created in the same transaction.

### AC-NOTI-02 List notifications

Given USER has notifications  
When USER requests `GET /api/notifications`  
Then response is paginated with `PagedResult(totalItems)` and scoped to current user.

### AC-NOTI-03 Mark read

Given unread notification belongs to USER  
When USER calls `POST /api/notifications/{id}/read`  
Then `ReadAt` is set to current UTC time. Repeated calls preserve the original `ReadAt`.

### AC-NOTI-04 Unique event-recipient notification deduplication

Given a business domain event generates notifications  
When multiple notification dispatch attempts occur for the same `(EventId, UserId)` pair  
Then the database filtered unique index `UX_Notifications_Event_Recipient` ensures exactly one notification row is saved per recipient.

### AC-NOTI-05 Notification settings toggle enforcement

Given a user disables `EnableCoupleInvitations` or `EnableCoupleDisconnection` in `app.NotificationSettings`  
When a subsequent invitation or disconnection event occurs involving that user  
Then the system suppresses notification creation for that user, while the corresponding `AuditLog` entry is still recorded unconditionally.

---

## 13. File Upload & Authorization Acceptance Criteria

### AC-FILE-01 Upload valid image

Given USER uploads allowed image (.jpg, .jpeg, .png, .webp) within size limit (Avatar <= 3MB; MemoryImage, DatePlanCover, or CoupleHeroBackground <= 10MB)  
When upload succeeds via `POST /api/files` with valid `Purpose` (`Avatar`, `MemoryImage`, `DatePlanCover`, or `CoupleHeroBackground`)  
Then file is stored outside public webroot, metadata is saved with `OwnerUserId = CurrentUserId`, and file id is returned.

### AC-FILE-02 Reject invalid extension

Given file extension is not in whitelist  
When USER uploads file  
Then system returns HTTP 400/422 `FILE_EXTENSION_NOT_ALLOWED`.

### AC-FILE-03 Reject too large file

Given file size exceeds configured limit  
When USER uploads file  
Then system returns HTTP 400/422 `FILE_TOO_LARGE`.

### AC-FILE-04 Authenticated file stream access and parent authorization

Given a stored file in `app.Files`  
When `GET /api/files/{id}/content` is requested:
- If file is unattached (any purpose, including Avatar): Access is granted ONLY if caller is the uploader (`file.OwnerUserId == CurrentUserId`). Any other caller receives HTTP 404 `FILE_NOT_FOUND`.
- If file is attached as `Avatar` in `UserProfiles.AvatarFileId`: Any authenticated user can read/download it (HTTP 200).
- If file is attached as `CoupleHeroBackground` in `CoupleMembers.HeroBackgroundFileId` or referenced by a `Pending` `CoupleHeroSyncRequest` (`TargetUserId == CurrentUserId`): Access is granted only to active members of that active couple (HTTP 200).
- If file is attached to a `Memory` or `DatePlan`: Access is granted only if caller satisfies the parent entity's membership and visibility rules (e.g. Private memory uploader only; CoupleOnly both active/historical members).
- When access is denied or file does not exist: The system returns HTTP 404 `FILE_NOT_FOUND` (visibility first; never returns 403 to prevent leaking file IDs).

### AC-FILE-05 File attachment authorization, profile avatar isolation, and provenance

Given a file uploaded with a specific purpose:
- **Profile avatar attachment:** When a user sets `AvatarFileId` via `PUT /api/me/profile`, access is granted if `file.OwnerUserId == CurrentUserId` and `file.Purpose == FilePurpose.Avatar`, regardless of whether the user has an active couple. Profile avatar attachment does NOT require couple membership.
- **Shared couple data attachment:** When a user attaches files to a `Memory` or `DatePlan`, the user MUST be an active member of an active couple, must own the file (`file.OwnerUserId == CurrentUserId`), file purpose must match, and file must not belong to another/old couple. Belonging to the same couple does NOT grant permission to attach another member's unattached file.
- **Violation:** Any violation returns HTTP 400/422 `FILE_ATTACH_INVALID_PROVENANCE` or HTTP 404 `FILE_NOT_FOUND`.

---

## 14. Admin/Manager Foundation & Audit Acceptance Criteria

### AC-OPS-01 Roles seeded

Given database is initialized  
When seed script runs  
Then roles `USER`, `MANAGER`, `ADMIN` exist.

### AC-OPS-02 Permission seed

Given database is initialized  
When seed script runs  
Then base permissions exist and role-permission mapping is created.

### AC-OPS-02A Policy constants exist for all base roles

Given backend foundation is implemented  
When authorization policies are registered  
Then USER, MANAGER, and ADMIN baseline policies exist from constants and are not raw strings in controllers.

### AC-OPS-03 App settings seed

Given database is initialized  
When seed script runs  
Then configurable settings for invitation expiry, file upload, and refresh token lifetime exist.

### AC-OPS-04 Audit log EventId, CorrelationId, and sanitized payload persistence

Given an authenticated user or background worker performs a domain operation (couple disconnection request/response/escalate/decision/withdraw/expire, date plan status transition, piggy ledger transaction)  
When the business operation commits within a database transaction  
Then an audit log row is recorded in `app.AuditLogs` in the same database transaction containing:
- `EventId`: Unique domain event identifier matching `Notification.EventId` when notification dispatch is triggered.
- `CorrelationId`: HTTP request tracing identifier.
- `ActorUserId`: ID of the actor (or null for background worker).
- `Action`, `EntityName`, `EntityId`, `RequestPath`, `HttpMethod`, `IpAddress`, `UserAgent`.
- `OldValueJson` and `NewValueJson`: Delta of changed fields with passwords, tokens, OTP codes, and provider secrets strictly redacted.
If the business transaction fails or rolls back, the audit log entry is rolled back atomically.
